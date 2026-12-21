using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Application.Services.Token;

namespace ModeloBackEndAPI.Controllers.v2;

/// <summary>
/// Endpoints da versão 2 para consulta, arquivamento e autenticação de usuários.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/Usuario")]
[ApiVersion("2.0")]
public sealed class UsuarioController(UsuarioService usuarios, ITokenService tokens) : ControllerBase
{
    /// <summary>
    /// Retorna os dados do usuário autenticado validando o e-mail informado.
    /// </summary>
    [HttpGet("{email}")]
    public async Task<IActionResult> Get(string email, CancellationToken cancellationToken)
    {
        var usuario = await usuarios.PorIdentidadeAsync(User.Id(), cancellationToken);
        return usuario?.EmailNormalizado == UsuarioService.NormalizarEmail(email)
            ? Ok(UsuarioService.ParaDto(usuario))
            : Problem(statusCode: StatusCodes.Status404NotFound, detail: "Usuário inexistente.");
    }

    /// <summary>
    /// Arquiva o usuário autenticado e suas contas com saldo zerado.
    /// </summary>
    [HttpDelete("{email}")]
    public async Task<IActionResult> Delete(string email, CancellationToken cancellationToken)
    {
        var resultado = await usuarios.ArquivarAsync(User.Id(), email, cancellationToken);
        return resultado switch
        {
            ResultadoExclusao.Arquivado => Ok(),
            ResultadoExclusao.SaldoNaoZerado => Problem(
                statusCode: StatusCodes.Status409Conflict,
                detail: "Todas as contas precisam estar com saldo zerado para excluir o usuário."),
            _ => Problem(statusCode: StatusCodes.Status404NotFound, detail: "Usuário inexistente.")
        };
    }

    /// <summary>
    /// Autentica o usuário e retorna um token JWT.
    /// </summary>
    [AllowAnonymous]
    [EnableRateLimiting("credenciais")]
    [HttpPost("Login")]
    public async Task<IActionResult> Login([FromBody] LoginInput input, CancellationToken cancellationToken)
    {
        var usuario = await usuarios.AutenticarAsync(input, cancellationToken);
        return usuario is null ? Unauthorized("Credenciais inválidas.") : Ok(new { Token = tokens.CriarToken(usuario) });
    }
}
