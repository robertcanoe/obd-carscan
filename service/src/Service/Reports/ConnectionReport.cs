using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Cable;
using ObdCarScan.Service.Connection;
using ObdCarScan.Service.Faults;
using ObdCarScan.Service.Ports;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Reports;

/// <summary>Lo que sale en un informe de conexión.</summary>
/// <param name="Computer">El sistema operativo. Ni el nombre del equipo ni el del usuario.</param>
/// <param name="Adapter">El adaptador OBD conectado, si lo hay.</param>
/// <param name="Validated">Los valores en vivo que el usuario ha contrastado en este coche.</param>
public sealed record ConnectionFacts(
    CarModel Car, DateTimeOffset GeneratedAt, DataOrigin Origin, string Computer, bool ReadOnly, bool Profile, string? Session,
    AdapterView? Adapter, PortReport Ports, IReadOnlyList<StoredCableCheck> Checks, RepeatedReading Repeated, IReadOnlyList<ModuleSummary> Modules,
    IReadOnlyList<ScanSummary> Scans, IReadOnlyList<RequestCount> Requests, IReadOnlyList<TelegramRecord> Failures,
    IReadOnlyDictionary<string, DateTimeOffset> Validated);

/// <summary>
/// Cómo ha ido la conexión con el coche: con qué cable, qué ha contestado, qué ha fallado y qué se ha enviado. Sirve para saber si
/// se puede uno fiar de lo leído y para enseñárselo a otra persona: no lleva el bastidor ni ninguna respuesta del coche.
/// </summary>
public static class ConnectionReport
{
    public static string Write(ConnectionFacts facts)
    {
        var page = new ReportPage($"Informe de conexión {facts.Car.Chassis}", $"Informe de conexión · {facts.Car.Name}", facts.Origin);
        page.Paragraph($"Informe del {ReportPage.Date(facts.GeneratedAt)} · OBD CarScan {AppInfo.Version} · {facts.Computer}", "muted");
        Summary(page, facts);
        Ports(page, facts.Ports);
        Checks(page, facts.Car, facts.Checks);
        Modules(page, facts.Car, facts.Modules);
        Scans(page, facts);
        Requests(page, facts.Car, facts.Requests);
        Failures(page, facts.Car, facts.Failures);
        if (facts.Validated.Count > 0)
        {
            page.Heading("Valores contrastados en este coche");
            page.Table(["Valor", "Cuándo"],
                facts.Validated.OrderBy(v => v.Value).Select(v => (IReadOnlyList<string?>)[v.Key, ReportPage.Date(v.Value)]));
        }

        page.Html.Append("<footer>");
        page.Paragraph("Este informe no lleva el bastidor, ni las respuestas del coche, ni datos de quien lo ha hecho.");
        page.Html.Append("</footer>");
        return page.Finish();
    }

    private static void Summary(ReportPage page, ConnectionFacts facts)
    {
        var foreign = facts.Requests.Where(r => !IsKnownRead(r)).Sum(r => r.Sent);
        var sent = facts.Requests.Sum(r => r.Sent);
        page.Facts(
            ("Estado", facts.Session),
            ("Adaptador", facts.Adapter is null ? null : string.Join(" · ", new[]
            {
                facts.Adapter.Name, facts.Adapter.Firmware, facts.Adapter.Serial is { } serial ? $"n.º {serial}" : null,
                facts.Adapter.Warning,
            }.OfType<string>())),
            ($"Comprobación del {facts.Car.Cable.Word()}", facts.Checks is [var last, ..] ? last.Result.Summary : "Sin hacer."),
            ("Escaneos seguidos iguales", $"{facts.Repeated.Equal} (con {facts.Repeated.Needed} se da por buena la lectura)"),
            ("Datos de BMW", !facts.Car.NeedsBmwData ? null
                : facts.Profile ? "Generados." : "Sin generar: las averías no tienen nombre."),
            ("Qué puede faltar", facts.Car.Unread),
            ("Modo", facts.ReadOnly ? "Solo lectura." : "NO es de solo lectura."),
            ("Peticiones anotadas", foreign == 0
                ? $"{sent}, y todas son lecturas conocidas."
                : $"{sent}, y {foreign} NO son lecturas conocidas."));
    }

    private static void Ports(ReportPage page, PortReport ports)
    {
        page.Heading("Qué hay en los USB");
        if (ports.Ports.Count == 0)
        {
            page.Paragraph("No había ningún puerto USB serie al hacer el informe.");
        }

        foreach (var port in ports.Ports)
        {
            page.Facts(
                ("Puerto", port.BestPath),
                ("Chip", $"{port.Chip}{(port.UsbId is null ? "" : $" ({port.UsbId})")}"),
                ("Revisión", port.Revision),
                ("Producto", port.Product),
                ("Número de serie", port.Serial),
                ("Controlador", port.Driver),
                ("Latencia", port.LatencyMs is { } ms ? $"{ms} ms" : null),
                ("Permiso para abrirlo", port.Accessible ? "sí" : "NO"),
                ("Lo está usando", port.Users.Count == 0 ? null : string.Join(", ", port.Users.Select(u => u.Name))),
                ("Avisos", port.Advice.Count == 0 ? null : string.Join(" ", port.Advice.Select(a => a.Text))));
        }

        foreach (var advice in ports.System)
        {
            page.Paragraph(advice.Text);
        }
    }

