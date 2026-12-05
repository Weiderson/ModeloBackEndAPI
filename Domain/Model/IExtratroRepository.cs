namespace ModeloBackEndAPI.Domain.Model;

public interface IExtratroRepository
{
    Task<IEnumerable<Transacao>> GetExtratoAsync(int id, int periodo, CancellationToken cancellationToken = default,
        int offset = 0, int limite = 50);
}
