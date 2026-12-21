using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ModeloBackEndAPI.Application.Services;
using ModeloBackEndAPI.Application.Services.Token;
using ModeloBackEndAPI.Configure.Swagger;
using ModeloBackEndAPI.Domain.Model;
using ModeloBackEndAPI.Infrastructure;
using ModeloBackEndAPI.Infrastructure.Repositories;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;

namespace ModeloBackEndAPI.Configure;

internal static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApiConfiguracao(this IServiceCollection services, IHostEnvironment environment)
    {
        services.AddControllers().AddJsonOptions(options =>
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddProblemDetails();
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddEndpointsApiExplorer();
        services.AddApiVersioning(options =>
        {
            options.ReportApiVersions = true;
            options.ApiVersionReader = new UrlSegmentApiVersionReader();
        }).AddMvc().AddApiExplorer(options =>
        {
            options.GroupNameFormat = "'v'VVV";
            options.SubstituteApiVersionInUrl = true;
        });

        if (environment.IsDevelopment())
        {
            services.AddOpenApi("v1", options => options.ConfigurarDocumento("v1", "1.0"));
            services.AddOpenApi("v2", options => options.ConfigurarDocumento("v2", "2.0"));
        }

        return services;
    }

    public static IServiceCollection AddPersistenciaEAplicacao(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString) && !environment.IsDevelopment())
            throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection para o PostgreSQL.");

        services.AddDbContext<Contexto>(options =>
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                options.UseInMemoryDatabase("desafiobackend");
            else
                options.UseNpgsql(connectionString);
        });

        services.AddScoped<IExtratroRepository, ExtratoRepository>();
        services.AddScoped<IPasswordHasher<Usuario>, PasswordHasher<Usuario>>();
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<Contexto>());
        services.AddScoped<UsuarioService>();
        services.AddScoped<ContaService>();
        services.AddScoped<TransacaoService>();
        services.AddHttpClient<RetornaReceita>(client =>
        {
            client.BaseAddress = new Uri("https://www.receitaws.com.br/v1/");
            client.Timeout = TimeSpan.FromSeconds(5);
        }).RemoveAllLoggers();
        services.AddSingleton<RetornaArquivo>();

        return services;
    }

    public static IServiceCollection AddAutenticacaoEAutorizacao(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var jwtKey = configuration["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
            throw new InvalidOperationException("Configure Jwt:Key com pelo menos 32 bytes.");

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
        var issuer = configuration["Jwt:Issuer"] ?? "ModeloBackEndAPI";
        var audience = configuration["Jwt:Audience"] ?? "ModeloBackEndAPI.Clients";

        services.AddSingleton<ITokenService>(_ => new TokenService(signingKey, issuer, audience));

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = signingKey,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.Zero
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var principal = context.Principal;
                    if (!Guid.TryParse(principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var subject)
                        || !Guid.TryParse(principal?.FindFirst(TokenService.SessionClaim)?.Value, out var session)
                        || subject == Guid.Empty || session == Guid.Empty)
                    {
                        context.Fail("Token inválido.");
                        return;
                    }

                    var db = context.HttpContext.RequestServices.GetRequiredService<Contexto>();
                    var exists = await db.Usuario.AnyAsync(
                        user => user.PublicId == subject && user.SessionId == session && user.DtExclusao == null,
                        context.HttpContext.RequestAborted);
                    if (!exists)
                        context.Fail("Sessão inválida.");
                }
            };
        });

        services.AddAuthorizationBuilder().SetFallbackPolicy(
            new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return services;
    }

    public static IServiceCollection AddPoliticasRateLimit(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("credenciais", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1)
                }));
            options.AddPolicy("arquivos", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1)
                }));
        });

        return services;
    }
}
