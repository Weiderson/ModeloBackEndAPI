using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Application.Services.Token;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Xunit;

namespace ModeloBackEndAPI.Tests;

public sealed class ExclusaoUsuarioTests
{
    [Theory]
    [InlineData(false, 25, 0)]
    [InlineData(false, 0, -25)]
    [InlineData(true, 25, -25)]
    public async Task BloqueiaQualquerSaldoDiferenteDeZero(bool v2, int saldoPrimeira, int saldoSegunda)
    {
        await using var db = CriarContexto();
        var usuario = CriarUsuario();
        db.AddRange(usuario, CriarConta(usuario.PublicId, saldoPrimeira), CriarConta(usuario.PublicId, saldoSegunda));
        await db.SaveChangesAsync();

        var resposta = await ExcluirAsync(db, usuario, v2);

        var conflito = Assert.IsType<ObjectResult>(resposta);
        Assert.Equal(409, Assert.IsType<ProblemDetails>(conflito.Value).Status);
        db.ChangeTracker.Clear();
        Assert.Null((await db.Usuario.SingleAsync()).DtExclusao);
        Assert.All(await db.Conta.ToListAsync(), conta => Assert.Null(conta.DtExclusao));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArquivaSomenteOsDadosDoTitularEPreservaTransferenciasCompartilhadas(bool v2)
    {
        await using var db = CriarContexto();
        var usuario = CriarUsuario();
        var sessao = usuario.SessionId;
        var conta = CriarConta(usuario.PublicId, 0);
        var segundaConta = CriarConta(usuario.PublicId, 0);
        var outraConta = CriarConta(Guid.NewGuid(), 70);
        db.AddRange(usuario, conta, segundaConta, outraConta);
        await db.SaveChangesAsync();
        var entrada = CriarTransacao(outraConta, conta);
        var saida = CriarTransacao(conta, outraConta);
        var interna = CriarTransacao(conta, segundaConta);
        var pagamento = CriarTransacao(conta, null);
        db.AddRange(entrada, saida, interna, pagamento);
        await db.SaveChangesAsync();

        var resposta = await ExcluirAsync(db, usuario, v2);

        Assert.IsType<OkResult>(resposta);
        db.ChangeTracker.Clear();
        var arquivado = await db.Usuario.SingleAsync();
        Assert.NotNull(arquivado.DtExclusao);
        Assert.NotEqual(sessao, arquivado.SessionId);
        var contasArquivadas = await db.Conta.Where(item => item.TitularId == usuario.PublicId).ToListAsync();
        Assert.Equal(2, contasArquivadas.Count);
        Assert.All(contasArquivadas, item =>
        {
            Assert.Equal(arquivado.DtExclusao, item.DtExclusao);
            Assert.Equal("Inativa", item.Situacao);
            Assert.Equal("anexo.png", item.LocalArquivo);
        });
        var contraparte = await db.Conta.SingleAsync(item => item.Id == outraConta.Id);
        Assert.Null(contraparte.DtExclusao);
        Assert.Equal(70m, contraparte.Saldo);
        var transacoes = await db.Transacao.ToDictionaryAsync(item => item.Id!.Value);
        Assert.Equal(4, transacoes.Count);
        Assert.NotNull(transacoes[interna.Id!.Value].DtExclusao);
        Assert.NotNull(transacoes[pagamento.Id!.Value].DtExclusao);
        Assert.Null(transacoes[entrada.Id!.Value].DtExclusao);
        Assert.Null(transacoes[saida.Id!.Value].DtExclusao);
    }

    [Fact]
    public async Task UsuarioSemContasPodeSerArquivado()
    {
        await using var db = CriarContexto();
        var usuario = CriarUsuario();
        db.Add(usuario);
        await db.SaveChangesAsync();

        Assert.IsType<OkResult>(await ExcluirAsync(db, usuario, v2: true));
        Assert.NotNull((await db.Usuario.SingleAsync()).DtExclusao);
    }

    internal static Task<IActionResult> ExcluirAsync(Contexto db, Usuario usuario, bool v2)
    {
        var usuarios = new UsuarioService(db, db, new PasswordHasher<Usuario>());
        var tokens = new TokenService(new SymmetricSecurityKey(new byte[32]), "teste", "teste");
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, usuario.PublicId.ToString())], "Teste"));
        var contexto = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } };
        return v2
            ? new Controllers.v2.UsuarioController(usuarios, tokens) { ControllerContext = contexto }
                .Delete(usuario.Email, CancellationToken.None)
            : new Controllers.v1.UsuarioController(db, db, usuarios, tokens) { ControllerContext = contexto }
                .Delete(usuario.Email, CancellationToken.None);
    }

    private static Contexto CriarContexto() =>
        new(new DbContextOptionsBuilder<Contexto>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            new ConfigurationBuilder().Build());

    internal static Usuario CriarUsuario()
    {
        var email = $"{Guid.NewGuid():N}@example.invalid";
        return new Usuario { Nome = "Titular", Email = email, EmailNormalizado = UsuarioService.NormalizarEmail(email) };
    }

    internal static Conta CriarConta(Guid titularId, decimal saldo) => new()
    {
        Agencia = "1234",
        Numero = Guid.NewGuid().ToString("N")[..16],
        Cnpj = "12345678901234",
        Relacionamento = nameof(Application.Enums.Relacionamento.Comum),
        Situacao = "Ativa",
        LocalArquivo = "anexo.png",
        Saldo = saldo,
        TitularId = titularId
    };

    internal static Transacao CriarTransacao(Conta origem, Conta? destino) => new()
    {
        ContaId = origem.Id!.Value,
        ContaId_Destino = destino?.Id,
        Descricao = "Lançamento de teste",
        DtInclusao = DateTime.UtcNow,
        Tipo = destino is null ? "Pagamento" : "Transferencia",
        Valor = 10
    };
}
