using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Application.Services.Token;
using ModeloBackEndAPI.Domain.Model;
using System.Text;

namespace ModeloBackEndAPI.Tests;

public sealed class RetornaArquivoETokenTests : IDisposable
{
    private readonly DirectoryInfo diretorio = Directory.CreateTempSubdirectory("arquivo-token-test-");

    [Fact]
    public async Task IdentificarAsyncReconhecePngJpegERejeitaOutros()
    {
        var png = CriarArquivo([137, 80, 78, 71, 13, 10, 26, 10, 0]);
        var jpeg = CriarArquivo([255, 216, 255, 224, 0, 16, 74, 70]);
        var pequeno = CriarArquivo([137, 80, 78]);
        var desconhecido = CriarArquivo([0, 1, 2, 3, 4, 5, 6, 7]);

        Assert.Equal(".png", await RetornaArquivo.IdentificarAsync(png, CancellationToken.None));
        Assert.Equal(".jpg", await RetornaArquivo.IdentificarAsync(jpeg, CancellationToken.None));
        Assert.Null(await RetornaArquivo.IdentificarAsync(pequeno, CancellationToken.None));
        Assert.Null(await RetornaArquivo.IdentificarAsync(desconhecido, CancellationToken.None));
    }

    [Theory]
    [InlineData("anexo.png", "anexo.png")]
    [InlineData("Armazenamento/anexo.png", "anexo.png")]
    [InlineData("Armazenamento\\anexo.png", "anexo.png")]
    public void NomeExtraiApenasNomeDoArquivo(string entrada, string esperado) =>
        Assert.Equal(esperado, RetornaArquivo.Nome(entrada));

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../segredo.png")]
    [InlineData("sub/arquivo.png")]
    public void AbrirRejeitaNomesInvalidosOuTraversal(string nome)
    {
        var servico = new RetornaArquivo(new AmbienteTemporario(diretorio.FullName), NullLogger<RetornaArquivo>.Instance);
        Assert.Null(servico.Abrir(nome));
    }

    [Fact]
    public void TokenServiceGeraJwtValidoComClaimsEsperadas()
    {
        var chave = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("chave-de-teste-com-mais-de-32-bytes-123456"));
        var servico = new TokenService(chave, "ModeloBackEndAPI", "ModeloBackEndAPI.Clients");
        var usuario = new Usuario { Nome = "Teste", Email = "t@example.invalid", EmailNormalizado = "T@EXAMPLE.INVALID" };

        var jwt = servico.CriarToken(usuario);
        var token = new JsonWebTokenHandler().ReadJsonWebToken(jwt);

        Assert.Equal("ModeloBackEndAPI", token.Issuer);
        Assert.Contains("ModeloBackEndAPI.Clients", token.Audiences);
        Assert.Equal(usuario.PublicId.ToString(), token.Subject);
        Assert.Equal(usuario.SessionId.ToString(), token.GetClaim(TokenService.SessionClaim).Value);
        Assert.True(token.ValidTo > DateTime.UtcNow.AddMinutes(55));
    }

    public void Dispose()
    {
        if (diretorio.Exists)
            diretorio.Delete(recursive: true);
    }

    private static IFormFile CriarArquivo(byte[] bytes) =>
        new FormFile(new MemoryStream(bytes), 0, bytes.Length, "Arquivo", "teste.bin");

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
