using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using System.ComponentModel.DataAnnotations;

namespace ModeloBackEndAPI.Controllers.v1;

[ApiController]
[Route("api/v{version:apiVersion}/Extrato")]
[ApiVersion("1.0")]
public sealed class ExtratroController(Contexto db, IExtratroRepository extratos) : ControllerBase
{
    [HttpGet("Saldo/{ContaId}")]
    public async Task<IActionResult> GetSaldo(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int ContaId,
        CancellationToken cancellationToken)
    {
        var conta = await ResumoAsync(ContaId, cancellationToken);
        if (conta is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.");
        if (conta.Situacao != nameof(Situacao.Ativa))
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Conta inativa.");
        return Ok(conta.Saldo);
    }

    [HttpGet("Extrato")]
    public async Task<IActionResult> GetExtrato([FromQuery] ExtratoDTO input,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limite = 50, CancellationToken cancellationToken = default)
    {
        var dias = input.ExtratoPeriodo switch
        {
            ExtratoPeriodo.Dia => 1,
            ExtratoPeriodo.Semana => 7,
            ExtratoPeriodo.Mes => 30,
            ExtratoPeriodo.Ano => 365,
            _ => 0
        };
        if (dias == 0)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Período inválido.");

        var conta = await ResumoAsync(input.ContaId, cancellationToken);
        if (conta is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente.");
        if (conta.Situacao != nameof(Situacao.Ativa))
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Conta inativa.");

        var itens = await extratos.GetExtratoAsync(input.ContaId, dias, cancellationToken, offset, limite);

        const string separador = "------------------------------------------------------------------------------------------";
        var linhas = new List<string> { separador, $"{DateTime.Now} - SALDO: {conta.Saldo}", separador };
        foreach (var item in itens)
        {
            var credito = item.Tipo == nameof(TransacaoTipo.Deposito)
                || (item.Tipo == nameof(TransacaoTipo.Transferencia) && item.ContaId_Destino == input.ContaId);
            linhas.Add($"{item.DtInclusao.ToLocalTime():dd/MM/yyyy} {item.Tipo} {(credito ? "+" : "-")}{item.Valor:C}");
        }

        return Ok(linhas);
    }

    private Task<SaldoConta?> ResumoAsync(int id, CancellationToken cancellationToken) =>
        db.Conta.Visiveis(User.Id()).Where(conta => conta.Id == id)
            .Select(conta => new SaldoConta(conta.Situacao, conta.Saldo))
            .SingleOrDefaultAsync(cancellationToken);

    private sealed record SaldoConta(string Situacao, decimal Saldo);
}
