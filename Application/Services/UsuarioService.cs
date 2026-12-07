using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using System.Security.Cryptography;
using System.Text;

namespace ModeloBackEndAPI.Application.Services;

public sealed class UsuarioService(Contexto db, IUnitOfWork unitOfWork, IPasswordHasher<Usuario> hasher)
{
    public static string NormalizarEmail(string email) => email.Trim().ToUpperInvariant();

    public Task<Usuario?> PorIdentidadeAsync(Guid id, CancellationToken cancellationToken) =>
        db.Usuario.SingleOrDefaultAsync(user => user.PublicId == id && user.DtExclusao == null, cancellationToken);

    internal Task<ResultadoExclusao> ArquivarAsync(Guid id, string email, CancellationToken cancellationToken) =>
        OperacaoTitular.ExecutarAsync(db, async () =>
        {
            var usuario = await PorIdentidadeAsync(id, cancellationToken);
            if (usuario is null || usuario.EmailNormalizado != NormalizarEmail(email))
                return ResultadoExclusao.NaoEncontrado;

            var contas = await db.Conta.Where(conta => conta.TitularId == id).ToListAsync(cancellationToken);
            if (contas.Any(conta => conta.Saldo != 0))
                return ResultadoExclusao.SaldoNaoZerado;

            var agora = DateTime.UtcNow;
            usuario.DtExclusao = agora;
            usuario.SessionId = Guid.NewGuid();
            foreach (var conta in contas)
            {
                conta.DtExclusao ??= agora;
                conta.Situacao = nameof(Situacao.Inativa);
            }

            if (contas.Count > 0)
            {
                var ids = contas.Select(conta => conta.Id).ToArray();
                // Transferências compartilhadas continuam visíveis enquanto a outra conta não estiver arquivada.
                var outrasContas = db.Conta.Where(conta => conta.TitularId != id && conta.DtExclusao == null)
                    .Select(conta => conta.Id);
                var lancamentos = await db.Transacao.Where(item => item.DtExclusao == null
                    && (ids.Contains(item.ContaId) || ids.Contains(item.ContaId_Destino))
                    && !outrasContas.Contains(item.ContaId)
                    && (item.ContaId_Destino == null || !outrasContas.Contains(item.ContaId_Destino)))
                    .ToListAsync(cancellationToken);
                foreach (var lancamento in lancamentos)
                    lancamento.DtExclusao = agora;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ResultadoExclusao.Arquivado;
        }, cancellationToken);
    public async Task<Usuario?> AutenticarAsync(LoginInput input, CancellationToken cancellationToken)
    {
        var email = NormalizarEmail(input.Email);
        var usuario = await db.Usuario.SingleOrDefaultAsync(
            user => user.EmailNormalizado == email && user.DtExclusao == null, cancellationToken);
        if (usuario is null)
            return null;

        var resultado = VerificarSenha(usuario, input.Senha);
        if (resultado == PasswordVerificationResult.Failed)
            return null;
        if (resultado == PasswordVerificationResult.SuccessRehashNeeded)
        {
            DefinirSenha(usuario, input.Senha);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return usuario;
    }

    public PasswordVerificationResult VerificarSenha(Usuario usuario, string senha)
    {
        if (usuario.SenhaHash is null)
            return PasswordVerificationResult.Failed;
        if (usuario.SenhaSalt is null)
            return hasher.VerifyHashedPassword(usuario, Encoding.UTF8.GetString(usuario.SenhaHash), senha);

        var calculado = HMACSHA256.HashData(usuario.SenhaSalt, Encoding.UTF8.GetBytes(senha));
        return CryptographicOperations.FixedTimeEquals(calculado, usuario.SenhaHash)
            ? PasswordVerificationResult.SuccessRehashNeeded
            : PasswordVerificationResult.Failed;
    }

    public void DefinirSenha(Usuario usuario, string senha)
    {
        usuario.SenhaHash = Encoding.UTF8.GetBytes(hasher.HashPassword(usuario, senha));
        usuario.SenhaSalt = null;
    }

    public static UsuarioDTO ParaDto(Usuario usuario) => new()
    {
        Id = usuario.Id,
        Nome = usuario.Nome,
        Email = usuario.Email,
        DtInclusao = usuario.DtInclusao,
        DtAlteracao = usuario.DtAlteracao,
        DtExclusao = usuario.DtExclusao
    };
}

internal enum ResultadoExclusao
{
    Arquivado,
    NaoEncontrado,
    SaldoNaoZerado
}
