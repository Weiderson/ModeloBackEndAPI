using System.Buffers;

namespace ModeloBackEndAPI.Application.Services;

/// <summary>
/// Gerencia validação, armazenamento, leitura e remoção segura de anexos de contas.
/// </summary>
public sealed class RetornaArquivo(IWebHostEnvironment environment, ILogger<RetornaArquivo> logger)
{
    /// <summary>
    /// Tamanho máximo permitido para o arquivo enviado (5 MiB).
    /// </summary>
    public const long TamanhoMaximo = 5 * 1024 * 1024;

    /// <summary>
    /// Limite total da requisição multipart incluindo metadados.
    /// </summary>
    public const long TamanhoRequisicao = TamanhoMaximo + 64 * 1024;

    private static readonly SearchValues<char> CaracteresInvalidosNome =
        SearchValues.Create(Path.GetInvalidFileNameChars());

    private static ReadOnlySpan<byte> AssinaturaPng => [137, 80, 78, 71, 13, 10, 26, 10];
    private static ReadOnlySpan<byte> AssinaturaJpeg => [255, 216, 255];

    private readonly string raiz = Path.Combine(environment.ContentRootPath, "Armazenamento");

    /// <summary>
    /// Identifica a extensão do arquivo a partir dos magic bytes (PNG ou JPEG).
    /// </summary>
    public static async Task<string?> IdentificarAsync(IFormFile arquivo, CancellationToken cancellationToken)
    {
        if (arquivo.Length is < 8 or > TamanhoMaximo)
            return null;

        var assinatura = new byte[8];
        await using var stream = arquivo.OpenReadStream();
        await stream.ReadExactlyAsync(assinatura, cancellationToken);

        if (assinatura.AsSpan().SequenceEqual(AssinaturaPng))
            return ".png";
        if (assinatura.AsSpan(0, 3).SequenceEqual(AssinaturaJpeg))
            return ".jpg";
        return null;
    }

    /// <summary>
    /// Grava o arquivo no armazenamento local com nome aleatório.
    /// </summary>
    public async Task<string> SalvarAsync(IFormFile arquivo, string extensao, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(raiz);
        var nome = $"{Guid.NewGuid():N}{extensao}";
        try
        {
            await using var stream = new FileStream(
                Path.Combine(raiz, nome),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous);
            await arquivo.CopyToAsync(stream, cancellationToken);
            return nome;
        }
        catch
        {
            Remover(nome);
            throw;
        }
    }

    /// <summary>
    /// Abre um fluxo de leitura para o anexo solicitado, validando o nome do arquivo.
    /// </summary>
    public FileStream? Abrir(string nome)
    {
        if (!NomeValido(nome))
            return null;
        try
        {
            return new FileStream(
                Path.Combine(raiz, nome),
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                81920,
                FileOptions.Asynchronous);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Remove um anexo do armazenamento local, registrando aviso em caso de falha de I/O.
    /// </summary>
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
            logger.LogWarning(
                "Não foi possível remover um anexo do armazenamento. Tipo de erro {TipoErro}.",
                ex.GetType().Name);
        }
    }

    /// <summary>
    /// Extrai apenas o nome do arquivo normalizando separadores de diretório.
    /// </summary>
    public static string Nome(string caminho) => Path.GetFileName(caminho.Replace('\\', '/'));

    private static bool NomeValido(string nome) =>
        !string.IsNullOrWhiteSpace(nome)
        && nome is not ("." or "..")
        && nome == Nome(nome)
        && !nome.AsSpan().ContainsAny(CaracteresInvalidosNome);
}
