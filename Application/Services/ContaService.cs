using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using Npgsql;
using System.Text.Json;

namespace ModeloBackEndAPI.Application.Services;

/// <summary>
/// Centraliza o cadastro, atualização e exclusão lógica de contas bancárias.
/// </summary>
public sealed class ContaService(
    Contexto db,
    IUnitOfWork unitOfWork,
    RetornaReceita receita,
    RetornaArquivo arquivos)
{
    /// <summary>
    /// Cria uma nova conta para o titular autenticado.
    /// </summary>
    public Task<ResultadoOperacao> CriarAsync(Guid titularId, ContaInput input, CancellationToken cancellationToken) =>
        GravarAsync(
            new Conta
            {
                TitularId = titularId,
                Situacao = nameof(Situacao.Ativa),
                DtInclusao = DateTime.UtcNow
            },
            input,
            novo: true,
            cancellationToken);

    /// <summary>
    /// Atualiza os dados e o anexo de uma conta ativa do titular.
    /// </summary>
    public async Task<ResultadoOperacao> AtualizarAsync(
        Guid titularId,
        int id,
        ContaInput input,
        CancellationToken cancellationToken)
    {
        var conta = await db.Conta.Visiveis(titularId).SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (conta is null)
            return ResultadoOperacao.Erro(StatusCodes.Status404NotFound, detalhe: "Conta inexistente.");
        if (!conta.Ativa())
            return ResultadoOperacao.Erro(StatusCodes.Status400BadRequest, detalhe: "Conta inativa.");

        return await GravarAsync(conta, input, novo: false, cancellationToken);
    }

    /// <summary>
    /// Realiza a exclusão lógica de uma conta com saldo zerado.
    /// </summary>
    public async Task<ResultadoOperacao> ExcluirLogicamenteAsync(
        Guid titularId,
        int id,
        CancellationToken cancellationToken)
    {
        var conta = await db.Conta.Visiveis(titularId).SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (conta is null)
            return ResultadoOperacao.Erro(StatusCodes.Status404NotFound, detalhe: "Conta inexistente.");
        if (conta.Saldo != 0)
            return ResultadoOperacao.Erro(
                StatusCodes.Status409Conflict,
                detalhe: "A conta precisa estar com saldo zerado para ser excluída.");

        conta.DtExclusao = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ResultadoOperacao.Ok();
    }

    private async Task<ResultadoOperacao> GravarAsync(
        Conta conta,
        ContaInput input,
        bool novo,
        CancellationToken cancellationToken)
    {
        var extensao = await RetornaArquivo.IdentificarAsync(input.Arquivo, cancellationToken);
        if (extensao is null)
            return ResultadoOperacao.Erro(
                StatusCodes.Status400BadRequest,
                detalhe: "Envie um arquivo PNG ou JPEG de até 5 MiB.");

        if (await db.Conta.AnyAsync(
            item => item.Agencia == input.Agencia && item.Numero == input.Numero && item.Id != conta.Id,
            cancellationToken))
        {
            return ResultadoOperacao.Erro(StatusCodes.Status409Conflict, detalhe: "Conta existente.");
        }

        string? nome;
        try
        {
            nome = (await receita.BuscarAsync(input.Cnpj, cancellationToken))?.Nome;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return ResultadoOperacao.Erro(
                StatusCodes.Status503ServiceUnavailable,
                titulo: "Serviço de consulta de CNPJ indisponível.");
        }

        if (string.IsNullOrWhiteSpace(nome))
            return ResultadoOperacao.Erro(
                StatusCodes.Status400BadRequest,
                detalhe: "O CNPJ informado não pôde ser confirmado na ReceitaWS.");

        var anterior = conta.LocalArquivo;
        var novoArquivo = await arquivos.SalvarAsync(input.Arquivo, extensao, cancellationToken);
        try
        {
            conta.Numero = input.Numero;
            conta.Agencia = input.Agencia;
            conta.Cnpj = input.Cnpj;
            conta.Relacionamento = input.Relacionamento.ToString();
            conta.NomeCompleto = nome;
            conta.LocalArquivo = novoArquivo;

            if (novo)
            {
                var cadastrada = await OperacaoTitular.ExecutarAsync(db, async () =>
                {
                    var titularAtivo = await db.Usuario.AnyAsync(
                        usuario => usuario.PublicId == conta.TitularId && usuario.DtExclusao == null,
                        cancellationToken);
                    if (!titularAtivo)
                        return false;

                    db.Conta.Add(conta);
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                    return true;
                }, cancellationToken);

                if (!cadastrada)
                {
                    arquivos.Remover(novoArquivo);
                    return ResultadoOperacao.Erro(StatusCodes.Status404NotFound, detalhe: "Titular indisponível.");
                }
            }
            else
            {
                conta.DtAlteracao = DateTime.UtcNow;
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            arquivos.Remover(novoArquivo);
            return ResultadoOperacao.Erro(StatusCodes.Status409Conflict, detalhe: "Conta existente.");
        }
        catch
        {
            arquivos.Remover(novoArquivo);
            throw;
        }

        if (!string.IsNullOrEmpty(anterior) && anterior == RetornaArquivo.Nome(anterior))
            arquivos.Remover(anterior);

        return ResultadoOperacao.Ok();
    }
}
