using System.ComponentModel.DataAnnotations;
using ModeloBackEndAPI.Application.Enums;

namespace ModeloBackEndAPI.Application.DTOs;

public sealed class ContaInput
{
    [Required, RegularExpression("[0-9]{14}")]
    public string Cnpj { get; init; } = null!;

    [Required, RegularExpression("[0-9][0-9-]{0,19}")]
    public string Numero { get; init; } = null!;

    [Required, RegularExpression("[0-9][0-9-]{0,19}")]
    public string Agencia { get; init; } = null!;

    [EnumDataType(typeof(Relacionamento))]
    public Relacionamento Relacionamento { get; init; }

    [Required]
    public IFormFile Arquivo { get; init; } = null!;
}
