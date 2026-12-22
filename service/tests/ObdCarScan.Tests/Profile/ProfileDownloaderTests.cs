using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Tests.Profile;

public sealed class ProfileDownloaderTests
{
    private const string Base = "https://ejemplo.invalid/";
    private static readonly byte[] Database = "base de datos de prueba"u8.ToArray();

    [Fact]
    public async Task VerifiesBothChecksums()
    {
        var archive = Gzip(Database);
        var (path, sha) = await Download(archive, Sums(archive, Database));

        Assert.Equal(Database, await File.ReadAllBytesAsync(path));
        Assert.Equal(Hash(Database), sha);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectsAnAlteredDownload(bool alterArchive)
    {
        var archive = Gzip(Database);
        var sums = alterArchive ? Sums([1, 2, 3], Database) : Sums(archive, [1, 2, 3]);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Download(archive, sums));

        Assert.Contains("no coincide", error.Message);
    }

    private static async Task<(string Path, string Sha256)> Download(byte[] archive, string sums)
    {
        using var http = new HttpClient(new Handler(new Dictionary<string, byte[]>
        {
            [Base + "SHA256SUMS"] = System.Text.Encoding.UTF8.GetBytes(sums),
            [Base + "bmw.sqlite.gz"] = archive,
        }));
        var directory = Directory.CreateTempSubdirectory("obd-carscan-test-").FullName;
        return await ProfileDownloader.DownloadAsync(http, directory, baseUrl: Base);
    }

    private static string Sums(byte[] archive, byte[] database) =>
        $"{Hash(database)}  bmw.sqlite\n{Hash(archive)}  bmw.sqlite.gz\n";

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
