using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using System.ComponentModel.DataAnnotations;

namespace ModeloBackEndAPI.Controllers.v2;

/// <summary>
/// Endpoints da versão 2 para consulta e exclusão física de contas bancárias.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/Conta")]
[ApiVersion("2.0")]
public sealed class ContaController(Contexto db, IUnitOfWork unitOfWork, RetornaArquivo arquivos) : ControllerBase
{
    /// <summary>
    /// Obtém os detalhes de uma conta específica do titular autenticado.
    /// </summary>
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

    /// <summary>
    /// Exclui permanentemente uma conta com saldo zerado e remove seu anexo.
    /// </summary>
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

        db.Conta.Remove(conta);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (conta.LocalArquivo is { Length: > 0 } nome && nome == RetornaArquivo.Nome(nome))
            arquivos.Remover(nome);
        return Ok();
    }
}
