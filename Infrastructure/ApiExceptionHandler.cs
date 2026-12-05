using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ModeloBackEndAPI.Infrastructure;

public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var conflito = exception is DbUpdateConcurrencyException or SqlException { Number: 1205 or 1222 }
            or DbUpdateException { InnerException: SqlException { Number: 1205 or 1222 } };
        var status = conflito ? StatusCodes.Status409Conflict : StatusCodes.Status500InternalServerError;
        if (!conflito)
            logger.LogError("Falha na API. Tipo {TipoErro}. Solicitação {TraceId}.", exception.GetType().Name, context.TraceIdentifier);
        context.Response.StatusCode = status;
        var details = new ProblemDetails
        {
            Status = status,
            Title = conflito ? "O registro foi alterado. Atualize os dados e tente novamente." : "Falha interna na solicitação."
        };
        if (!await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = details }))
            await context.Response.WriteAsJsonAsync(details, options: null, contentType: "application/problem+json", cancellationToken);
        return true;
    }
}
