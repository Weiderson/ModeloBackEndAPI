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

/// <summary>
/// Endpoints da versão 1 para consulta de saldo e extrato bancário.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/Extrato")]
[ApiVersion("1.0")]
public sealed class ExtratroController(Contexto db, IExtratroRepository extratos) : ControllerBase
{
    private const string Separador = "------------------------------------------------------------------------------------------";

    /// <summary>
    /// Consulta o saldo atual de uma conta ativa do titular autenticado.
    /// </summary>
    [HttpGet("Saldo/{ContaId}")]
    public async Task<IActionResult> GetSaldo(
        [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")] int ContaId,
        CancellationToken cancellationToken)
    {
        var (conta, erro) = await ObterContaAtivaAsync(ContaId, cancellationToken);
        return erro ?? Ok(conta!.Saldo);
    }

    /// <summary>
    /// Emite o extrato formatado de uma conta ativa para o período solicitado.
    /// </summary>
    [HttpGet("Extrato")]
    public async Task<IActionResult> GetExtrato(
        [FromQuery] ExtratoDTO input,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limite = 50,
        CancellationToken cancellationToken = default)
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

        var (conta, erro) = await ObterContaAtivaAsync(input.ContaId, cancellationToken);
        if (erro is not null)
            return erro;

        var itens = await extratos.GetExtratoAsync(input.ContaId, dias, cancellationToken, offset, limite);

        var linhas = new List<string> { Separador, $"{DateTime.Now} - SALDO: {conta!.Saldo}", Separador };
        foreach (var item in itens)
        {
            var credito = item.Tipo == nameof(TransacaoTipo.Deposito)
                || (item.Tipo == nameof(TransacaoTipo.Transferencia) && item.ContaId_Destino == input.ContaId);
            linhas.Add($"{item.DtInclusao.ToLocalTime():dd/MM/yyyy} {item.Tipo} {(credito ? "+" : "-")}{item.Valor:C}");
        }

        return Ok(linhas);
    }

    private async Task<(SaldoConta? Conta, IActionResult? Erro)> ObterContaAtivaAsync(
        int id,
        CancellationToken cancellationToken)
    {
        var conta = await db.Conta
            .AsNoTracking()
            .Visiveis(User.Id())
            .Where(item => item.Id == id)
            .Select(item => new SaldoConta(item.Situacao, item.Saldo))
            .SingleOrDefaultAsync(cancellationToken);

        if (conta is null)
            return (null, Problem(statusCode: StatusCodes.Status404NotFound, detail: "Conta inexistente."));
        if (conta.Situacao != nameof(Situacao.Ativa))
            return (null, Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Conta inativa."));

        return (conta, null);
    }

    private sealed record SaldoConta(string Situacao, decimal Saldo);
}
