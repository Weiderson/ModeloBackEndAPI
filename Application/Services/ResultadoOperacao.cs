using Microsoft.AspNetCore.Mvc;

namespace ModeloBackEndAPI.Application.Services;

/// <summary>
/// Representa o resultado de uma operação de aplicação que pode retornar sucesso ou erro HTTP.
/// </summary>
public readonly record struct ResultadoOperacao(
    bool Sucesso,
    int StatusCode = StatusCodes.Status200OK,
    string? Titulo = null,
    string? Detalhe = null)
{
    /// <summary>
    /// Cria um resultado bem-sucedido.
    /// </summary>
    public static ResultadoOperacao Ok() => new(true);

    /// <summary>
    /// Cria um resultado de erro com código HTTP e detalhes para <c>ProblemDetails</c>.
    /// </summary>
    public static ResultadoOperacao Erro(int statusCode, string? detalhe = null, string? titulo = null) =>
        new(false, statusCode, titulo, detalhe);

    /// <summary>
    /// Converte o resultado em uma resposta HTTP padrão do controller.
    /// </summary>
    public IActionResult ParaActionResult(ControllerBase controller) =>
        Sucesso
            ? controller.Ok()
            : controller.Problem(statusCode: StatusCode, title: Titulo, detail: Detalhe);
}
