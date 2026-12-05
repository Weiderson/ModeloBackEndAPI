using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ModeloBackEndAPI.Configure.Swagger;

internal static class ConfiguracaoOpenApi
{
    public static void ConfigurarDocumento(this OpenApiOptions options, string nome, string versao)
    {
        options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
        options.ShouldInclude = descricao => descricao.GroupName == nome;
        options.AddDocumentTransformer((documento, _, _) =>
        {
            documento.Info.Title = "Modelo de Transação Bancária (.Net 10)";
            documento.Info.Version = versao;
            documento.Components ??= new OpenApiComponents();
            documento.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            documento.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            };
            documento.Security =
            [
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("Bearer", documento)] = []
                }
            ];
            return Task.CompletedTask;
        });
        options.AddOperationTransformer((operacao, contexto, _) =>
        {
            if (contexto.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
                operacao.Security = [];
            return Task.CompletedTask;
        });
    }
}
