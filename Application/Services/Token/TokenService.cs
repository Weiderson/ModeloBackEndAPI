using Microsoft.IdentityModel.Tokens;
using ModeloBackEndAPI.Domain.Model;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace ModeloBackEndAPI.Application.Services.Token;

public sealed class TokenService(SymmetricSecurityKey key, string issuer, string audience) : ITokenService
{
    public const string SessionClaim = "session_id";

    public string CriarToken(Usuario usuario)
    {
        var token = new JwtSecurityToken(
            issuer,
            audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, usuario.PublicId.ToString()),
                new Claim(SessionClaim, usuario.SessionId.ToString())
            ],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
