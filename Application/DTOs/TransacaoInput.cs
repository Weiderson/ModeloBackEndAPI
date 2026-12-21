using ModeloBackEndAPI.Application.Enums;
using System.ComponentModel.DataAnnotations;

namespace ModeloBackEndAPI.Application.DTOs;

/// <summary>
/// Dados de entrada para registro de uma movimentação bancária.
/// </summary>
public sealed class TransacaoInput
{
    internal const string MensagemTipoObrigatorio = "Informe o tipo da transação.";

    /// <summary>
    /// Identificador da conta de origem.
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")]
    public int ContaId { get; init; }

    /// <summary>
    /// Identificador da conta de destino, obrigatório em transferências.
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "O ID da conta de destino deve ser maior que zero.")]
    public int? ContaId_Destino { get; init; }

    /// <summary>
    /// Descrição da movimentação.
    /// </summary>
    [Required, MaxLength(255)]
    public string Descricao { get; init; } = null!;

    /// <summary>
    /// Tipo da movimentação financeira.
    /// </summary>
    [Required(ErrorMessage = MensagemTipoObrigatorio)]
    [EnumDataType(typeof(TransacaoTipo), ErrorMessage = "Tipo de transação inválido.")]
    public TransacaoTipo? Tipo { get; init; }

    /// <summary>
    /// Valor monetário da movimentação.
    /// </summary>
    public decimal Valor { get; init; }
}
