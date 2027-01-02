using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Profiles;

public sealed record ProfileStatus(
    bool Available, string? Problem, string Path, string? GeneratedAt, string? SourceSha256, bool Generating,
    string? Step, double? Progress);

/// <summary>El perfil con los datos de BMW de los dos coches: cargarlo, y generarlo si falta (T-107, T-110).</summary>
public sealed partial class ProfileManager
{
    private readonly ServiceOptions _options;
    private readonly LogStore _log;
    private readonly ILogger<ProfileManager> _logger;
    private readonly Lock _gate = new();
    private volatile ProfileStore? _store;
    private string? _problem;
    private bool _generating;
    private string? _step;
    private double? _progress;

    public ProfileManager(ServiceOptions options, LogStore log, ILogger<ProfileManager> logger)
    {
        _options = options;
        _log = log;
        _logger = logger;
    }

    public event Action<ProfileStatus>? Changed;

    public ProfileStore? Store => _store;

    /// <summary>
    /// Con qué se interpreta lo que dice un coche: los datos de BMW, que son null mientras no se generen, o las tablas propias, que van
    /// en el programa.
    /// </summary>
    public IVariantTables? For(CarModel model) => model.NeedsBmwData ? _store : ObdTables.Instance;

    public ProfileStatus Status
    {
        get
        {
            lock (_gate)
            {
                var store = _store;
                return new ProfileStatus(store is not null, _problem, _options.Profile, store?.GeneratedAt,
                    store?.SourceSha256, _generating, _step, _progress);
            }
        }
    }

    public void Load()
    {
        var store = ProfileStore.TryOpen(_options.Profile, out var problem);
        if (store is null && !File.Exists(_options.Profile) && File.Exists(_options.OldProfile))
        {
            problem = "Los datos de BMW que hay son de una versión anterior, que solo conocía el E90: vuelve a generarlos.";
        }

        lock (_gate)
        {
            _store = store;
            _problem = problem;
        }

        Changed?.Invoke(Status);
    }

    /// <summary>Descarga bmw-unified-db, la comprueba y genera el perfil, en segundo plano.</summary>
    /// <returns>False si ya se estaba generando.</returns>
    public bool StartGeneration(Func<HttpClient>? http = null, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_generating)
            {
                return false;
            }

            _generating = true;
            _step = "Preparando";
            _progress = null;
        }

        _ = Task.Run(() => GenerateAsync(http ?? (() => new HttpClient { Timeout = TimeSpan.FromMinutes(30) }),
            cancellationToken), CancellationToken.None);
        Changed?.Invoke(Status);
        return true;
    }

    private async Task GenerateAsync(Func<HttpClient> createHttp, CancellationToken cancellationToken)
    {
        var work = Path.Combine(Path.GetDirectoryName(_options.Profile)!, "descarga");
        try
        {
            using var http = createHttp();
            var progress = new Progress<DownloadProgress>(p =>
                Report(p.Step, p.Total is > 0 ? (double)p.Received / p.Total : null));
            var (database, sha) = await ProfileDownloader.DownloadAsync(http, work, progress, cancellationToken);
            var steps = new Progress<string>(step => Report(step, null));
            var result = ProfileBuilder.Build(database, _options.Profile, sha, steps);
            if (_options.OldProfile is { } old)
            {
                // Lo generó una versión anterior y se acaba de sustituir por el nuevo.
                File.Delete(old);
            }

            _log.Audit("perfil generado", new { sha, result.Variants, result.Faults });
            LogGenerated(_logger, result.Variants, result.Faults);
            Finish(null);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException
                                  or UnauthorizedAccessException or TaskCanceledException
                                  or Microsoft.Data.Sqlite.SqliteException)
        {
            LogFailed(_logger, e);
            Finish($"No se pudo generar el perfil: {e.Message}");
        }
        finally
        {
            if (Directory.Exists(work))
            {
                Directory.Delete(work, recursive: true);
            }
        }
    }

    private void Report(string step, double? progress)
    {
        lock (_gate)
        {
            if (!_generating)
            {
                return;
            }

            _step = step;
            _progress = progress;
        }

        Changed?.Invoke(Status);
    }

    private void Finish(string? problem)
    {
        var store = ProfileStore.TryOpen(_options.Profile, out var loadProblem);
        lock (_gate)
        {
            _store = store;
            _generating = false;
            _step = null;
            _progress = null;
            _problem = problem ?? loadProblem;
        }

        Changed?.Invoke(Status);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Perfil generado: {Variants} variantes, {Faults} averías")]
    private static partial void LogGenerated(ILogger logger, int variants, int faults);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo generar el perfil")]
    private static partial void LogFailed(ILogger logger, Exception e);
}
