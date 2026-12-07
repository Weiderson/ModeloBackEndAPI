using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using ModeloBackEndAPI.Application.Services;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using Xunit;

namespace ModeloBackEndAPI.Tests;

[Collection("Banco PostgreSQL")]
public sealed class MovimentacaoPostgreSqlTests
{
    [Fact]
    public void ModeloDeSaldoUsaConcorrenciaOtimista()
    {
        var options = new DbContextOptionsBuilder<Contexto>()
            .UseNpgsql("Host=localhost;Database=teste;Username=teste").Options;
        using var db = new Contexto(options, new ConfigurationBuilder().Build());
        Assert.True(db.Model.FindEntityType(typeof(Conta))!.FindProperty(nameof(Conta.Saldo))!.IsConcurrencyToken);
    }

    [PostgreSqlFact]
    public async Task ConflitoReverteSaldoDoDestinoELancamento()
    {
        var connectionString = Environment.GetEnvironmentVariable(PostgreSqlFactAttribute.ConnectionVariable)!;
        var options = new DbContextOptionsBuilder<Contexto>().UseNpgsql(connectionString).Options;
        var configuration = new ConfigurationBuilder().Build();
        await using var db = new Contexto(options, configuration);
        await db.Database.MigrateAsync();

        var titular = Guid.NewGuid();
        var origem = CriarConta(titular, 100);
        var destino = CriarConta(titular, 0);
        var destinoDoConflito = CriarConta(titular, 0);
        db.Conta.Add(destinoDoConflito);
        await db.SaveChangesAsync();
        db.Conta.AddRange(origem, destino);
        await db.SaveChangesAsync();

        await using var concorrente = new Contexto(options, configuration);
        var origemDesatualizada = await concorrente.Conta.SingleAsync(item => item.Id == origem.Id);
        var outroDestino = await concorrente.Conta.SingleAsync(item => item.Id == destinoDoConflito.Id);
        origem.Saldo -= 60;
        destino.Saldo += 60;
        db.Transacao.Add(Transferencia(origem, destino, 60));
        await db.SaveChangesAsync();

        origemDesatualizada.Saldo -= 60;
        outroDestino.Saldo += 60;
        concorrente.Transacao.Add(Transferencia(origemDesatualizada, outroDestino, 60));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => concorrente.SaveChangesAsync());

        db.ChangeTracker.Clear();
        Assert.Equal(40m, await db.Conta.Where(item => item.Id == origem.Id).Select(item => item.Saldo).SingleAsync());
        Assert.Equal(60m, await db.Conta.Where(item => item.Id == destino.Id).Select(item => item.Saldo).SingleAsync());
        Assert.Equal(0m, await db.Conta.Where(item => item.Id == destinoDoConflito.Id).Select(item => item.Saldo).SingleAsync());
        Assert.Equal(1, await db.Transacao.CountAsync(item => item.ContaId == origem.Id));

        var arquivos = new RetornaArquivo(WebApplication.CreateBuilder().Environment, NullLogger<RetornaArquivo>.Instance);
        var controller = new Controllers.v2.ContaController(db, db, arquivos)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.User = CriarPrincipal(Guid.NewGuid());
        var ausencia = Assert.IsType<ObjectResult>(await controller.Get(origem.Id!.Value, CancellationToken.None));
        Assert.Equal(404, Assert.IsType<ProblemDetails>(ausencia.Value).Status);
        controller.HttpContext.User = CriarPrincipal(titular);
        var resposta = Assert.IsType<OkObjectResult>(await controller.Get(origem.Id.Value, CancellationToken.None));
        var conta = Assert.IsType<Application.DTOs.ContaDTO>(resposta.Value);
        Assert.Equal(40m, conta.Saldo);
    }

    [PostgreSqlFact]
    public async Task ExclusaoLogicaPreservaContasELancamentosNoPostgreSql()
    {
        var connectionString = Environment.GetEnvironmentVariable(PostgreSqlFactAttribute.ConnectionVariable)!;
        var options = new DbContextOptionsBuilder<Contexto>().UseNpgsql(connectionString).Options;
        await using var db = new Contexto(options, new ConfigurationBuilder().Build());
        await db.Database.MigrateAsync();

        var usuario = ExclusaoUsuarioTests.CriarUsuario();
        var conta = ExclusaoUsuarioTests.CriarConta(usuario.PublicId, 0);
        var destino = ExclusaoUsuarioTests.CriarConta(Guid.NewGuid(), 10);
        db.AddRange(usuario, conta, destino);
        await db.SaveChangesAsync();
        var privado = ExclusaoUsuarioTests.CriarTransacao(conta, null);
        var compartilhado = ExclusaoUsuarioTests.CriarTransacao(conta, destino);
        db.AddRange(privado, compartilhado);
        await db.SaveChangesAsync();

        Assert.IsType<OkResult>(await ExclusaoUsuarioTests.ExcluirAsync(db, usuario, v2: true));

        db.ChangeTracker.Clear();
        Assert.NotNull((await db.Usuario.SingleAsync(item => item.Id == usuario.Id)).DtExclusao);
        Assert.NotNull((await db.Conta.SingleAsync(item => item.Id == conta.Id)).DtExclusao);
        Assert.NotNull((await db.Transacao.SingleAsync(item => item.Id == privado.Id)).DtExclusao);
        Assert.Null((await db.Transacao.SingleAsync(item => item.Id == compartilhado.Id)).DtExclusao);
    }

    private static ClaimsPrincipal CriarPrincipal(Guid titular) =>
        new(new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, titular.ToString())], "Test"));

    private static Conta CriarConta(Guid titular, decimal saldo) => new()
    {
        TitularId = titular,
        Numero = Guid.NewGuid().ToString("N")[..16],
        Agencia = "1234",
        Cnpj = "12345678901234",
        LocalArquivo = "teste.png",
        Relacionamento = Enum.GetValues<Application.Enums.Relacionamento>()[0].ToString(),
        Situacao = "Ativa",
        DtInclusao = DateTime.UtcNow,
        Saldo = saldo
    };

    private static Transacao Transferencia(Conta origem, Conta destino, decimal valor) => new()
    {
        ContaId = origem.Id!.Value,
        ContaId_Destino = destino.Id,
        Tipo = "Transferencia",
        Descricao = "Teste",
        DtInclusao = DateTime.UtcNow,
        Valor = valor
    };
}

public sealed class PostgreSqlFactAttribute : FactAttribute
{
    public const string ConnectionVariable = "MODELOBACKENDAPI_TEST_POSTGRESQL";

    public PostgreSqlFactAttribute(string variavelConexao = ConnectionVariable)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variavelConexao)))
            Skip = $"Configure {variavelConexao} com um banco PostgreSQL descartável.";
    }
}
