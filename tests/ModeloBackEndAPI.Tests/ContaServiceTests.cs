using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Infrastructure;
using System.Net;
using System.Text;

namespace ModeloBackEndAPI.Tests;

public sealed class ContaServiceTests : IDisposable
{
    private static readonly byte[] PngValido = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4];
    private static readonly byte[] JpegValido = [255, 216, 255, 224, 0, 16, 74, 70, 73, 70];

    private readonly DirectoryInfo diretorio = Directory.CreateTempSubdirectory("conta-service-test-");

    private string DiretorioAnexos => Path.Combine(diretorio.FullName, "Armazenamento");

    [Fact]
    public async Task CriarAsyncRejeitaArquivoComAssinaturaInvalida()
    {
        await using var db = CriarContexto();
        var service = CriarService(db, _ => RespostaJson("""{"nome":"Empresa Teste"}"""));

        var resultado = await service.CriarAsync(
            Guid.NewGuid(),
            CriarInput(arquivo: CriarArquivo([1, 2, 3, 4, 5, 6, 7, 8], "invalido.bin")),
            CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status400BadRequest, resultado.StatusCode);
        Assert.Contains("PNG ou JPEG", resultado.Detalhe);
    }

    [Fact]
    public async Task CriarAsyncRetorna409QuandoAgenciaENumeroJaExistem()
    {
        await using var db = CriarContexto();
        var titular = ExclusaoUsuarioTests.CriarUsuario();
        var existente = ExclusaoUsuarioTests.CriarConta(titular.PublicId, 0m);
        existente.Agencia = "0001";
        existente.Numero = "12345";
        db.AddRange(titular, existente);
        await db.SaveChangesAsync();

        var service = CriarService(db, _ => RespostaJson("""{"nome":"Empresa Teste"}"""));
        var resultado = await service.CriarAsync(
            titular.PublicId,
            CriarInput(agencia: "0001", numero: "12345"),
            CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status409Conflict, resultado.StatusCode);
        Assert.Equal("Conta existente.", resultado.Detalhe);
    }

    [Fact]
    public async Task CriarAsyncRetorna503QuandoReceitaWsEstaIndisponivel()
    {
        await using var db = CriarContexto();
        var service = CriarService(db, _ => throw new HttpRequestException("Timeout"));

        var resultado = await service.CriarAsync(Guid.NewGuid(), CriarInput(), CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, resultado.StatusCode);
        Assert.Contains("CNPJ indisponível", resultado.Titulo);
    }

    [Fact]
    public async Task CriarAsyncRetorna400QuandoCnpjNaoConfirmadoNaReceitaWs()
    {
        await using var db = CriarContexto();
        var service = CriarService(db, _ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var resultado = await service.CriarAsync(Guid.NewGuid(), CriarInput(), CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status400BadRequest, resultado.StatusCode);
        Assert.Contains("ReceitaWS", resultado.Detalhe);
    }

    [Fact]
    public async Task CriarAsyncRemoveAnexoERetorna404QuandoTitularNaoExiste()
    {
        await using var db = CriarContexto();
        var service = CriarService(db, _ => RespostaJson("""{"nome":"Empresa Teste LTDA"}"""));

        var resultado = await service.CriarAsync(Guid.NewGuid(), CriarInput(), CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status404NotFound, resultado.StatusCode);
        Assert.Equal("Titular indisponível.", resultado.Detalhe);
        Assert.Empty(Directory.GetFiles(DiretorioAnexos));
    }

    [Fact]
    public async Task CriarAsyncPersisteContaEAnexoQuandoDadosSaoValidos()
    {
        await using var db = CriarContexto();
        var titular = ExclusaoUsuarioTests.CriarUsuario();
        db.Usuario.Add(titular);
        await db.SaveChangesAsync();

        var service = CriarService(db, _ => RespostaJson("""{"nome":"Empresa Teste LTDA"}"""));
        var resultado = await service.CriarAsync(titular.PublicId, CriarInput(), CancellationToken.None);

        Assert.True(resultado.Sucesso);
        var conta = await db.Conta.SingleAsync();
        Assert.Equal(titular.PublicId, conta.TitularId);
        Assert.Equal("Empresa Teste LTDA", conta.NomeCompleto);
        Assert.Equal(nameof(Situacao.Ativa), conta.Situacao);
        Assert.EndsWith(".png", conta.LocalArquivo);
        Assert.True(File.Exists(Path.Combine(DiretorioAnexos, conta.LocalArquivo)));
    }

    [Fact]
    public async Task AtualizarAsyncSubstituiAnexoERemoveAnterior()
    {
        await using var db = CriarContexto();
        var titular = ExclusaoUsuarioTests.CriarUsuario();
        var conta = ExclusaoUsuarioTests.CriarConta(titular.PublicId, 50m);
        conta.LocalArquivo = "antigo.png";
        Directory.CreateDirectory(DiretorioAnexos);
        var caminhoAntigo = Path.Combine(DiretorioAnexos, conta.LocalArquivo);
        await File.WriteAllBytesAsync(caminhoAntigo, PngValido);
        db.AddRange(titular, conta);
        await db.SaveChangesAsync();

        var service = CriarService(db, _ => RespostaJson("""{"nome":"Empresa Atualizada SA"}"""));
        var resultado = await service.AtualizarAsync(
            titular.PublicId,
            conta.Id!.Value,
            CriarInput(agencia: "9999", numero: "88888", arquivo: CriarArquivo(JpegValido, "doc.jpg")),
            CancellationToken.None);

        Assert.True(resultado.Sucesso);
        var atualizada = await db.Conta.SingleAsync();
        Assert.Equal("9999", atualizada.Agencia);
        Assert.Equal("88888", atualizada.Numero);
        Assert.Equal("Empresa Atualizada SA", atualizada.NomeCompleto);
        Assert.NotNull(atualizada.DtAlteracao);
        Assert.EndsWith(".jpg", atualizada.LocalArquivo);
        Assert.False(File.Exists(caminhoAntigo));
        Assert.True(File.Exists(Path.Combine(DiretorioAnexos, atualizada.LocalArquivo)));
    }

    [Fact]
    public async Task AtualizarAsyncRejeitaContaInativa()
    {
        await using var db = CriarContexto();
        var titular = Guid.NewGuid();
        var conta = ExclusaoUsuarioTests.CriarConta(titular, 0m);
        conta.Situacao = nameof(Situacao.Inativa);
        db.Conta.Add(conta);
        await db.SaveChangesAsync();

        var service = CriarService(db, _ => RespostaJson("""{"nome":"Empresa Teste"}"""));
        var resultado = await service.AtualizarAsync(titular, conta.Id!.Value, CriarInput(), CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status400BadRequest, resultado.StatusCode);
        Assert.Equal("Conta inativa.", resultado.Detalhe);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(-5)]
    public async Task ExcluirLogicamenteAsyncRetorna409QuandoSaldoNaoEstaZerado(decimal saldo)
    {
        await using var db = CriarContexto();
        var titular = Guid.NewGuid();
        var conta = ExclusaoUsuarioTests.CriarConta(titular, saldo);
        db.Conta.Add(conta);
        await db.SaveChangesAsync();

        var service = CriarService(db, _ => RespostaJson("{}"));
        var resultado = await service.ExcluirLogicamenteAsync(titular, conta.Id!.Value, CancellationToken.None);

        Assert.False(resultado.Sucesso);
        Assert.Equal(StatusCodes.Status409Conflict, resultado.StatusCode);
        Assert.Null((await db.Conta.SingleAsync()).DtExclusao);
    }

    [Fact]
    public async Task ExcluirLogicamenteAsyncMarcaDataDeExclusaoQuandoSaldoZero()
    {
        await using var db = CriarContexto();
        var titular = Guid.NewGuid();
        var conta = ExclusaoUsuarioTests.CriarConta(titular, 0m);
        db.Conta.Add(conta);
        await db.SaveChangesAsync();

        var service = CriarService(db, _ => RespostaJson("{}"));
        var resultado = await service.ExcluirLogicamenteAsync(titular, conta.Id!.Value, CancellationToken.None);

        Assert.True(resultado.Sucesso);
        Assert.NotNull((await db.Conta.SingleAsync()).DtExclusao);
    }

    public void Dispose()
    {
        if (diretorio.Exists)
            diretorio.Delete(recursive: true);
    }

    private ContaService CriarService(Contexto db, Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new HandlerStub(responder))
        {
            BaseAddress = new Uri("https://receitaws.invalid/v1/")
        };
        var arquivos = new RetornaArquivo(new AmbienteTemporario(diretorio.FullName), NullLogger<RetornaArquivo>.Instance);
        return new ContaService(db, db, new RetornaReceita(httpClient), arquivos);
    }

    private static Contexto CriarContexto() =>
        new(new DbContextOptionsBuilder<Contexto>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            new ConfigurationBuilder().Build());

    private static ContaInput CriarInput(string agencia = "1234", string numero = "56789", IFormFile? arquivo = null) => new()
    {
        Cnpj = "12345678000195",
        Agencia = agencia,
        Numero = numero,
        Relacionamento = Relacionamento.Comum,
        Arquivo = arquivo ?? CriarArquivo(PngValido, "doc.png")
    };

    private static IFormFile CriarArquivo(byte[] conteudo, string nome) =>
        new FormFile(new MemoryStream(conteudo), 0, conteudo.Length, "Arquivo", nome);

    private static HttpResponseMessage RespostaJson(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class HandlerStub(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class AmbienteTemporario(string raiz) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "ModeloBackEndAPI.Tests";
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ContentRootPath { get; set; } = raiz;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = raiz;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
