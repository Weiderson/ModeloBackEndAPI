using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Infrastructure;
using System.ComponentModel.DataAnnotations;

namespace ModeloBackEndAPI.Controllers.v1;

/// <summary>
/// Endpoints da versão 1 para gestão de contas bancárias e seus anexos.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/Conta")]
[ApiVersion("1.0")]
public sealed class ContaController(Contexto db, ContaService contas, RetornaArquivo arquivos) : ControllerBase
{
    /// <summary>
    /// Cadastra uma nova conta para o titular autenticado.
    /// </summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [EnableRateLimiting("arquivos")]
    [RequestSizeLimit(RetornaArquivo.TamanhoRequisicao)]
    [RequestFormLimits(MultipartBodyLengthLimit = RetornaArquivo.TamanhoMaximo)]
    public async Task<IActionResult> Add([FromForm] ContaInput input, CancellationToken cancellationToken)
    {
        var resultado = await contas.CriarAsync(User.Id(), input, cancellationToken);
        return resultado.ParaActionResult(this);
    }

    /// <summary>
    /// Lista as contas visíveis do titular autenticado com paginação.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limite = 50,
        CancellationToken cancellationToken = default)
    {
        var itens = await db.Conta
            .Visiveis(User.Id())
            .OrderBy(conta => conta.Id)
            .Skip(offset)
            .Take(limite)
            .ProjetarAsync(cancellationToken);
        return Ok(itens);
    }

    /// <summary>
    /// Obtém os detalhes de uma conta específica do titular autenticado.
    /// </summary>
    [HttpGet("{id}")]
    public async Task<IActionResult> Get(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int id,
        CancellationToken cancellationToken)
    {
        var itens = await db.Conta.Visiveis(User.Id()).Where(conta => conta.Id == id).ProjetarAsync(cancellationToken);
        return itens.Count == 0
            ? Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.")
            : Ok(itens[0]);
    }

    /// <summary>
    /// Faz o download do anexo vinculado a uma conta do titular autenticado.
    /// </summary>
    [HttpGet("Download/{nome}")]
    [EnableRateLimiting("arquivos")]
    public async Task<IActionResult> Download(string nome, CancellationToken cancellationToken)
    {
        // Os registros antigos podem conter o prefixo Armazenamento com o separador do sistema original.
        var caminhos = await db.Conta
            .AsNoTracking()
            .Visiveis(User.Id())
            .Where(conta => conta.LocalArquivo == nome
                || conta.LocalArquivo == "Armazenamento/" + nome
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

    /// <summary>
    /// Atualiza os dados e o anexo de uma conta ativa do titular autenticado.
    /// </summary>
    [HttpPut("{id}")]
    [Consumes("multipart/form-data")]
    [EnableRateLimiting("arquivos")]
    [RequestSizeLimit(RetornaArquivo.TamanhoRequisicao)]
    [RequestFormLimits(MultipartBodyLengthLimit = RetornaArquivo.TamanhoMaximo)]
    public async Task<IActionResult> Update(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int id,
        [FromForm] ContaInput input,
        CancellationToken cancellationToken)
    {
        var resultado = await contas.AtualizarAsync(User.Id(), id, input, cancellationToken);
        return resultado.ParaActionResult(this);
    }

    /// <summary>
    /// Realiza a exclusão lógica de uma conta com saldo zerado.
    /// </summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int id,
        CancellationToken cancellationToken)
    {
        var resultado = await contas.ExcluirLogicamenteAsync(User.Id(), id, cancellationToken);
        return resultado.ParaActionResult(this);
    }
}
