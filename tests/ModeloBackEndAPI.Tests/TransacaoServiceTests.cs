using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;

namespace ModeloBackEndAPI.Tests;

public sealed class TransacaoServiceTests
{
    [Theory]
    [InlineData(0.01)]
    [InlineData(1)]
    [InlineData(1234.56)]
    public void ValorValidoAceitaValoresPositivosComAteDuasCasas(decimal valor) =>
        Assert.True(TransacaoService.ValorValido(valor));

    [Fact]
    public void ValorValidoAceitaLimiteMaximoERejeitaAcimaOuInvalido()
    {
        Assert.True(TransacaoService.ValorValido(TransacaoService.ValorMaximo));
        Assert.False(TransacaoService.ValorValido(0m));
        Assert.False(TransacaoService.ValorValido(-10m));
        Assert.False(TransacaoService.ValorValido(10.001m));
        Assert.False(TransacaoService.ValorValido(TransacaoService.ValorMaximo + 0.01m));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("chave-123_ABC!~")]
    public void ChaveIdempotenciaValidaAceitaAsciiVisivelSemVirgulas(string chave) =>
        Assert.True(TransacaoService.ChaveIdempotenciaValida(chave));

    [Fact]
    public void ChaveIdempotenciaValidaAceita128CaracteresERejeitaInvalidas()
    {
        Assert.True(TransacaoService.ChaveIdempotenciaValida(new string('x', 128)));
        Assert.False(TransacaoService.ChaveIdempotenciaValida(null));
        Assert.False(TransacaoService.ChaveIdempotenciaValida(string.Empty));
        Assert.False(TransacaoService.ChaveIdempotenciaValida(new string('x', 129)));
        Assert.False(TransacaoService.ChaveIdempotenciaValida("chave com espaco"));
        Assert.False(TransacaoService.ChaveIdempotenciaValida("chave,com,virgula"));
        Assert.False(TransacaoService.ChaveIdempotenciaValida("chaveçã"));
        Assert.False(TransacaoService.ChaveIdempotenciaValida("chave\nquebra"));
    }

    [Fact]
    public async Task ProcessarAsyncRetorna404QuandoContaNaoPertenceAoTitular()
    {
        await using var db = CriarContexto();
        var conta = ExclusaoUsuarioTests.CriarConta(Guid.NewGuid(), 100m);
        db.Conta.Add(conta);
        await db.SaveChangesAsync();

        var service = CriarService(db);
        var resultado = await service.ProcessarAsync(
            Guid.NewGuid(),
            CriarInput(conta.Id!.Value),
            TransacaoTipo.Saque,
            chaveIdempotencia: null,
            CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status404NotFound, resultado.StatusCode);
        Assert.Equal("Conta inexistente.", resultado.Detalhe);
    }

    [Fact]
    public async Task ProcessarAsyncRetorna400QuandoContaEstaInativa()
    {
        await using var db = CriarContexto();
        var titular = Guid.NewGuid();
        var conta = ExclusaoUsuarioTests.CriarConta(titular, 100m);
        conta.Situacao = nameof(Situacao.Inativa);
        db.Conta.Add(conta);
        await db.SaveChangesAsync();

        var service = CriarService(db);
        var resultado = await service.ProcessarAsync(
            titular,
            CriarInput(conta.Id!.Value),
            TransacaoTipo.Saque,
            chaveIdempotencia: null,
            CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status400BadRequest, resultado.StatusCode);
        Assert.Equal("Conta inativa.", resultado.Detalhe);
    }

    [Fact]
    public async Task ProcessarAsyncRetorna503EmBancoNaoRelacional()
    {
        await using var db = CriarContexto();
        var titular = Guid.NewGuid();
        var conta = ExclusaoUsuarioTests.CriarConta(titular, 100m);
        db.Conta.Add(conta);
        await db.SaveChangesAsync();

        var service = CriarService(db);
        var resultado = await service.ProcessarAsync(
            titular,
            CriarInput(conta.Id!.Value),
            TransacaoTipo.Saque,
            chaveIdempotencia: null,
            CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, resultado.StatusCode);
        Assert.Equal("Movimentações requerem o PostgreSQL.", resultado.Titulo);
    }

    [Fact]
    public async Task ListarAsyncRetornaEntradasESaidasAtivasOrdenadasEPaginadas()
    {
        await using var db = CriarContexto();
        var titular = Guid.NewGuid();
        var conta = ExclusaoUsuarioTests.CriarConta(titular, 100m);
        var outra = ExclusaoUsuarioTests.CriarConta(Guid.NewGuid(), 100m);
        db.Conta.AddRange(conta, outra);
        await db.SaveChangesAsync();

        var agora = DateTime.UtcNow;
        db.Transacao.AddRange(
            new Transacao
            {
                ContaId = conta.Id!.Value,
                Descricao = "Saque antigo",
                Tipo = nameof(TransacaoTipo.Saque),
                Valor = 10m,
                DtInclusao = agora.AddMinutes(-30)
            },
            new Transacao
            {
                ContaId = outra.Id!.Value,
                ContaId_Destino = conta.Id.Value,
                Descricao = "Transferência recebida",
                Tipo = nameof(TransacaoTipo.Transferencia),
                Valor = 50m,
                DtInclusao = agora.AddMinutes(-10)
            },
            new Transacao
            {
                ContaId = conta.Id.Value,
                Descricao = "Lançamento excluído",
                Tipo = nameof(TransacaoTipo.Pagamento),
                Valor = 20m,
                DtInclusao = agora,
                DtExclusao = agora
            },
            new Transacao
            {
                ContaId = outra.Id.Value,
                Descricao = "De outra conta",
                Tipo = nameof(TransacaoTipo.Saque),
                Valor = 99m,
                DtInclusao = agora
            });
        await db.SaveChangesAsync();

        var service = CriarService(db);
        var pagina = await service.ListarAsync(
            db.Conta.Where(item => item.TitularId == titular && item.DtExclusao == null),
            offset: 0,
            limite: 1,
            CancellationToken.None);

        var item = Assert.Single(pagina);
        Assert.Equal("Transferência recebida", item.Descricao);
        Assert.Equal(TransacaoTipo.Transferencia, item.Tipo);
        Assert.Equal(50m, item.Valor);
    }

    private static Contexto CriarContexto() =>
        new(new DbContextOptionsBuilder<Contexto>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            new ConfigurationBuilder().Build());

    private static TransacaoService CriarService(Contexto db) =>
        new(db, db, new AmbienteTeste(), new ConfigurationBuilder().Build());

    private static TransacaoInput CriarInput(int contaId) => new()
    {
        ContaId = contaId,
        Descricao = "Teste",
        Tipo = TransacaoTipo.Saque,
        Valor = 10m
    };

    private sealed class AmbienteTeste : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "ModeloBackEndAPI.Tests";
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
