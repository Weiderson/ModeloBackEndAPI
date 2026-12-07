using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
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

var builder = WebApplication.CreateBuilder(args);
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Configure Jwt:Key com pelo menos 32 bytes.");

var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
var issuer = builder.Configuration["Jwt:Issuer"] ?? "ModeloBackEndAPI";
var audience = builder.Configuration["Jwt:Audience"] ?? "ModeloBackEndAPI.Clients";

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddApiVersioning(options =>
{
    options.ReportApiVersions = true;
    options.ApiVersionReader = new UrlSegmentApiVersionReader();
}).AddMvc().AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi("v1", options => options.ConfigurarDocumento("v1", "1.0"));
    builder.Services.AddOpenApi("v2", options => options.ConfigurarDocumento("v2", "2.0"));
}

var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
if (origins.Length > 0)
{
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
        policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod()));
}

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString) && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection para o PostgreSQL.");

builder.Services.AddDbContext<Contexto>(options =>
{
    if (string.IsNullOrWhiteSpace(connectionString))
        options.UseInMemoryDatabase("desafiobackend");
    else
        options.UseNpgsql(connectionString);
});
builder.Services.AddScoped<IExtratroRepository, ExtratoRepository>();
builder.Services.AddScoped<IPasswordHasher<Usuario>, PasswordHasher<Usuario>>();
builder.Services.AddScoped<IUnitOfWork>(services => services.GetRequiredService<Contexto>());
builder.Services.AddScoped<UsuarioService>();
builder.Services.AddScoped<ITokenService>(_ => new TokenService(signingKey, issuer, audience));
builder.Services.AddHttpClient<RetornaReceita>(client =>
{
    client.BaseAddress = new Uri("https://www.receitaws.com.br/v1/");
    client.Timeout = TimeSpan.FromSeconds(5);
}).RemoveAllLoggers();
builder.Services.AddSingleton<RetornaArquivo>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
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
            var exists = await db.Usuario.AnyAsync(user => user.PublicId == subject
                && user.SessionId == session && user.DtExclusao == null, context.HttpContext.RequestAborted);
            if (!exists)
                context.Fail("Sessão inválida.");
        }
    };
});
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(
    new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddRateLimiter(options =>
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

var app = builder.Build();
app.UseExceptionHandler();
app.UseHttpsRedirection();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi("/swagger/{documentName}/swagger.json").AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        var versions = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();
        foreach (var version in versions.ApiVersionDescriptions)
            options.SwaggerEndpoint($"/swagger/{version.GroupName}/swagger.json", $"ModeloBackEndAPI - {version.GroupName}");
    });
}

app.UseRouting();
if (origins.Length > 0)
    app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.Run();

public partial class Program { }
