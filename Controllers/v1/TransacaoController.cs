using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ModeloBackEndAPI.Controllers.v1;

[ApiController]
[Route("api/v{version:apiVersion}/Transacao")]
[ApiVersion("1.0")]
public sealed class TransacaoController(Contexto db, IUnitOfWork unitOfWork, IWebHostEnvironment ambiente, IConfiguration configuracao) : ControllerBase
{
    private const string CabecalhoIdempotencia = "Idempotency-Key";

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> Add([FromQuery] TransacaoInput input,
        [FromHeader(Name = CabecalhoIdempotencia)] string? chave, CancellationToken cancellationToken)
    {
        if (input.Tipo is not { } tipo)
        {
            ModelState.AddModelError(nameof(input.Tipo), TransacaoInput.MensagemTipoObrigatorio);
            return ValidationProblem(ModelState);
        }

        if (input.Valor <= 0 || input.Valor > 9999999999999999.99m || decimal.Round(input.Valor, 2) != input.Valor)
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                detail: "Informe um valor de 0,01 a 9.999.999.999.999.999,99, com até duas casas decimais.");

        if (Request.Headers.TryGetValue(CabecalhoIdempotencia, out var valores)
            && (valores.Count != 1 || chave is null || chave.Length is < 1 or > 128
                || chave.Any(caractere => caractere is < '!' or > '~' or ',')))
        {
            ModelState.AddModelError(CabecalhoIdempotencia, "Informe uma única chave de até 128 caracteres ASCII visíveis, sem vírgulas.");
            return ValidationProblem(ModelState);
        }

        return chave is not null && db.Database.IsRelational()
            ? await ExecutarUmaVezAsync(input, tipo, chave, cancellationToken)
            : await MovimentarAsync(input, tipo, cancellationToken);
    }

    private async Task<IActionResult> ExecutarUmaVezAsync(TransacaoInput input, TransacaoTipo tipo, string chave,
        CancellationToken cancellationToken)
    {
        var registro = new IdempotenciaTransacao
        {
            TitularId = User.Id(),
            ChaveHash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(chave))),
            PedidoHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                input.ContaId,
                Destino = tipo == TransacaoTipo.Transferencia ? input.ContaId_Destino : null,
                Tipo = (int)tipo,
                Centavos = decimal.ToInt64(input.Valor * 100),
                Descricao = input.Descricao.Trim()
            })))
        };
        var registros = db.Set<IdempotenciaTransacao>();

        await using (var transacao = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            registros.Add(registro);
            var reservada = true;
            try
            {
                // A chave única faz reenvios concorrentes aguardarem a gravação anterior.
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                await transacao.RollbackAsync(cancellationToken);
                db.Entry(registro).State = EntityState.Detached;
                reservada = false;
            }

            if (reservada)
            {
                var resultado = await MovimentarAsync(input, tipo, cancellationToken);
                if (resultado is OkResult)
                    await transacao.CommitAsync(cancellationToken);
                return resultado;
            }
        }

        var anterior = await registros.AsNoTracking().SingleAsync(
            item => item.TitularId == registro.TitularId && item.ChaveHash == registro.ChaveHash, cancellationToken);
        return anterior.PedidoHash == registro.PedidoHash
            ? Ok()
            : Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Essa chave de idempotência já foi usada para outra movimentação.");
    }

    private async Task<IActionResult> MovimentarAsync(TransacaoInput input, TransacaoTipo tipo, CancellationToken cancellationToken)
    {
        var origem = await db.Conta.Visiveis(User.Id())
            .SingleOrDefaultAsync(conta => conta.Id == input.ContaId, cancellationToken);
        if (origem is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.");
        if (!origem.Ativa())
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Conta inativa.");
        if (!db.Database.IsRelational())
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Movimentações requerem o PostgreSQL.");

        var deposito = tipo == TransacaoTipo.Deposito;
        if (deposito && !(ambiente.IsDevelopment() && configuracao.GetValue<bool>("Transacoes:DepositosSimulados")))
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Os depósitos simulados estão desabilitados.");
        if (!deposito && origem.Saldo < input.Valor)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Saldo insuficiente.");

        Conta? destino = null;
        if (tipo == TransacaoTipo.Transferencia)
        {
            if (input.ContaId_Destino is null || input.ContaId_Destino == origem.Id)
                return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Conta de destino inválida.");

            destino = await db.Conta.SingleOrDefaultAsync(conta => conta.Id == input.ContaId_Destino
                && conta.TitularId != null && conta.DtExclusao == null && conta.Situacao == nameof(Situacao.Ativa),
                cancellationToken);
            if (destino is null)
                return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Conta de destino inválida.");
        }

        origem.Saldo += deposito ? input.Valor : -input.Valor;
        if (destino is not null)
            destino.Saldo += input.Valor;

        if (origem.Saldo > 9999999999999999.99m || destino?.Saldo > 9999999999999999.99m)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "A movimentação ultrapassa o limite de saldo.");

        db.Transacao.Add(new Transacao
        {
            ContaId = input.ContaId,
            ContaId_Destino = destino?.Id,
            DtInclusao = DateTime.UtcNow,
            Tipo = tipo.ToString(),
            Valor = input.Valor,
            Descricao = input.Descricao.Trim()
        });

        // O EF usa uma transação para as alterações desta gravação no provedor relacional.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Ok();
    }

    [HttpGet]
    public Task<IActionResult> Get([FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limite = 50, CancellationToken cancellationToken = default) =>
        ListarAsync(db.Conta.Visiveis(User.Id()), offset, limite, cancellationToken);

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int id,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limite = 50, CancellationToken cancellationToken = default)
    {
        var contas = db.Conta.Visiveis(User.Id()).Where(conta => conta.Id == id);
        if (!await contas.AnyAsync(cancellationToken))
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.");

        return await ListarAsync(contas, offset, limite, cancellationToken);
    }

    private async Task<IActionResult> ListarAsync(IQueryable<Conta> contas, int offset, int limite, CancellationToken cancellationToken)
    {
        var ids = contas.Select(conta => conta.Id);
        var itens = await db.Transacao
            .Where(item => item.DtExclusao == null && (ids.Contains(item.ContaId) || ids.Contains(item.ContaId_Destino)))
            .OrderByDescending(item => item.DtInclusao).ThenByDescending(item => item.Id)
            .Skip(offset).Take(limite)
            .Select(item => new TransacaoDTO
            {
                Id = item.Id,
                ContaId = item.ContaId,
                ContaId_Destino = item.ContaId_Destino,
                Descricao = item.Descricao,
                Tipo = Enum.Parse<TransacaoTipo>(item.Tipo),
                Valor = item.Valor,
                DtInclusao = item.DtInclusao
            })
            .ToListAsync(cancellationToken);
        return Ok(itens);
    }
}
