using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Infrastructure;
using System.ComponentModel.DataAnnotations;

namespace ModeloBackEndAPI.Controllers.v1;

/// <summary>
/// Endpoints da versão 1 para execução e consulta de transações bancárias.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/Transacao")]
[ApiVersion("1.0")]
public sealed class TransacaoController(Contexto db, TransacaoService transacoes) : ControllerBase
{
    private const string CabecalhoIdempotencia = "Idempotency-Key";

    /// <summary>
    /// Registra uma movimentação (depósito, saque, pagamento ou transferência) com suporte a idempotência.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> Add(
        [FromQuery] TransacaoInput input,
        [FromHeader(Name = CabecalhoIdempotencia)] string? chave,
        CancellationToken cancellationToken)
    {
        if (input.Tipo is not { } tipo)
        {
            ModelState.AddModelError(nameof(input.Tipo), TransacaoInput.MensagemTipoObrigatorio);
            return ValidationProblem(ModelState);
        }

        if (!TransacaoService.ValorValido(input.Valor))
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                detail: "Informe um valor de 0,01 a 9.999.999.999.999.999,99, com até duas casas decimais.");
        }

        if (Request.Headers.TryGetValue(CabecalhoIdempotencia, out var valores)
            && (valores.Count != 1 || !TransacaoService.ChaveIdempotenciaValida(chave)))
        {
            ModelState.AddModelError(
                CabecalhoIdempotencia,
                "Informe uma única chave de até 128 caracteres ASCII visíveis, sem vírgulas.");
            return ValidationProblem(ModelState);
        }

        var resultado = await transacoes.ProcessarAsync(User.Id(), input, tipo, chave, cancellationToken);
        return resultado.ParaActionResult(this);
    }

    /// <summary>
    /// Lista todas as transações das contas do titular autenticado.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limite = 50,
        CancellationToken cancellationToken = default)
    {
        var itens = await transacoes.ListarAsync(db.Conta.Visiveis(User.Id()), offset, limite, cancellationToken);
        return Ok(itens);
    }

    /// <summary>
    /// Lista as transações de uma conta específica do titular autenticado.
    /// </summary>
    [HttpGet("{id}")]
    public async Task<IActionResult> Get(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int id,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limite = 50,
        CancellationToken cancellationToken = default)
    {
        var contas = db.Conta.Visiveis(User.Id()).Where(conta => conta.Id == id);
        if (!await contas.AnyAsync(cancellationToken))
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.");

        var itens = await transacoes.ListarAsync(contas, offset, limite, cancellationToken);
        return Ok(itens);
    }
}