    private static void Checks(ReportPage page, CarModel car, IReadOnlyList<StoredCableCheck> checks)
    {
        page.Heading($"Comprobaciones del {car.Cable.Word()}");
        if (checks.Count == 0)
        {
            page.Paragraph("No se ha hecho ninguna.");
        }

        foreach (var check in checks)
        {
            var result = check.Result;
            page.Paragraph($"{ReportPage.Date(check.At)} · {result.Summary}");
            page.Paragraph(string.Join(" · ", new[]
            {
                result.Cable.Firmware is null ? null : result.Cable.Product, result.Cable.Firmware ?? result.Cable.Chip,
                result.Cable.Serial is { } serial ? $"n.º {serial}" : null,
                result.Cable.LatencyMs is { } ms ? $"latencia {ms} ms" : null, car.NeedsBmwData ? result.Engine : null,
                result.Voltage is { } volts ? $"{volts.ToString("0.0", ReportPage.Spanish)} V" : null,
            }.OfType<string>()), "muted");
            if (result.Series.Count > 0)
            {
                page.Table(
                    ["Prueba", "Enviadas", "Bien", "Rechazadas", "Sin respuesta", "Dañadas", "Cambiadas", "Sin eco", "Mediana", "95 %", "Peor"],
                    result.Series.Select(s => (IReadOnlyList<string?>)
                    [
                        s.Title, $"{s.Sent} de {s.Planned}", $"{s.Answered}", $"{s.Rejected}", $"{s.Silent}", $"{s.Damaged}",
                        $"{s.Changed}", $"{s.NoEcho}", Milliseconds(s.Timing?.Median), Milliseconds(s.Timing?.Percentile95),
                        Milliseconds(s.Timing?.Maximum),
                    ]));
            }
        }
    }

    /// <remarks>La variante es cosa de las tablas de BMW: en los demás coches no dice nada.</remarks>
    private static void Modules(ReportPage page, CarModel car, IReadOnlyList<ModuleSummary> modules)
    {
        string?[] Row(string address, string name, string? variant, params string?[] rest) =>
            car.NeedsBmwData ? [address, name, variant, .. rest] : [address, name, .. rest];

        page.Heading("Centralitas");
        page.Table(Row("Dirección", "Centralita", "Variante", "Pieza", "Última lectura", "Averías")!, modules.Select(m => (IReadOnlyList<string?>)Row(
            $"0x{m.Address:X2}", $"{m.ShortName} · {m.Name}",
            m.Sgbd is null ? "no identificada" : m.Immature ? $"{m.Sgbd} (provisional)" : m.Sgbd, m.PartNumber,
            m.State switch
            {
                ModuleState.NotScanned => "sin escanear",
                ModuleState.NoResponse => "no contestó",
                ModuleState.Unreadable => $"no se leyó: {m.Problem}",
                _ => "leída",
            },
            m.State is ModuleState.NoFaults or ModuleState.Faults ? $"{m.FaultCount}" : null)));
    }

    private static void Scans(ReportPage page, ConnectionFacts facts)
    {
        page.Heading("Escaneos");
        if (facts.Scans.Count == 0)
        {
            page.Paragraph("No se ha escaneado este coche.");
            return;
        }

        if (facts.Repeated.Differences.Count > 0)
        {
            page.Paragraph($"El n.º {facts.Repeated.Compared} y el siguiente no leyeron lo mismo: {string.Join(" ", facts.Repeated.Differences)}");
        }

        page.Table(["N.º", "Cuándo", "Contestaron", "Sin leer", "Averías", "Batería", "Resultado"], facts.Scans.Select(s => (IReadOnlyList<string?>)
        [
            $"{s.Id}", ReportPage.Date(s.StartedAt), $"{s.Modules}", $"{s.ModulesWithoutAnswer}", $"{s.Faults}",
            s.Voltage is { } volts ? $"{volts.ToString("0.0", ReportPage.Spanish)} V" : null,
            (s.Complete ? "completo" : "incompleto") + (s.Scope is null ? "" : ", módulos sueltos") + (s.Problem is null ? "" : $": {s.Problem}"),
        ]));
    }

