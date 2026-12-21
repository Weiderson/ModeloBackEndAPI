using ModeloBackEndAPI.Application.Enums;
using System.ComponentModel.DataAnnotations;

namespace ModeloBackEndAPI.Application.DTOs;

/// <summary>
/// Dados de entrada para criação e atualização de conta bancária.
/// </summary>
public sealed class ContaInput
{
    /// <summary>
    /// CNPJ com 14 dígitos numéricos.
    /// </summary>
    [Required, RegularExpression("[0-9]{14}")]
    public string Cnpj { get; init; } = null!;

    /// <summary>
    /// Número da conta (até 20 caracteres numéricos ou hífen).
    /// </summary>
    [Required, RegularExpression("[0-9][0-9-]{0,19}")]
    public string Numero { get; init; } = null!;

    /// <summary>
    /// Número da agência (até 20 caracteres numéricos ou hífen).
    /// </summary>
    [Required, RegularExpression("[0-9][0-9-]{0,19}")]
    public string Agencia { get; init; } = null!;

    /// <summary>
    /// Categoria de relacionamento da conta.
    /// </summary>
    [EnumDataType(typeof(Relacionamento))]
    public Relacionamento Relacionamento { get; init; }

    /// <summary>
    /// Documento anexo (PNG ou JPEG) vinculado à conta.
    /// </summary>
    [Required]
    public IFormFile Arquivo { get; init; } = null!;
}
