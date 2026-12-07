namespace ModeloBackEndAPI.Domain.Model;

/// <summary>Persiste as alterações da operação no contexto compartilhado.</summary>
public interface IUnitOfWork
{
    /// <summary>Persiste as alterações de um fluxo síncrono.</summary>
    int SaveChanges();

    /// <summary>Persiste as alterações de um fluxo assíncrono.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
