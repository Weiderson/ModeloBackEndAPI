using ModeloBackEndAPI.Application.ViewModel;
using System.Net;
using System.Net.Http.Json;

namespace ModeloBackEndAPI.Application.Services;

/// <summary>
/// Cliente HTTP para consulta cadastral de CNPJ na ReceitaWS.
/// </summary>
public sealed class RetornaReceita(HttpClient client)
{
    /// <summary>
    /// Consulta os dados públicos de um CNPJ na ReceitaWS.
    /// </summary>
    public async Task<ReceitaCnpjVM?> BuscarAsync(string cnpj, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync($"cnpj/{Uri.EscapeDataString(cnpj)}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ReceitaCnpjVM>(cancellationToken);
    }
}
