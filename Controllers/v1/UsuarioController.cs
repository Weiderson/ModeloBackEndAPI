using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Application.Services.Token;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using Npgsql;

namespace ModeloBackEndAPI.Controllers.v1;

/// <summary>
/// Endpoints da versão 1 para cadastro, autenticação e gestão de usuários.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/Usuario")]
[ApiVersion("1.0")]
public sealed class UsuarioController(
    Contexto db,
    IUnitOfWork unitOfWork,
    UsuarioService usuarios,
    ITokenService tokens) : ControllerBase
{
    /// <summary>
    /// Retorna os dados do usuário autenticado.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var usuario = await usuarios.PorIdentidadeAsync(User.Id(), cancellationToken);
        return usuario is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, detail: "Usuário inexistente.")
            : Ok(new[] { UsuarioService.ParaDto(usuario) });
    }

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
    /// Cadastra um novo usuário.
    /// </summary>
    [AllowAnonymous]
    [EnableRateLimiting("credenciais")]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] CadastroUsuarioInput input, CancellationToken cancellationToken)
    {
        var email = UsuarioService.NormalizarEmail(input.Email);
        if (await db.Usuario.AnyAsync(user => user.EmailNormalizado == email, cancellationToken))
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: "Usuário já existe.");

        var usuario = new Usuario
        {
            Nome = input.Nome.Trim(),
            Email = input.Email.Trim(),
            EmailNormalizado = email,
            DtInclusao = DateTime.UtcNow
        };
        usuarios.DefinirSenha(usuario, input.Senha);
        db.Usuario.Add(usuario);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: "Usuário já existe.");
        }

        return Ok();
    }

    /// <summary>
    /// Atualiza nome e senha do usuário autenticado, revogando sessões anteriores.
    /// </summary>
    [EnableRateLimiting("credenciais")]
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] AtualizaUsuarioInput input, CancellationToken cancellationToken)
    {
        var usuario = await usuarios.PorIdentidadeAsync(User.Id(), cancellationToken);
        if (usuario is null || (input.Email is not null
            && usuario.EmailNormalizado != UsuarioService.NormalizarEmail(input.Email)))
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: "Usuário inexistente.");
        }

        if (usuarios.VerificarSenha(usuario, input.SenhaAtual) == PasswordVerificationResult.Failed)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "A senha atual está incorreta.");

        usuario.Nome = input.Nome.Trim();
        usuario.DtAlteracao = DateTime.UtcNow;
        usuario.SessionId = Guid.NewGuid();
        usuarios.DefinirSenha(usuario, input.Senha);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Ok();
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
