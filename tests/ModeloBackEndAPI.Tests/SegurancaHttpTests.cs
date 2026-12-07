using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace ModeloBackEndAPI.Tests;

[Collection("Banco PostgreSQL")]
public sealed class SegurancaHttpTests
{
    private const string Senha = "senha de teste longa";
    private static readonly byte[] Anexo = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3];

    [Fact]
    public async Task SwaggerPublicaOpenApi31ComVersoesSeparadasEAutenticacao()
    {
        using var api = new ApiDeTeste();
        using var cliente = api.CriarCliente();
        using var interfaceSwagger = await cliente.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, interfaceSwagger.StatusCode);

        foreach (var versao in new[] { "v1", "v2" })
        {
            var documento = await cliente.GetFromJsonAsync<JsonElement>($"/swagger/{versao}/swagger.json");
            Assert.StartsWith("3.1.", documento.GetProperty("openapi").GetString());
            Assert.Equal("Modelo de Transação Bancária (.Net 10)", documento.GetProperty("info").GetProperty("title").GetString());
            Assert.Equal($"{versao[1..]}.0", documento.GetProperty("info").GetProperty("version").GetString());
            var seguranca = documento.GetProperty("components").GetProperty("securitySchemes");
            Assert.Equal("bearer", seguranca.GetProperty("Bearer").GetProperty("scheme").GetString());
            Assert.True(documento.GetProperty("security")[0].TryGetProperty("Bearer", out _));

            var rotas = documento.GetProperty("paths");
            Assert.All(rotas.EnumerateObject(), rota => Assert.StartsWith($"/api/{versao}/", rota.Name));
            var login = rotas.GetProperty($"/api/{versao}/Usuario/Login").GetProperty("post");
            Assert.Empty(login.GetProperty("security").EnumerateArray());

            if (versao == "v1")
            {
                var upload = rotas.GetProperty("/api/v1/Conta").GetProperty("post");
                Assert.True(upload.GetProperty("requestBody").GetProperty("content").TryGetProperty("multipart/form-data", out _));
                var atualizacao = rotas.GetProperty("/api/v1/Conta/{id}").GetProperty("put");
                Assert.True(atualizacao.GetProperty("requestBody").GetProperty("content").TryGetProperty("multipart/form-data", out _));
                var movimento = rotas.GetProperty("/api/v1/Transacao").GetProperty("post");
                Assert.Contains(movimento.GetProperty("parameters").EnumerateArray(), parametro =>
                    parametro.GetProperty("name").GetString() == "Idempotency-Key" &&
                    parametro.GetProperty("in").GetString() == "header");
                Assert.True(movimento.GetProperty("responses").TryGetProperty("409", out _));
            }
        }
    }

    [PostgreSqlFact]
    public async Task ReenviosConcorrentesNaoDuplicamTransferenciaEChaveReutilizadaComOutroValorGeraConflito()
    {
        var conexao = Environment.GetEnvironmentVariable(PostgreSqlFactAttribute.ConnectionVariable);
        using var api = new ApiDeTeste(conexao);
        await using var escopo = api.Services.CreateAsyncScope();
        var db = escopo.ServiceProvider.GetRequiredService<Contexto>();
        await db.Database.MigrateAsync();

        var origem = await CriarUsuarioAsync(api, 100m);
        var destino = await CriarUsuarioAsync(api, 10m);
        using var cliente = await LoginAsync(api, origem.Usuario);
        var rota = $"/api/v1/Transacao?ContaId={origem.Conta.Id}&ContaId_Destino={destino.Conta.Id}&Tipo=Transferencia&Descricao=Teste";
        var chave = Guid.NewGuid().ToString("N");

        using var chaveInvalida = CriarMovimentacao(rota, "12.50", new string('x', 129));
        using var rejeitada = await cliente.SendAsync(chaveInvalida);
        using var erroValidacao = await rejeitada.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(HttpStatusCode.BadRequest, rejeitada.StatusCode);
        Assert.True(erroValidacao!.RootElement.GetProperty("errors").TryGetProperty("Idempotency-Key", out _));

        using var primeiro = CriarMovimentacao(rota, "12.50", chave);
        using var segundo = CriarMovimentacao(rota, "12.5", chave);
        var respostas = await Task.WhenAll(cliente.SendAsync(primeiro), cliente.SendAsync(segundo));
        foreach (var resposta in respostas)
        {
            using (resposta)
                Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        }

        using var alteracao = CriarMovimentacao(rota, "13", chave);
        using var conflito = await cliente.SendAsync(alteracao);
        var problema = await LerProblemaAsync(conflito, HttpStatusCode.Conflict);
        Assert.Contains("já foi usada", problema.Detail);

        var chaveNova = Guid.NewGuid().ToString("N");
        using var pedidoRecusado = CriarMovimentacao(rota, "500", chaveNova);
        using var recusada = await cliente.SendAsync(pedidoRecusado);
        Assert.Equal(HttpStatusCode.BadRequest, recusada.StatusCode);
        using var pedidoValido = CriarMovimentacao(rota, "5", chaveNova);
        using var aceita = await cliente.SendAsync(pedidoValido);
        Assert.Equal(HttpStatusCode.OK, aceita.StatusCode);

        Assert.Equal(82.50m, await db.Conta.Where(x => x.Id == origem.Conta.Id).Select(x => x.Saldo).SingleAsync());
        Assert.Equal(27.50m, await db.Conta.Where(x => x.Id == destino.Conta.Id).Select(x => x.Saldo).SingleAsync());
        Assert.Equal(2, await db.Transacao.CountAsync(x => x.ContaId == origem.Conta.Id));

        var extrato = await cliente.GetFromJsonAsync<string[]>(
            $"/api/v1/Extrato/Extrato?ContaId={origem.Conta.Id}&ExtratoPeriodo=Dia");
        Assert.Equal(2, extrato!.Count(linha => linha.Contains("Transferencia", StringComparison.Ordinal)));
    }

    private static HttpRequestMessage CriarMovimentacao(string rota, string valor, string chave)
    {
        var mensagem = new HttpRequestMessage(HttpMethod.Post, rota + "&Valor=" + valor);
        mensagem.Headers.Add("Idempotency-Key", chave);
        return mensagem;
    }

    [Fact]
    public async Task ContaEAnexoSoFicamDisponiveisAoTitular()
    {
        using var api = new ApiDeTeste();
        using var anonimo = api.CriarCliente();
        Assert.Equal(HttpStatusCode.OK, (await anonimo.GetAsync("/swagger/v1/swagger.json")).StatusCode);
        var titular = await CriarUsuarioAsync(api, 0);
        var outro = await CriarUsuarioAsync(api, 0);
        using var clienteTitular = await LoginAsync(api, titular.Usuario);
        using var clienteOutro = await LoginAsync(api, outro.Usuario);

        var rotaConta = $"/api/v2/Conta/{titular.Conta.Id}";
        var rotaAnexo = $"/api/v1/Conta/Download/{titular.Conta.LocalArquivo}";

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync(rotaConta)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync(rotaAnexo)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clienteTitular.GetAsync(rotaConta)).StatusCode);
        var anexo = await clienteTitular.GetAsync(rotaAnexo);
        Assert.Equal(HttpStatusCode.OK, anexo.StatusCode);
        Assert.Equal(Anexo, await anexo.Content.ReadAsByteArrayAsync());
        using var contaNegada = await clienteOutro.GetAsync(rotaConta);
        var problemaConta = await LerProblemaAsync(contaNegada, HttpStatusCode.NotFound);
        Assert.Equal("Conta inexistente.", problemaConta.Detail);
        using var anexoNegado = await clienteOutro.GetAsync(rotaAnexo);
        var problemaAnexo = await LerProblemaAsync(anexoNegado, HttpStatusCode.NotFound);
        Assert.Equal("Anexo inexistente.", problemaAnexo.Detail);
    }

    [Theory]
    [InlineData(1, -10)]
    [InlineData(1, 10)]
    [InlineData(2, -10)]
    [InlineData(2, 10)]
    public async Task ExclusaoComSaldoNaoZeradoRetornaConflitoEMantemSessao(int versao, int saldo)
    {
        using var api = new ApiDeTeste();
        var titular = await CriarUsuarioAsync(api, saldo);
        using var cliente = await LoginAsync(api, titular.Usuario);

        using var exclusaoConta = await cliente.DeleteAsync($"/api/v{versao}/Conta/{titular.Conta.Id}");
        var problemaConta = await LerProblemaAsync(exclusaoConta, HttpStatusCode.Conflict);
        Assert.Equal("A conta precisa estar com saldo zerado para ser excluída.", problemaConta.Detail);
        using var exclusao = await cliente.DeleteAsync($"/api/v{versao}/Usuario/{titular.Usuario.Email}");
        await LerProblemaAsync(exclusao, HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync($"/api/v2/Conta/{titular.Conta.Id}")).StatusCode);
        await using var escopo = api.Services.CreateAsyncScope();
        var db = escopo.ServiceProvider.GetRequiredService<Contexto>();
        Assert.Null((await db.Usuario.SingleAsync()).DtExclusao);
        var conta = await db.Conta.SingleAsync();
        Assert.Equal((decimal)saldo, conta.Saldo);
        Assert.Null(conta.DtExclusao);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ExclusaoComSaldoZeroArquivaDadosERevogaToken(int versao)
    {
        using var api = new ApiDeTeste();
        var titular = await CriarUsuarioAsync(api, 0);
        using var cliente = await LoginAsync(api, titular.Usuario);
        var rotaUsuario = $"/api/v{versao}/Usuario/{titular.Usuario.Email}";

        Assert.Equal(HttpStatusCode.OK, (await cliente.DeleteAsync(rotaUsuario)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync(rotaUsuario)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await cliente.GetAsync($"/api/v1/Conta/Download/{titular.Conta.LocalArquivo}")).StatusCode);

        using var anonimo = api.CriarCliente();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonimo.PostAsJsonAsync($"/api/v{versao}/Usuario/Login",
                new { titular.Usuario.Email, Senha })).StatusCode);

        await using var escopo = api.Services.CreateAsyncScope();
        var db = escopo.ServiceProvider.GetRequiredService<Contexto>();
        Assert.NotNull((await db.Usuario.SingleAsync()).DtExclusao);
        var conta = await db.Conta.SingleAsync();
        Assert.NotNull(conta.DtExclusao);
        Assert.Equal("Inativa", conta.Situacao);
        Assert.True(File.Exists(Path.Combine(api.DiretorioAnexos, titular.Conta.LocalArquivo)));
    }

    [Fact]
    public async Task MovimentacaoSemTipoRetornaErroDeValidacao()
    {
        using var api = new ApiDeTeste();
        var titular = await CriarUsuarioAsync(api, 100);
        using var cliente = await LoginAsync(api, titular.Usuario);
        var rota = $"/api/v1/Transacao?ContaId={titular.Conta.Id}&Descricao=Teste";

        using var semTipo = await cliente.PostAsync(rota + "&Valor=10", null);
        await VerificarErroDeCampoAsync(semTipo, "Tipo", "Informe o tipo da transação.");

        using var valorInvalido = await cliente.PostAsync(rota + "&Tipo=Saque&Valor=0", null);
        var problema = await LerProblemaAsync(valorInvalido, HttpStatusCode.BadRequest);
        Assert.Contains("até duas casas decimais", problema.Detail);
    }

    [Fact]
    public async Task RotasDeContaRejeitamIdentificadoresNaoPositivos()
    {
        using var api = new ApiDeTeste();
        var titular = await CriarUsuarioAsync(api, 0);
        using var cliente = await LoginAsync(api, titular.Usuario);
        const string mensagem = "O ID da conta deve ser maior que zero.";
        (string Rota, string Campo)[] rotas =
        [
            ("/api/v1/Conta/0", "id"),
            ("/api/v2/Conta/-1", "id"),
            ("/api/v1/Extrato/Saldo/0", "ContaId"),
            ("/api/v1/Extrato/Extrato?ContaId=0", "ContaId"),
            ("/api/v1/Transacao/0", "id")
        ];
        foreach (var (rota, campo) in rotas)
        {
            using var resposta = await cliente.GetAsync(rota);
            await VerificarErroDeCampoAsync(resposta, campo, mensagem);
        }
    }

    [Fact]
    public async Task ListagensVaziasRetornamSucessoEAConsultaDeExtratoIncluiOSaldo()
    {
        using var api = new ApiDeTeste();
        var titular = await CriarUsuarioAsync(api, 30);
        using var cliente = await LoginAsync(api, titular.Usuario);

        foreach (var rota in new[] { "/api/v1/Conta?offset=1", "/api/v1/Transacao", $"/api/v1/Transacao/{titular.Conta.Id}" })
        {
            using var resposta = await cliente.GetAsync(rota);
            Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
            var itens = await resposta.Content.ReadFromJsonAsync<object[]>();
            Assert.NotNull(itens);
            Assert.Empty(itens);
        }

        using var extrato = await cliente.GetAsync($"/api/v1/Extrato/Extrato?ContaId={titular.Conta.Id}&ExtratoPeriodo=Dia");
        Assert.Equal(HttpStatusCode.OK, extrato.StatusCode);
        var linhas = await extrato.Content.ReadFromJsonAsync<string[]>();
        Assert.NotNull(linhas);
        Assert.Equal(3, linhas.Length);
        Assert.Contains("SALDO: 30", linhas[1]);
    }

    [Fact]
    public async Task TrocaDeSenhaRecusadaExplicaQueASenhaAtualEstaIncorreta()
    {
        using var api = new ApiDeTeste();
        var titular = await CriarUsuarioAsync(api, 0);
        using var cliente = await LoginAsync(api, titular.Usuario);

        using var resposta = await cliente.PutAsJsonAsync("/api/v1/Usuario", new
        {
            titular.Usuario.Nome,
            SenhaAtual = "senha incorreta",
            Senha = "nova senha de teste"
        });

        var problema = await LerProblemaAsync(resposta, HttpStatusCode.BadRequest);
        Assert.Equal("A senha atual está incorreta.", problema.Detail);
    }

    private static async Task<ProblemDetails> LerProblemaAsync(HttpResponseMessage resposta, HttpStatusCode status)
    {
        Assert.Equal(status, resposta.StatusCode);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType?.MediaType);
        var problema = await resposta.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problema);
        Assert.Equal((int)status, problema.Status);
        return problema;
    }

    private static async Task VerificarErroDeCampoAsync(HttpResponseMessage resposta, string campo, string mensagem)
    {
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType?.MediaType);
        var problema = await resposta.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problema);
        Assert.Equal(400, problema.Status);
        Assert.Contains(mensagem, problema.Errors[campo]);
    }

    private static async Task<(Usuario Usuario, Conta Conta)> CriarUsuarioAsync(ApiDeTeste api, decimal saldo)
    {
        await using var escopo = api.Services.CreateAsyncScope();
        var db = escopo.ServiceProvider.GetRequiredService<Contexto>();
        var usuario = ExclusaoUsuarioTests.CriarUsuario();
        escopo.ServiceProvider.GetRequiredService<UsuarioService>().DefinirSenha(usuario, Senha);

        var conta = ExclusaoUsuarioTests.CriarConta(usuario.PublicId, saldo);
        conta.LocalArquivo = $"{Guid.NewGuid():N}.png";
        Directory.CreateDirectory(api.DiretorioAnexos);
        await File.WriteAllBytesAsync(Path.Combine(api.DiretorioAnexos, conta.LocalArquivo), Anexo);
        db.AddRange(usuario, conta);
        await db.SaveChangesAsync();
        return (usuario, conta);
    }

    private static async Task<HttpClient> LoginAsync(ApiDeTeste api, Usuario usuario)
    {
        var cliente = api.CriarCliente();
        using var resposta = await cliente.PostAsJsonAsync("/api/v1/Usuario/Login", new { usuario.Email, Senha });
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var token = await resposta.Content.ReadFromJsonAsync<RespostaLogin>();
        Assert.False(string.IsNullOrWhiteSpace(token?.Token));
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.Token);
        return cliente;
    }

    private sealed record RespostaLogin(string Token);

    private sealed class ApiDeTeste(string? conexao = null) : WebApplicationFactory<Program>
    {
        private readonly DirectoryInfo diretorio = Directory.CreateTempSubdirectory("modelo-api-test-");
        private readonly string chaveJwt = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

        public string DiretorioAnexos => Path.Combine(diretorio.FullName, "Armazenamento");

        public HttpClient CriarCliente() => CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = chaveJwt,
                    ["ConnectionStrings:DefaultConnection"] = conexao ?? ""
                }));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                if (conexao is null)
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<Contexto>>();
                    services.AddDbContext<Contexto>(options => options.UseInMemoryDatabase(diretorio.Name));
                }
                services.RemoveAll<RetornaArquivo>();
                services.AddSingleton(provider => new RetornaArquivo(new AmbienteDeArquivos(diretorio.FullName),
                    provider.GetRequiredService<ILogger<RetornaArquivo>>()));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && diretorio.Exists)
                diretorio.Delete(recursive: true);
        }
    }

    private sealed class AmbienteDeArquivos(string raiz) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "ModeloBackEndAPI.Tests";
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = raiz;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = raiz;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
