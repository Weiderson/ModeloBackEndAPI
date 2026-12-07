using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace ModeloBackEndAPI.Tests;

public sealed class SegurancaTests
{
    [Fact]
    public async Task LoginValidoAtualizaHashLegadoEPreservaSenha()
    {
        var options = new DbContextOptionsBuilder<Contexto>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new Contexto(options, new ConfigurationBuilder().Build());
        const string senha = "uma senha de teste";
        var salt = RandomNumberGenerator.GetBytes(32);
        var usuario = new Usuario
        {
            Nome = "Teste",
            Email = "teste@example.invalid",
            EmailNormalizado = "TESTE@EXAMPLE.INVALID",
            SenhaSalt = salt,
            SenhaHash = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(senha))
        };
        db.Usuario.Add(usuario);
        await db.SaveChangesAsync();

        var service = new UsuarioService(db, db, new PasswordHasher<Usuario>());

        var invalido = await service.AutenticarAsync(
            new LoginInput { Email = usuario.Email, Senha = "uma senha incorreta" }, CancellationToken.None);
        Assert.Null(invalido);
        Assert.NotNull(usuario.SenhaSalt);

        var valido = await service.AutenticarAsync(
            new LoginInput { Email = usuario.Email, Senha = senha }, CancellationToken.None);
        Assert.NotNull(valido);
        Assert.Null(valido.SenhaSalt);
        Assert.Equal(PasswordVerificationResult.Success, service.VerificarSenha(valido, senha));
    }

    [Fact]
    public void MigracaoPostgreSqlCorrespondeAoModeloEGeraScript()
    {
        var options = new DbContextOptionsBuilder<Contexto>()
            .UseNpgsql("Host=localhost;Database=teste;Username=teste").Options;
        using var db = new Contexto(options, new ConfigurationBuilder().Build());

        Assert.False(db.Database.HasPendingModelChanges());
        var script = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        Assert.Contains("IDENTITY", script);
        Assert.Contains("gen_random_uuid()", script);
        Assert.Contains("IX_Usuarios_PublicId", script);
        Assert.Contains("IdempotenciasTransacao", script);
    }
}
