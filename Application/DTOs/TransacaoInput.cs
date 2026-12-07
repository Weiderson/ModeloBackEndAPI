using System.ComponentModel.DataAnnotations;
using ModeloBackEndAPI.Application.Enums;

namespace ModeloBackEndAPI.Application.DTOs;

public sealed class TransacaoInput
{
    internal const string MensagemTipoObrigatorio = "Informe o tipo da transação.";

    [Range(1, int.MaxValue, ErrorMessage = "O ID da conta deve ser maior que zero.")]
    public int ContaId { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "O ID da conta de destino deve ser maior que zero.")]
    public int? ContaId_Destino { get; init; }

    [Required, MaxLength(255)]
    public string Descricao { get; init; } = null!;

    [Required(ErrorMessage = MensagemTipoObrigatorio)]
    [EnumDataType(typeof(TransacaoTipo), ErrorMessage = "Tipo de transação inválido.")]
    public TransacaoTipo? Tipo { get; init; }

    public decimal Valor { get; init; }
}
