using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace ModeloBackEndAPI.Controllers.v1;

[ApiController]
[Route("api/v{version:apiVersion}/Conta")]
[ApiVersion("1.0")]
public sealed class ContaController(Contexto db, IUnitOfWork unitOfWork, RetornaReceita receita, RetornaArquivo arquivos) : ControllerBase
{
    [HttpPost]
    [Consumes("multipart/form-data")]
    [EnableRateLimiting("arquivos")]
    [RequestSizeLimit(RetornaArquivo.TamanhoRequisicao)]
    [RequestFormLimits(MultipartBodyLengthLimit = RetornaArquivo.TamanhoMaximo)]
    public Task<IActionResult> Add([FromForm] ContaInput input, CancellationToken cancellationToken) =>
        GravarAsync(new Conta { TitularId = User.Id(), Situacao = nameof(Situacao.Ativa), DtInclusao = DateTime.UtcNow },
            input, novo: true, cancellationToken);

    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limite = 50,
        CancellationToken cancellationToken = default)
    {
        var contas = await db.Conta.Visiveis(User.Id()).OrderBy(conta => conta.Id).Skip(offset).Take(limite)
            .ProjetarAsync(cancellationToken);
        return Ok(contas);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int id,
        CancellationToken cancellationToken)
    {
        var contas = await db.Conta.Visiveis(User.Id()).Where(conta => conta.Id == id).ProjetarAsync(cancellationToken);
        return contas.Count == 0
            ? Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.")
            : Ok(contas[0]);
    }

    [HttpGet("Download/{nome}")]
    [EnableRateLimiting("arquivos")]
    public async Task<IActionResult> Download(string nome, CancellationToken cancellationToken)
    {
        // Os registros antigos podem conter o prefixo Armazenamento com o separador do sistema original.
        var caminhos = await db.Conta.Visiveis(User.Id())
            .Where(conta => conta.LocalArquivo == nome || conta.LocalArquivo == "Armazenamento/" + nome
                || conta.LocalArquivo == "Armazenamento\\" + nome)
            .Select(conta => conta.LocalArquivo)
            .ToListAsync(cancellationToken);
        if (!caminhos.Any(caminho => string.Equals(RetornaArquivo.Nome(caminho), nome, StringComparison.Ordinal)))
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Anexo inexistente.");

        var stream = arquivos.Abrir(nome);
        return stream is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, detail: "Anexo inexistente.")
            : File(stream, "application/octet-stream", nome, enableRangeProcessing: true);
    }

    [HttpPut("{id}")]
    [Consumes("multipart/form-data")]
    [EnableRateLimiting("arquivos")]
    [RequestSizeLimit(RetornaArquivo.TamanhoRequisicao)]
    [RequestFormLimits(MultipartBodyLengthLimit = RetornaArquivo.TamanhoMaximo)]
    public async Task<IActionResult> Update(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int id,
        [FromForm] ContaInput input, CancellationToken cancellationToken)
    {
        var conta = await db.Conta.Visiveis(User.Id()).SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (conta is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.");
        if (!conta.Ativa())
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Conta inativa.");

        return await GravarAsync(conta, input, novo: false, cancellationToken);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int id,
        CancellationToken cancellationToken)
    {
        var conta = await db.Conta.Visiveis(User.Id()).SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (conta is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.");
        if (conta.Saldo != 0)
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: "A conta precisa estar com saldo zerado para ser excluída.");

        conta.DtExclusao = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Ok();
    }

    private async Task<IActionResult> GravarAsync(Conta conta, ContaInput input, bool novo, CancellationToken cancellationToken)
    {
        var extensao = await RetornaArquivo.IdentificarAsync(input.Arquivo, cancellationToken);
        if (extensao is null)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Envie um arquivo PNG ou JPEG de até 5 MiB.");

        if (await db.Conta.AnyAsync(item => item.Agencia == input.Agencia && item.Numero == input.Numero
            && item.Id != conta.Id, cancellationToken))
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: "Conta existente.");

        string? nome;
        try
        {
            nome = (await receita.BuscarAsync(input.Cnpj, cancellationToken))?.Nome;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Serviço de consulta de CNPJ indisponível.");
        }

        if (string.IsNullOrWhiteSpace(nome))
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "O CNPJ informado não pôde ser confirmado na ReceitaWS.");

        var anterior = conta.LocalArquivo;
        var novoArquivo = await arquivos.SalvarAsync(input.Arquivo, extensao, cancellationToken);
        try
        {
            conta.Numero = input.Numero;
            conta.Agencia = input.Agencia;
            conta.Cnpj = input.Cnpj;
            conta.Relacionamento = input.Relacionamento.ToString();
            conta.NomeCompleto = nome;
            conta.LocalArquivo = novoArquivo;
            if (novo)
            {
                var cadastrada = await OperacaoTitular.ExecutarAsync(db, async () =>
                {
                    var titularAtivo = await db.Usuario.AnyAsync(usuario =>
                        usuario.PublicId == conta.TitularId && usuario.DtExclusao == null, cancellationToken);
                    if (!titularAtivo)
                        return false;

                    db.Conta.Add(conta);
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                    return true;
                }, cancellationToken);

                if (!cadastrada)
                {
                    arquivos.Remover(novoArquivo);
                    return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Titular indisponível.");
                }
            }
            else
            {
                conta.DtAlteracao = DateTime.UtcNow;
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            arquivos.Remover(novoArquivo);
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: "Conta existente.");
        }
        catch (DbUpdateConcurrencyException)
        {
            arquivos.Remover(novoArquivo);
            throw;
        }

        if (!string.IsNullOrEmpty(anterior) && anterior == RetornaArquivo.Nome(anterior))
            arquivos.Remover(anterior);
        return Ok();
    }
}