    private static void Requests(ReportPage page, CarModel car, IReadOnlyList<RequestCount> requests)
    {
        page.Heading("Qué se ha enviado al coche");
        page.Paragraph(
            "Solo a este, desde que se usa la aplicación. Las lecturas automáticas que salen bien (valores en vivo, tensión y velocidad) " +
            "no se anotan: serían miles.", "muted");
        page.Table(
            ["Petición", "A quién", "Veces", "Bien", "Rechazadas", "Sin respuesta", "Dañadas", $"Fallo del {car.Cable.Word()}", "Repetidas", "Media"],
            requests.GroupBy(r => (Kind: Name(r), r.Addressing)).Select(group => (IReadOnlyList<string?>)
            [
                group.Key.Kind, group.Key.Addressing == "functional" ? "a todas" : "a una",
                $"{group.Sum(r => r.Sent)}", $"{group.Sum(r => r.Ok)}", $"{group.Sum(r => r.Rejected)}", $"{group.Sum(r => r.Silent)}",
                $"{group.Sum(r => r.Damaged)}", $"{group.Sum(r => r.CableError)}", $"{group.Sum(r => r.Resent)}",
                Milliseconds(group.Sum(r => r.AverageMs * r.Sent) / group.Sum(r => r.Sent)),
            ]));
        const string Retried =
            "Una lectura que se queda sin respuesta, o a la que le llega dañada, se intenta una segunda vez y aquí cuenta como una. ";
        page.Paragraph(car.Cable == CableKind.Obd
            ? Retried + "«Repetidas»: el adaptador no oyó bien la petición y se le volvió a escribir. Con uno bueno son cero."
            : "A una pregunta a todas contestan varias centralitas: por eso puede haber más respuestas que veces. " + Retried +
                "«Repetidas»: se perdió su eco, que lo devuelve el propio cable. Con un cable bueno son cero.", "muted");
    }

    private static void Failures(ReportPage page, CarModel car, IReadOnlyList<TelegramRecord> failures)
    {
        if (failures.Count == 0)
        {
            return;
        }

        page.Heading($"Los últimos {failures.Count} fallos de comunicación");
        page.Table(["Cuándo", "Dirección", "Petición", "Qué pasó", "Tardó", "Motor de diagnosis"], failures.Select(f => (IReadOnlyList<string?>)
        [
            f.At.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", ReportPage.Spanish), $"0x{f.Address:X2}", f.Request,
            Enum.TryParse<ExchangeStatus>(f.Status, out var status) ? Describe(status, car) : f.Status, Milliseconds(f.DurationMs), f.Error,
        ]));
    }

    /// <summary>Una petición con la forma exacta de las que se permiten.</summary>
    public static bool IsKnownRead(RequestCount request)
    {
        var data = Convert.FromHexString(request.Request);
        return request.Addressing == "functional"
            ? Answers.IsIdentification(data)
            : HardLimits.Shape(data) == OperationClass.Read || ObdRequests.IsRead(data);
    }

    private static string Name(RequestCount request) => !IsKnownRead(request)
        ? $"{request.Request}: NO es una lectura conocida"
        : request.Request switch
        {
            "1A80" => "1A 80 · quién es",
            "1802FFFF" => "18 02 FF FF · lista de averías",
            "222000" => "22 20 00 · memoria de información",
            "221001" => "22 10 01 · intervalos de servicio",
            "221010" => "22 10 10 · bastidor",
            ['1', '7', ..] => "17 … · detalle de una avería",
            "22F150" => "22 F1 50 · quién es",
            "22F190" => "22 F1 90 · bastidor",
            "22F101" => "22 F1 01 · piezas y programas (comprobación del cable)",
            "19020C" => "19 02 0C · lista de averías",
            ['1', '9', '0', '4', ..] => "19 04 … · datos de una avería",
            ['1', '9', '0', '6', ..] => "19 06 … · contadores de una avería",
            "19022D" => "19 02 2D · lista de averías",
            "22F187" => "22 F1 87 · número de pieza",
            "22F189" => "22 F1 89 · versión del programa",
            "22F197" => "22 F1 97 · nombre de la centralita",
            ['2', '2', ..] => "22 … · un valor en vivo",
            ['0', '1', ..] => "01 … · valores en vivo del motor",
            ['0', '2', ..] => "02 … · datos guardados con una avería del motor",
            "03" => "03 · averías confirmadas del motor",
            "07" => "07 · averías pendientes del motor",
            "0A" => "0A · averías permanentes del motor",
            "0902" => "09 02 · bastidor",
            "0904" => "09 04 · programa del motor (comprobación del adaptador)",
            _ => "2C 10 … · valores en vivo",
        };

    private static string Describe(ExchangeStatus status, CarModel car) => status switch
    {
        ExchangeStatus.NoResponse => "sin respuesta",
        ExchangeStatus.StillBusy => "pidió tiempo y no contestó",
        ExchangeStatus.CommError => "respuesta dañada",
        ExchangeStatus.CableError => $"fallo del {car.Cable.Word()}",
        _ => status.ToString(),
    };

    private static string? Milliseconds(double? value) => value is { } ms ? $"{ms.ToString("0", ReportPage.Spanish)} ms" : null;
}
