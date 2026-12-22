using System.IO.Compression;
using System.Security.Cryptography;

namespace ObdCarScan.Diagnostics.Profile;

public sealed record DownloadProgress(string Step, long Received, long? Total);

/// <summary>Descarga bmw-unified-db y comprueba su suma SHA-256 antes de usarla.</summary>
public static class ProfileDownloader
{
    public const string ReleaseBaseUrl = "https://github.com/gediz/bmw-unified-db/releases/latest/download/";
    private const string Archive = "bmw.sqlite.gz";
    private const string Database = "bmw.sqlite";

    /// <returns>Ruta de la base de datos verificada y su SHA-256.</returns>
    public static async Task<(string Path, string Sha256)> DownloadAsync(
        HttpClient http,
        string workDirectory,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string baseUrl = ReleaseBaseUrl)
    {
        Directory.CreateDirectory(workDirectory);
        var sums = ParseSums(await http.GetStringAsync(baseUrl + "SHA256SUMS", cancellationToken));
        var archivePath = System.IO.Path.Combine(workDirectory, Archive);
        var databasePath = System.IO.Path.Combine(workDirectory, Database);

        using (var response = await http.GetAsync(
            baseUrl + Archive, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output = File.Create(archivePath);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 16];
            long received = 0;
            long reported = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                if (received - reported > 1 << 21)
                {
                    reported = received;
                    progress?.Report(new DownloadProgress("Descargando", received, total));
                }
            }

            Verify(Convert.ToHexStringLower(hash.GetHashAndReset()), sums, Archive);
        }

        progress?.Report(new DownloadProgress("Descomprimiendo", 0, null));
        await using (var compressed = File.OpenRead(archivePath))
        await using (var gzip = new GZipStream(compressed, CompressionMode.Decompress))
        await using (var output = File.Create(databasePath))
        {
            await gzip.CopyToAsync(output, cancellationToken);
        }

        File.Delete(archivePath);
        var sha = await HashFileAsync(databasePath, cancellationToken);
        Verify(sha, sums, Database);
        return (databasePath, sha);
    }

    public static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
    }

    internal static Dictionary<string, string> ParseSums(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2 && parts[0].Length == 64)
            .ToDictionary(parts => parts[^1].TrimStart('*').Trim(), parts => parts[0].ToLowerInvariant());

    private static void Verify(string actual, Dictionary<string, string> sums, string file)
    {
        if (!sums.TryGetValue(file, out var expected))
        {
            throw new InvalidDataException($"SHA256SUMS no incluye {file}.");
        }

        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"La suma SHA-256 de {file} no coincide: la descarga está dañada o alterada.");
        }
    }
}
