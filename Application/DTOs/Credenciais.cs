using System.ComponentModel.DataAnnotations;

namespace ModeloBackEndAPI.Application.DTOs;

/// <summary>
/// Credenciais de entrada para autenticação de usuário.
/// </summary>
public sealed class LoginInput
{
    /// <summary>
    /// Endereço de e-mail cadastrado.
    /// </summary>
    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; init; } = null!;

    /// <summary>
    /// Senha de acesso do usuário.
    /// </summary>
    [Required, MaxLength(128)]
    public string Senha { get; init; } = null!;
}

/// <summary>
/// Dados de entrada para cadastro de um novo usuário.
/// </summary>
public sealed class CadastroUsuarioInput
{
    /// <summary>
    /// Nome completo do usuário.
    /// </summary>
    [Required, MaxLength(150)]
    public string Nome { get; init; } = null!;

    /// <summary>
    /// Endereço de e-mail único do usuário.
    /// </summary>
    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; init; } = null!;

    /// <summary>
    /// Senha escolhida (entre 12 e 128 caracteres).
    /// </summary>
    [Required, MinLength(12), MaxLength(128)]
    public string Senha { get; init; } = null!;
}

/// <summary>
/// Dados de entrada para atualização cadastral e troca de senha.
/// </summary>
public sealed class AtualizaUsuarioInput
{
    /// <summary>
    /// Novo nome do usuário.
    /// </summary>
    [Required, MaxLength(150)]
    public string Nome { get; init; } = null!;

    /// <summary>
    /// E-mail do usuário para confirmação opcional.
    /// </summary>
    [EmailAddress, MaxLength(254)]
    public string? Email { get; init; }

    /// <summary>
    /// Senha atual do usuário para validação.
    /// </summary>
    [Required, MaxLength(128)]
    public string SenhaAtual { get; init; } = null!;

    /// <summary>
    /// Nova senha desejada (entre 12 e 128 caracteres).
    /// </summary>
    [Required, MinLength(12), MaxLength(128)]
    public string Senha { get; init; } = null!;
}
