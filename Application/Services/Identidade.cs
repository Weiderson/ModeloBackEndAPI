using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace ModeloBackEndAPI.Application.Services;

internal static class Identidade
{
    public static Guid Id(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirst(JwtRegisteredClaimNames.Sub)!.Value);
}
