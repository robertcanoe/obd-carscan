using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Tests.Profile;

public sealed class ProfileDownloaderTests
{
    private const string Base = "https://ejemplo.invalid/fijada/";
    private const string Latest = "https://ejemplo.invalid/ultima/";
    private static readonly byte[] Database = "base de datos de prueba"u8.ToArray();

    [Fact]
    public async Task VerifiesBothChecksums()
    {
        var archive = Gzip(Database);
        var (path, sha) = await Download(archive, Release(archive, Database));

        Assert.Equal(Database, await File.ReadAllBytesAsync(path));
        Assert.Equal(Hash(Database), sha);
    }

    [Fact]
    public async Task UsesTheLatestOnlyIfTheFixedVersionIsGoneAndItIsTheSame()
    {
        var archive = Gzip(Database);

        var (path, _) = await Download(archive, Release(archive, Database), Latest);
        Assert.Equal(Database, await File.ReadAllBytesAsync(path));

        // Una versión nueva en «la última» no entra sin comprobarla: sus tablas podrían haber cambiado.
        var newer = Gzip("otra versión"u8.ToArray());
        var error = await Assert.ThrowsAsync<InvalidDataException>(
            () => Download(newer, Release(archive, Database), Latest));
        Assert.Contains("no coincide", error.Message);
    }

    [Fact]
    public void TheProgramCarriesTheChecksumsOfTheVersionItUses()
    {
        Assert.Equal(64, ProfileDownloader.Release.ArchiveSha256.Length);
        Assert.Equal(64, ProfileDownloader.Release.DatabaseSha256.Length);
        Assert.Contains($"/download/{ProfileDownloader.Release.Version}/", ProfileDownloader.Locations[0],
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectsAnAlteredDownload(bool alterArchive)
    {
        var archive = Gzip(Database);
        var release = alterArchive ? Release([1, 2, 3], Database) : Release(archive, [1, 2, 3]);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Download(archive, release));

        Assert.Contains("no coincide", error.Message);
    }

    private static async Task<(string Path, string Sha256)> Download(
        byte[] archive, SourceRelease release, string from = Base)
    {
        using var http = new HttpClient(new Handler(new Dictionary<string, byte[]>
        {
            [from + "bmw.sqlite.gz"] = archive,
        }));
        var directory = Directory.CreateTempSubdirectory("obd-carscan-test-").FullName;
        return await ProfileDownloader.DownloadAsync(http, directory, locations: [Base, Latest], release: release);
    }

    private static SourceRelease Release(byte[] archive, byte[] database) =>
        new("prueba", Hash(archive), Hash(database));

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static byte[] Gzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(data);
        }

        return output.ToArray();
    }

    private sealed class Handler(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(files.TryGetValue(request.RequestUri!.ToString(), out var content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
