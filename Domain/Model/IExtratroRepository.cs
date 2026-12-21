namespace ModeloBackEndAPI.Domain.Model;

/// <summary>
/// Define o contrato de consulta de lançamentos para emissão de extrato.
/// </summary>
public interface IExtratroRepository
{
    /// <summary>
    /// Retorna os lançamentos de entrada e saída de uma conta dentro do período em dias informado.
    /// </summary>
    Task<IEnumerable<Transacao>> GetExtratoAsync(
        int id,
        int periodo,
        CancellationToken cancellationToken = default,
        int offset = 0,
        int limite = 50);
}
