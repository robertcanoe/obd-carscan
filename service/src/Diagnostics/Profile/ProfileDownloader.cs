using System.IO.Compression;
using System.Security.Cryptography;

namespace ObdCarScan.Diagnostics.Profile;

public sealed record DownloadProgress(string Step, long Received, long? Total);

/// <param name="ArchiveSha256">Suma del fichero comprimido.</param>
/// <param name="DatabaseSha256">Suma de la base de datos descomprimida.</param>
public sealed record SourceRelease(string Version, string ArchiveSha256, string DatabaseSha256);

/// <summary>
/// Descarga la versión de bmw-unified-db con la que se hicieron las traducciones y la lista de escrituras. Sus sumas
/// van en el programa: ni una versión nueva ni una alterada entran sin que alguien las compruebe antes.
/// </summary>
public static class ProfileDownloader
{
    public static SourceRelease Release { get; } = new(
        "v1.2.0",
        ArchiveSha256: "d60b1a00e3e50f8a45bdb75647f2e3acfea0fc85f32548d29f2664dd51e6c5ad",
        DatabaseSha256: "db586d1dab5625239345203d3149d9f26a2480c6e958991e44b2026aa5fc9b47");

    private const string Releases = "https://github.com/gediz/bmw-unified-db/releases/";
    private const string Archive = "bmw.sqlite.gz";
    private const string Database = "bmw.sqlite";

    /// <summary>La versión fijada y, si ya no está en su sitio, la última: las sumas dicen si es la misma.</summary>
    public static IReadOnlyList<string> Locations { get; } =
        [$"{Releases}download/{Release.Version}/", $"{Releases}latest/download/"];

    /// <returns>Ruta de la base de datos verificada y su SHA-256.</returns>
    public static async Task<(string Path, string Sha256)> DownloadAsync(
        HttpClient http,
        string workDirectory,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? locations = null,
        SourceRelease? release = null)
    {
        Directory.CreateDirectory(workDirectory);
        release ??= Release;
        var archivePath = System.IO.Path.Combine(workDirectory, Archive);
        var databasePath = System.IO.Path.Combine(workDirectory, Database);
        await FetchAsync(http, locations ?? Locations, archivePath, release, progress, cancellationToken);

        progress?.Report(new DownloadProgress("Descomprimiendo", 0, null));
        await using (var compressed = File.OpenRead(archivePath))
        await using (var gzip = new GZipStream(compressed, CompressionMode.Decompress))
        await using (var output = File.Create(databasePath))
        {
            await gzip.CopyToAsync(output, cancellationToken);
        }

        File.Delete(archivePath);
        var sha = await HashFileAsync(databasePath, cancellationToken);
        Verify(sha, release.DatabaseSha256, Database, release);
        return (databasePath, sha);
    }

    private static async Task FetchAsync(
        HttpClient http, IReadOnlyList<string> locations, string target, SourceRelease release,
        IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        for (var i = 0; ; i++)
        {
            using var response = await http.GetAsync(
                locations[i] + Archive, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound && i + 1 < locations.Count)
            {
                continue;
            }

            response.EnsureSuccessStatusCode();
            Verify(await SaveAsync(response, target, progress, cancellationToken), release.ArchiveSha256, Archive, release);
            return;
        }
    }

    private static async Task<string> SaveAsync(
        HttpResponseMessage response, string target, IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var total = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = File.Create(target);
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

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
    }

    private static void Verify(string actual, string expected, string file, SourceRelease release)
    {
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"{file} no es el de la versión {release.Version} de bmw-unified-db: su suma SHA-256 no coincide. " +
                "La descarga está dañada, alterada o es de otra versión.");
        }
    }
}
