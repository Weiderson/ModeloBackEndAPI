using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Infrastructure;
using System.Data;

namespace ModeloBackEndAPI.Application.Services;

internal static class OperacaoTitular
{
    private static readonly SemaphoreSlim EscritasInMemory = new(1);

    // O cadastro e o arquivamento consultam o mesmo titular antes de gravar.
    // Serializar essas operações impede que uma conta seja criada depois da conferência dos saldos.
    public static async Task<T> ExecutarAsync<T>(Contexto db, Func<Task<T>> operacao, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            await using var transacao = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var resultado = await operacao();
            await transacao.CommitAsync(cancellationToken);
            return resultado;
        }

        await EscritasInMemory.WaitAsync(cancellationToken);
        try
        {
            return await operacao();
        }
        finally
        {
            EscritasInMemory.Release();
        }
    }
}
