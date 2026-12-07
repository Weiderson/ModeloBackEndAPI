namespace ModeloBackEndAPI.Application.Services;

public sealed class RetornaArquivo(IWebHostEnvironment environment, ILogger<RetornaArquivo> logger)
{
    public const long TamanhoMaximo = 5 * 1024 * 1024;
    public const long TamanhoRequisicao = TamanhoMaximo + 64 * 1024;

    private readonly string raiz = Path.Combine(environment.ContentRootPath, "Armazenamento");

    public static async Task<string?> IdentificarAsync(IFormFile arquivo, CancellationToken cancellationToken)
    {
        if (arquivo.Length is < 8 or > TamanhoMaximo)
            return null;
        var assinatura = new byte[8];
        await using var stream = arquivo.OpenReadStream();
        await stream.ReadExactlyAsync(assinatura, cancellationToken);
        ReadOnlySpan<byte> assinaturaPng = [137, 80, 78, 71, 13, 10, 26, 10];
        if (assinatura.SequenceEqual(assinaturaPng))
            return ".png";
        if (assinatura[0] == 255 && assinatura[1] == 216 && assinatura[2] == 255)
            return ".jpg";
        return null;
    }

    public async Task<string> SalvarAsync(IFormFile arquivo, string extensao, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(raiz);
        var nome = $"{Guid.NewGuid():N}{extensao}";
        try
        {
            await using var stream = new FileStream(Path.Combine(raiz, nome), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            await arquivo.CopyToAsync(stream, cancellationToken);
            return nome;
        }
        catch
        {
            Remover(nome);
            throw;
        }
    }

    public FileStream? Abrir(string nome)
    {
        if (!NomeValido(nome))
            return null;
        try
        {
            return new FileStream(Path.Combine(raiz, nome), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 81920, FileOptions.Asynchronous);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public void Remover(string nome)
    {
        if (!NomeValido(nome))
            return;
        try
        {
            File.Delete(Path.Combine(raiz, nome));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Não foi possível remover um anexo do armazenamento. Tipo de erro {TipoErro}.", ex.GetType().Name);
        }
    }

    public static string Nome(string caminho) => Path.GetFileName(caminho.Replace('\\', '/'));

    private static bool NomeValido(string nome) => !string.IsNullOrWhiteSpace(nome) && nome is not ("." or "..") && nome == Nome(nome)
        && nome.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && nome is not "." and not "..";
}
