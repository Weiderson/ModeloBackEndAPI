using System.Net;
using System.Net.Http.Json;
using ModeloBackEndAPI.Application.ViewModel;

namespace ModeloBackEndAPI.Application.Services;

public sealed class RetornaReceita(HttpClient client)
{
    public async Task<ReceitaCnpjVM?> BuscarAsync(string cnpj, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync($"cnpj/{Uri.EscapeDataString(cnpj)}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ReceitaCnpjVM>(cancellationToken);
    }
}
