using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using Npgsql;
using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ModeloBackEndAPI.Application.Services;

/// <summary>
/// Centraliza as regras de negócio, idempotência e consulta de movimentações bancárias.
/// </summary>
public sealed class TransacaoService(
    Contexto db,
    IUnitOfWork unitOfWork,
    IWebHostEnvironment ambiente,
    IConfiguration configuracao)
{
    /// <summary>
    /// Valor máximo permitido para movimentações e saldo de conta.
    /// </summary>
    public const decimal ValorMaximo = 9_999_999_999_999_999.99m;

    private static readonly SearchValues<char> CaracteresPermitidosIdempotencia =
        SearchValues.Create("!\"#$%&'()*+-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~");

    /// <summary>
    /// Valida se o valor monetário está dentro dos limites e possui no máximo duas casas decimais.
    /// </summary>
    public static bool ValorValido(decimal valor) =>
        valor is > 0 and <= ValorMaximo && decimal.Round(valor, 2) == valor;

    /// <summary>
    /// Valida se a chave de idempotência possui entre 1 e 128 caracteres ASCII visíveis sem vírgulas.
    /// </summary>
    public static bool ChaveIdempotenciaValida(string? chave) =>
        chave is { Length: >= 1 and <= 128 }
        && !chave.AsSpan().ContainsAnyExcept(CaracteresPermitidosIdempotencia);

    /// <summary>
    /// Executa a movimentação aplicando controle de idempotência quando uma chave é informada em banco relacional.
    /// </summary>
    public Task<ResultadoOperacao> ProcessarAsync(
        Guid titularId,
        TransacaoInput input,
        TransacaoTipo tipo,
        string? chaveIdempotencia,
        CancellationToken cancellationToken) =>
        chaveIdempotencia is not null && db.Database.IsRelational()
            ? ExecutarComIdempotenciaAsync(titularId, input, tipo, chaveIdempotencia, cancellationToken)
            : MovimentarAsync(titularId, input, tipo, cancellationToken);

    /// <summary>
    /// Lista as transações das contas visíveis ao titular, com paginação.
    /// </summary>
    public async Task<List<TransacaoDTO>> ListarAsync(
        IQueryable<Conta> contas,
        int offset,
        int limite,
        CancellationToken cancellationToken)
    {
        var ids = contas.Select(conta => conta.Id);
        return await db.Transacao
            .AsNoTracking()
            .Where(item => item.DtExclusao == null && (ids.Contains(item.ContaId) || ids.Contains(item.ContaId_Destino)))
            .OrderByDescending(item => item.DtInclusao)
            .ThenByDescending(item => item.Id)
            .Skip(offset)
            .Take(limite)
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
    }

    private async Task<ResultadoOperacao> ExecutarComIdempotenciaAsync(
        Guid titularId,
        TransacaoInput input,
        TransacaoTipo tipo,
        string chave,
        CancellationToken cancellationToken)
    {
        var registro = new IdempotenciaTransacao
        {
            TitularId = titularId,
            ChaveHash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(chave))),
            PedidoHash = CalcularHashPedido(input, tipo)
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
                var resultado = await MovimentarAsync(titularId, input, tipo, cancellationToken);
                if (resultado.Sucesso)
                    await transacao.CommitAsync(cancellationToken);
                return resultado;
            }
        }

        var anterior = await registros.AsNoTracking().SingleAsync(
            item => item.TitularId == registro.TitularId && item.ChaveHash == registro.ChaveHash,
            cancellationToken);

        return anterior.PedidoHash == registro.PedidoHash
            ? ResultadoOperacao.Ok()
            : ResultadoOperacao.Erro(
                StatusCodes.Status409Conflict,
                detalhe: "Essa chave de idempotência já foi usada para outra movimentação.");
    }

    private async Task<ResultadoOperacao> MovimentarAsync(
        Guid titularId,
        TransacaoInput input,
        TransacaoTipo tipo,
        CancellationToken cancellationToken)
    {
        var origem = await db.Conta.Visiveis(titularId)
            .SingleOrDefaultAsync(conta => conta.Id == input.ContaId, cancellationToken);
        if (origem is null)
            return ResultadoOperacao.Erro(StatusCodes.Status404NotFound, detalhe: "Conta inexistente.");
        if (!origem.Ativa())
            return ResultadoOperacao.Erro(StatusCodes.Status400BadRequest, detalhe: "Conta inativa.");
        if (!db.Database.IsRelational())
            return ResultadoOperacao.Erro(StatusCodes.Status503ServiceUnavailable, titulo: "Movimentações requerem o PostgreSQL.");

        var deposito = tipo == TransacaoTipo.Deposito;
        if (deposito && !(ambiente.IsDevelopment() && configuracao.GetValue<bool>("Transacoes:DepositosSimulados")))
            return ResultadoOperacao.Erro(StatusCodes.Status400BadRequest, detalhe: "Os depósitos simulados estão desabilitados.");
        if (!deposito && origem.Saldo < input.Valor)
            return ResultadoOperacao.Erro(StatusCodes.Status400BadRequest, detalhe: "Saldo insuficiente.");

        Conta? destino = null;
        if (tipo == TransacaoTipo.Transferencia)
        {
            if (input.ContaId_Destino is null || input.ContaId_Destino == origem.Id)
                return ResultadoOperacao.Erro(StatusCodes.Status400BadRequest, detalhe: "Conta de destino inválida.");

            destino = await db.Conta.SingleOrDefaultAsync(
                conta => conta.Id == input.ContaId_Destino
                    && conta.TitularId != null
                    && conta.DtExclusao == null
                    && conta.Situacao == nameof(Situacao.Ativa),
                cancellationToken);
            if (destino is null)
                return ResultadoOperacao.Erro(StatusCodes.Status400BadRequest, detalhe: "Conta de destino inválida.");
        }

        origem.Saldo += deposito ? input.Valor : -input.Valor;
        if (destino is not null)
            destino.Saldo += input.Valor;

        if (origem.Saldo > ValorMaximo || destino?.Saldo > ValorMaximo)
            return ResultadoOperacao.Erro(StatusCodes.Status400BadRequest, detalhe: "A movimentação ultrapassa o limite de saldo.");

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
        return ResultadoOperacao.Ok();
    }

    private static string CalcularHashPedido(TransacaoInput input, TransacaoTipo tipo) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            input.ContaId,
            Destino = tipo == TransacaoTipo.Transferencia ? input.ContaId_Destino : null,
            Tipo = (int)tipo,
            Centavos = decimal.ToInt64(input.Valor * 100),
            Descricao = input.Descricao.Trim()
        })));
}
