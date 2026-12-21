using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ModeloBackEndAPI.Infrastructure;

/// <summary>
/// Manipulador global de exceções que converte conflitos de concorrência e erros internos em <see cref="ProblemDetails"/>.
/// </summary>
public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var erroBanco = exception is DbUpdateException atualizacao ? atualizacao.InnerException : exception;
        var conflito = exception is DbUpdateConcurrencyException || erroBanco is PostgresException
        {
            SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.LockNotAvailable
        };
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
