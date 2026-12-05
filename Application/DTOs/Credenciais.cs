using System.ComponentModel.DataAnnotations;

namespace ModeloBackEndAPI.Application.DTOs;

public sealed class LoginInput
{
    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; init; } = null!;

    [Required, MaxLength(128)]
    public string Senha { get; init; } = null!;
}

public sealed class CadastroUsuarioInput
{
    [Required, MaxLength(150)]
    public string Nome { get; init; } = null!;

    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; init; } = null!;

    [Required, MinLength(12), MaxLength(128)]
    public string Senha { get; init; } = null!;
}

public sealed class AtualizaUsuarioInput
{
    [Required, MaxLength(150)]
    public string Nome { get; init; } = null!;

    [EmailAddress, MaxLength(254)]
    public string? Email { get; init; }

    [Required, MaxLength(128)]
    public string SenhaAtual { get; init; } = null!;

    [Required, MinLength(12), MaxLength(128)]
    public string Senha { get; init; } = null!;
}
