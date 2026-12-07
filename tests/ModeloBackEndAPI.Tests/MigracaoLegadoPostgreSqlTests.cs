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

public sealed class MigracaoLegadoPostgreSqlTests
{
    public const string ConnectionVariable = "MODELOBACKENDAPI_TEST_LEGACY_POSTGRESQL";

    [PostgreSqlFact(ConnectionVariable)]
    public async Task MigraUsuariosSaldosEHistoricoJaPersistidos()
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionVariable)!;
        var options = new DbContextOptionsBuilder<Contexto>().UseNpgsql(connectionString).Options;
        await using var db = new Contexto(options, new ConfigurationBuilder().Build());

        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
        await db.GetService<IMigrator>().MigrateAsync("20250512132731_NewMigration");

        const string email = "Titular.Legado@example.invalid";
        const string senha = "senha antiga de teste";
        const string arquivo = "Armazenamento/conta-legada.jpg";
        var data = new DateTime(2025, 5, 12, 15, 0, 0, DateTimeKind.Utc);
        var salt = RandomNumberGenerator.GetBytes(32);
        var hash = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(senha));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Usuarios" ("Nome", "Email", "SenhaHash", "SenhaSalt", "DtInclusao")
            VALUES ('Titular legado', {email}, {hash}, {salt}, {data})
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Contas" ("Cnpj", "Numero", "Agencia", "Relacionamento", "Situacao", "DtInclusao", "LocalArquivo", "Saldo")
            VALUES ('12345678901234', '0001', '1234', 'Comum', 'Ativa', {data}, {arquivo}, 100.50),
                   ('12345678901234', '0002', '1234', 'Comum', 'Ativa', {data}, '', 50.25)
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Transacoes" ("ContaId", "ContaId_Destino", "Descricao", "Tipo", "DtInclusao", "Valor")
            SELECT origem."Id", destino."Id", 'Transferência anterior à migração', 'Transferencia', {data}, 50.25
            FROM "Contas" AS origem CROSS JOIN "Contas" AS destino
            WHERE origem."Numero" = '0001' AND destino."Numero" = '0002'
            """);

        await db.Database.MigrateAsync();

        var usuario = await db.Usuario.SingleAsync();
        Assert.Equal(email, usuario.Email);
        Assert.Equal(UsuarioService.NormalizarEmail(email), usuario.EmailNormalizado);
        Assert.NotEqual(Guid.Empty, usuario.PublicId);
        Assert.NotEqual(Guid.Empty, usuario.SessionId);
        Assert.Equal(hash, usuario.SenhaHash);
        Assert.Equal(salt, usuario.SenhaSalt);

        var contas = await db.Conta.OrderBy(item => item.Numero).ToListAsync();
        Assert.Equal(new[] { 100.50m, 50.25m }, contas.Select(item => item.Saldo));
        Assert.All(contas, conta => Assert.Null(conta.TitularId));
        Assert.Equal(arquivo, contas[0].LocalArquivo);

        var lancamento = await db.Transacao.SingleAsync();
        Assert.Equal(contas[0].Id, lancamento.ContaId);
        Assert.Equal(contas[1].Id, lancamento.ContaId_Destino);
        Assert.Equal(50.25m, lancamento.Valor);
        Assert.Equal(data, lancamento.DtInclusao);
        Assert.Equal("Transferência anterior à migração", lancamento.Descricao);

        var usuarios = new UsuarioService(db, db, new PasswordHasher<Usuario>());
        Assert.NotNull(await usuarios.AutenticarAsync(
            new LoginInput { Email = email.ToLowerInvariant(), Senha = senha }, CancellationToken.None));
        db.ChangeTracker.Clear();
        Assert.Null((await db.Usuario.SingleAsync()).SenhaSalt);
    }
}
