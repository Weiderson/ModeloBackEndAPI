namespace ModeloBackEndAPI.Domain.Model;

internal sealed class IdempotenciaTransacao
{
    public Guid TitularId { get; init; }
    public required string ChaveHash { get; init; }
    public required string PedidoHash { get; init; }
}
