using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModeloBackEndAPI.Domain.Model;

namespace ModeloBackEndAPI.Application.Services.Token;

/// <summary>
/// Emite tokens JWT assinados com HMAC-SHA256 para autenticação da API.
/// </summary>
public sealed class TokenService(SymmetricSecurityKey key, string issuer, string audience) : ITokenService
{
    /// <summary>
    /// Nome da claim que identifica a sessão ativa do usuário.
    /// </summary>
    public const string SessionClaim = "session_id";

    private static readonly JsonWebTokenHandler Handler = new();
    private readonly SigningCredentials credentials = new(key, SecurityAlgorithms.HmacSha256);

    /// <inheritdoc />
    public string CriarToken(Usuario usuario)
    {
        var agora = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = agora,
            IssuedAt = agora,
            Expires = agora.AddHours(1),
            SigningCredentials = credentials,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = usuario.PublicId.ToString(),
                [SessionClaim] = usuario.SessionId.ToString()
            }
        };

        return Handler.CreateToken(descriptor);
    }
}
