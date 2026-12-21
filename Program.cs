using Asp.Versioning.ApiExplorer;
using ModeloBackEndAPI.Configure;

var builder = WebApplication.CreateBuilder(args);

var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
if (origins.Length > 0)
{
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
        policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod()));
}

builder.Services
    .AddApiConfiguracao(builder.Environment)
    .AddPersistenciaEAplicacao(builder.Configuration, builder.Environment)
    .AddAutenticacaoEAutorizacao(builder.Configuration)
    .AddPoliticasRateLimit();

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

/// <summary>
/// Ponto de entrada da aplicação exposto para testes de integração.
/// </summary>
public partial class Program;
