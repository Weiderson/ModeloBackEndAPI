using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Domain.Model;

namespace ModeloBackEndAPI.Infrastructure.Repositories;

/// <summary>
/// Repositório para consulta paginada de lançamentos do extrato bancário.
/// </summary>
public sealed class ExtratoRepository(Contexto db) : IExtratroRepository
{
    /// <inheritdoc />
    public async Task<IEnumerable<Transacao>> GetExtratoAsync(
        int id,
        int periodo,
        CancellationToken cancellationToken = default,
        int offset = 0,
        int limite = 50)
    {
        var dataLimite = DateTime.UtcNow.AddDays(-periodo);
        return await db.Transacao
            .AsNoTracking()
            .Where(item => (item.ContaId == id || item.ContaId_Destino == id)
                && item.DtInclusao >= dataLimite
                && item.DtExclusao == null)
            .OrderByDescending(item => item.DtInclusao)
            .ThenByDescending(item => item.Id)
            .Skip(offset)
            .Take(limite)
            .ToListAsync(cancellationToken);
    }
}
