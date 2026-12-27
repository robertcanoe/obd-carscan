using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace ObdCarScan.Diagnostics.Profile;

public sealed record ProfileBuildResult(int Variants, int Faults, int Parameters, int ImmatureVariants, long Bytes);

/// <summary>
/// Extrae de bmw-unified-db lo que necesitan los dos coches: las centralitas de los E8x/E9x y las de la primera generación de la
/// serie F, a la que pertenece el F31. El perfil contiene datos de BMW: se queda en el ordenador del usuario y nunca se sube.
/// </summary>
public static partial class ProfileBuilder
{
    private const string PcodeSgbd = "t_pcod";

    /// <summary>El índice de una centralita de la serie F tiene tres bytes; el de una de la E, dos.</summary>
    private const int LastKwpIndex = 0xFFFF;

    /// <summary>Tablas cuyo contenido forma parte de la huella de una variante.</summary>
    private static readonly string[] FingerprintTables =
    [
        "FARTTEXTE", "FARTTEXTEERWEITERT", "FARTTEXTEINDIVIDUELL", "FARTTYP", "FDETAILSTRUKTUR", "FORTTEXTE",
        "FUMWELTMATRIX", "FUMWELTTEXTE", "MESSWERTETAB",
    ];

    /// <summary>Columnas de <c>FARTTYP</c> y el bit de síntoma al que corresponden.</summary>
    private static readonly (string Column, byte Bit)[] SymptomColumns = [("MAX", 1), ("MIN", 2), ("SIG", 4), ("PLAUS", 8)];

    [GeneratedRegex("\"E[89][0-9]\"")]
    private static partial Regex E8xE9xChassis();

    /// <summary>Del F01 al F36 y sus versiones M: comparten centralitas entre sí, y BMW las anota con el primero que las llevó.</summary>
    [GeneratedRegex("\"F(0[1-7]|1[0-8]|2[0-6]|3[0-6]|8[0-7])\"")]
    private static partial Regex FirstFChassis();

    public static ProfileBuildResult Build(
        string sourcePath, string outputPath, string sourceSha256, IProgress<string>? progress = null)
    {
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("No se encuentra la base de datos de origen.", sourcePath);
        }

        var temporary = outputPath + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.Delete(temporary);
        using (var source = OpenReadOnly(sourcePath))
        using (var target = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = temporary, Pooling = false }.ToString()))
        {
            target.Open();
            Execute(target, ProfileSchema.Sql);
            using var transaction = target.BeginTransaction();

            progress?.Report("Leyendo la asignación de variantes");
            var (sgbds, uds) = CopyRouting(source, target);
            progress?.Report($"Extrayendo {sgbds.Count} variantes");
            var variants = 0;
            var immature = 0;
            var faults = 0;
            var parameters = 0;
            foreach (var sgbd in sgbds)
            {
                var variant = ReadVariant(source, sgbd);
                if (variant is null)
                {
                    continue;
                }

                var tables = ReadTables(source, sgbd);
                var isUds = uds.Contains(sgbd);
                faults += CopyTexts(source, target, sgbd);
                if (isUds)
                {
                    CopyEnvironment(target, sgbd, tables, UdsBytes);
                    parameters += CopyParameters(target, sgbd, tables, "SG_FUNKTIONEN");
                }
                else
                {
                    CopySymptoms(target, sgbd, tables);
                    CopyFaultTypes(target, sgbd, tables);
                    CopyExtendedTypes(target, sgbd, tables);
                    CopyEnvironmentLists(target, sgbd, tables);
                    CopyEnvironment(target, sgbd, tables, _ => null);
                    CopyDetailLayout(target, sgbd, tables);
                    parameters += CopyParameters(target, sgbd, tables, "MESSWERTETAB");
                    CopyCbsKinds(target, sgbd, tables);
                    CopySuppliers(target, sgbd, tables);
                }

                var services = Documented(source, sgbd);
                Insert(target, "variant", sgbd, variant.Value.EcuName, variant.Value.Revision, variant.Value.Comment,
                    SourceValues.IsImmatureRevision(variant.Value.Revision) ? 1 : 0, Fingerprint(tables, services),
                    (int)services, isUds ? null : ExtendedGroups(tables), isUds ? "uds" : "kwp");
                variants++;
                if (SourceValues.IsImmatureRevision(variant.Value.Revision))
                {
                    immature++;
                }
            }

            progress?.Report("Extrayendo los textos de los códigos P");
            CopyPcodes(source, target);
            Insert(target, "meta", "schema_version", ProfileSchema.Version.ToString(CultureInfo.InvariantCulture));
            Insert(target, "meta", "source", "gediz/bmw-unified-db");
            Insert(target, "meta", "source_sha256", sourceSha256);
            Insert(target, "meta", "generated_at", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            transaction.Commit();
            Execute(target, "VACUUM");

            progress?.Report("Perfil generado");
            target.Close();
            File.Move(temporary, outputPath, overwrite: true);
            return new ProfileBuildResult(variants, faults, parameters, immature, new FileInfo(outputPath).Length);
        }
    }

    private static SqliteConnection OpenReadOnly(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    /// <returns>Las variantes que entran en el perfil, y cuáles de ellas son de la serie F.</returns>
    private static (List<string> Sgbds, HashSet<string> Uds) CopyRouting(SqliteConnection source, SqliteConnection target)
    {
        var rows = new List<(string Sgbd, string Address, string Index, string Chassis, string? Raw, string? Group)>();
        using (var reader = Query(source,
            "SELECT sgbd, diag_address, sgbd_index, chassis, addr_raw, ecu_group FROM routing " +
            "WHERE diag_address IS NOT NULL AND sgbd_index IS NOT NULL"))
        {
            while (reader.Read())
            {
                rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2),
                    Text(reader, 3) ?? "[]", Text(reader, 4), Text(reader, 5)));
            }
        }

        // Las SGBD con alguna entrada E8x/E9x y las que BMW monta en la familia E89X (la de E8x y E9x:
        // muchas solo figuran con el chasis E60 o E70), con todas sus entradas de asignación.
        var family = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = Query(source, "SELECT DISTINCT sgbd FROM vehicle_ecu WHERE chassis = 'E89'"))
        {
            while (reader.Read())
            {
                if (Text(reader, 0) is { } sgbd)
                {
                    family.Add(sgbd);
                }
            }
        }

        var sgbds = rows
            .Where(r => E8xE9xChassis().IsMatch(r.Chassis) || family.Contains(r.Sgbd))
            .Select(r => r.Sgbd)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var row in rows.Where(r => sgbds.Contains(r.Sgbd)))
        {
            if (Assignment(row.Address, row.Index) is var (address, index) && index <= LastKwpIndex)
            {
                Insert(target, "routing", address, index, SourceValues.Family(row.Raw), row.Sgbd, row.Chassis, row.Group);
            }
        }

        // De la serie F, todas menos los motores: de esos, solo las DDE del N47, que son las que puede llevar el F31.
        var engines = N47Engines(source);
        var uds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows.Where(r => !sgbds.Contains(r.Sgbd) && FirstFChassis().IsMatch(r.Chassis)))
        {
            if (Assignment(row.Address, row.Index) is var (address, index) && index > LastKwpIndex
                && (address is not (0x12 or 0x13) || engines.Contains(row.Sgbd)))
            {
                uds.Add(row.Sgbd);
            }
        }

        foreach (var row in rows.Where(r => uds.Contains(r.Sgbd)))
        {
            if (Assignment(row.Address, row.Index) is var (address, index) && index > LastKwpIndex)
            {
                Insert(target, "routing", address, index, null, row.Sgbd, row.Chassis, row.Group);
            }
        }

        return ([.. sgbds.Union(uds).Order(StringComparer.Ordinal)], uds);
    }

    private static (long Address, long Index)? Assignment(string address, string index) =>
        SourceValues.TryHex(address, out var a) && SourceValues.TryHex(index, out var i)
        && a is >= 0 and <= 0xFF && i is >= 0 and <= 0xFFFFFF
            ? (a, i)
            : null;

    /// <summary>Las electrónicas de motor que BMW describe para el N47.</summary>
    private static HashSet<string> N47Engines(SqliteConnection source)
    {
        var engines = new HashSet<string>(StringComparer.Ordinal);
        using var reader = Query(source, "SELECT sgbd FROM ecu_engine WHERE engine = 'N47'");
        while (reader.Read())
        {
            engines.Add(reader.GetString(0));
        }

        return engines;
    }

    private static (string EcuName, string? Revision, string? Comment)? ReadVariant(SqliteConnection source, string sgbd)
    {
        using var reader = Query(source,
            "SELECT ecu_name, revision, comment FROM ecu_variant WHERE sgbd = $p0", sgbd);
        return reader.Read() ? (Text(reader, 0) ?? sgbd, Text(reader, 1), Text(reader, 2)) : null;
    }

    private sealed record Table(IReadOnlyList<string> Columns, List<string?[]> Rows)
    {
        public int Column(string name) =>
            Columns.Select((c, i) => (c, i))
                .FirstOrDefault(x => string.Equals(x.c, name, StringComparison.OrdinalIgnoreCase), (c: "", i: -1)).i;

        public string? Cell(string?[] row, string column)
        {
            var index = Column(column);
            return index >= 0 && index < row.Length ? row[index] : null;
        }
    }

    /// <summary>Las tablas de una variante, por nombre en mayúsculas.</summary>
    private static Dictionary<string, Table> ReadTables(SqliteConnection source, string sgbd)
    {
        var columns = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        using (var reader = Query(source, "SELECT name, columns FROM ecu_table WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                columns[reader.GetString(0)] = JsonSerializer.Deserialize<string[]>(Text(reader, 1) ?? "[]") ?? [];
            }
        }

        var tables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
        using (var reader = Query(source,
            "SELECT \"table\", cells FROM table_row WHERE sgbd = $p0 ORDER BY \"table\", idx", sgbd))
        {
            while (reader.Read())
            {
                var name = reader.GetString(0);
                if (!tables.TryGetValue(name, out var table))
                {
                    table = new Table(columns.GetValueOrDefault(name) ?? [], []);
                    tables[name] = table;
                }

                table.Rows.Add(JsonSerializer.Deserialize<string?[]>(Text(reader, 1) ?? "[]") ?? []);
            }
        }

        return tables;
    }

    private static int CopyTexts(SqliteConnection source, SqliteConnection target, string sgbd)
    {
        var seen = new HashSet<(string, long)>();
        var faults = 0;
        using var reader = Query(source,
            "SELECT code, location_text, source_table FROM dtc WHERE sgbd = $p0 ORDER BY rowid", sgbd);
        while (reader.Read())
        {
            var kind = Text(reader, 2)?.ToUpperInvariant() switch
            {
                "FORTTEXTE" => "fault",
                "IORTTEXTE" => "info",
                _ => null,
            };
            var text = Text(reader, 1);
            if (kind is null || text is null || !SourceValues.TryHex(Text(reader, 0), out var code)
                || code is <= 0 or 0xFFFF or >= 0xFFFFFF || !seen.Add((kind, code)))
            {
                continue;
            }

            Insert(target, "text", sgbd, kind, code, SourceValues.FaultText(text, code));
            if (kind == "fault")
            {
                faults++;
            }
        }

        return faults;
    }

    private static void CopySymptoms(SqliteConnection target, string sgbd, Dictionary<string, Table> tables)
    {
        if (!tables.TryGetValue("FARTTEXTE", out var table))
        {
            return;
        }

        var seen = new HashSet<long>();
        foreach (var row in table.Rows)
        {
            if (SourceValues.TryHex(table.Cell(row, "ARTNR"), out var code) && seen.Add(code)
                && SourceValues.Text(table.Cell(row, "ARTTEXT")) is { } text)
            {
                Insert(target, "text", sgbd, "symptom", code, text);
            }
        }
    }

    /// <summary>
    /// La causa concreta de cada avería: <c>FARTTYP</c> da, para cada bit de síntoma, un texto de
    /// <c>FARTTEXTEINDIVIDUELL</c>. El orden de las columnas cambia de una variante a otra: se buscan por nombre.
    /// </summary>
    private static void CopyFaultTypes(SqliteConnection target, string sgbd, Dictionary<string, Table> tables)
    {
        if (!tables.TryGetValue("FARTTYP", out var types) || !tables.TryGetValue("FARTTEXTEINDIVIDUELL", out var texts))
        {
            return;
        }

        var known = new HashSet<long>();
        foreach (var row in texts.Rows)
        {
            if (SourceValues.TryHex(texts.Cell(row, "ARTNR") ?? row.ElementAtOrDefault(0), out var type) && known.Add(type)
                && SourceValues.Text(texts.Cell(row, "ARTTEXT") ?? row.ElementAtOrDefault(1)) is { } text)
            {
                Insert(target, "text", sgbd, "type", type, text);
            }
        }

        var seen = new HashSet<long>();
        foreach (var row in types.Rows)
        {
            if (!SourceValues.TryHex(types.Cell(row, "ORT"), out var code) || !seen.Add(code))
            {
                continue;
            }

            foreach (var (column, bit) in SymptomColumns)
            {
                // El 0 es «sin texto».
                if (SourceValues.TryHex(types.Cell(row, column), out var type) && type != 0 && known.Contains(type))
                {
                    Insert(target, "fault_type", sgbd, code, (int)bit, type);
                }
            }
        }
    }

    private static void CopyExtendedTypes(SqliteConnection target, string sgbd, Dictionary<string, Table> tables)
    {
        if (!tables.TryGetValue("FARTTEXTEERWEITERT", out var table))
        {
            return;
        }

        var position = 0;
        foreach (var row in table.Rows)
        {
            if (table.Cell(row, "ARTMASKE")?.Trim() is { Length: 8 } mask && mask.All(c => c is '0' or '1' or 'x')
                && SourceValues.Text(table.Cell(row, "ARTTEXT")) is { } text)
            {
                Insert(target, "extended_type", sgbd, position++, mask, text);
            }
        }
    }

    /// <summary>El valor de <c>F_ART_ERW</c> cuando reparte los bits en grupos (<c>00021111</c>), o null.</summary>
    private static string? ExtendedGroups(Dictionary<string, Table> tables)
    {
        if (!tables.TryGetValue("FDETAILSTRUKTUR", out var table))
        {
            return null;
        }

        var value = table.Rows.FirstOrDefault(r => r.Length >= 2 && r[0]?.Trim() == "F_ART_ERW")?[1]?.Trim();
        return value is { Length: 8 } && value.All(char.IsAsciiDigit) ? value : null;
    }

    /// <summary>Qué servicios describen los trabajos de BMW de esta variante.</summary>
    private static DocumentedServices Documented(SqliteConnection source, string sgbd)
    {
        var services = DocumentedServices.None;
        using (var reader = Query(source,
            "SELECT name, raw_services, description FROM job WHERE sgbd = $p0 " +
            "AND name IN ('FS_LESEN_DETAIL', 'IS_LESEN', 'CBS_DATEN_LESEN', 'FS_LOESCHEN')", sgbd))
        {
            while (reader.Read())
            {
                services |= (reader.GetString(0), Text(reader, 1)) switch
                {
                    ("FS_LESEN_DETAIL", "KWP2000:$17") => DocumentedServices.FaultDetail,
                    ("IS_LESEN", "KWP2000:$22") when Text(reader, 2)?.Contains("$2000", StringComparison.Ordinal) == true
                        => DocumentedServices.InfoMemory,
                    ("FS_LESEN_DETAIL", "UDS:$19 UDS:$04 UDS:$06 UDS:$09") => DocumentedServices.FaultDetail,
                    ("IS_LESEN", "UDS:$22 UDS:$2000") => DocumentedServices.InfoMemory,
                    ("CBS_DATEN_LESEN", "KWP2000:$22") => DocumentedServices.ServiceIntervals,
                    ("FS_LOESCHEN", "KWP2000:$14") when ClearsEverything(source, sgbd) => DocumentedServices.ClearAllFaults,
                    _ => DocumentedServices.None,
                };
            }
        }

        return services;
    }

    /// <summary>Si BMW dice que el argumento <c>0xFFFF</c> de <c>FS_LOESCHEN</c> son todas las averías.</summary>
    private static bool ClearsEverything(SqliteConnection source, string sgbd)
    {
        using var reader = Query(source, "SELECT comment FROM job_arg WHERE sgbd = $p0 AND job = 'FS_LOESCHEN'", sgbd);
        while (reader.Read())
        {
            if (Text(reader, 0)?.Contains("0xFFFF: alle Fehler", StringComparison.Ordinal) == true)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Bytes que ocupa un dato ambiental de la serie F: dos cifras de la máscara por byte, o la longitud que dice la tabla cuando el
    /// dato va sin interpretar. Null en los tipos con nombre, que ya la dicen.
    /// </summary>
    private static int? UdsBytes(string type) =>
        type.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && type.Length is 4 or 6 or 8 or 10 ? (type.Length - 2) / 2
        : int.TryParse(type, NumberStyles.None, CultureInfo.InvariantCulture, out var length) && length is > 0 and <= 0xFF ? length
        : null;

    /// <param name="bytes">Cuántos bytes ocupa un tipo, si no lo dice su nombre.</param>
    private static void CopyEnvironment(
        SqliteConnection target, string sgbd, Dictionary<string, Table> tables, Func<string, int?> bytes)
    {
        if (!tables.TryGetValue("FUMWELTTEXTE", out var definitions))
        {
            return;
        }

        var lists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<long>();
        foreach (var row in definitions.Rows)
        {
            if (!SourceValues.TryHex(definitions.Cell(row, "UWNR"), out var uw) || !seen.Add(uw))
            {
                continue;
            }

            var list = SourceValues.Optional(definitions.Cell(row, "NAME"));
            if (list is not null)
            {
                lists.Add(list);
            }

            var endian = definitions.Cell(row, "L/H")?.Trim();
            var type = definitions.Cell(row, "UWTYP")?.Trim() ?? "";
            Insert(target, "env_def", sgbd, uw,
                SourceValues.Text(definitions.Cell(row, "UWTEXT")) ?? "",
                SourceValues.Optional(definitions.Cell(row, "UW_EINH")),
                type,
                string.Equals(endian, "low", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                list,
                SourceValues.Number(definitions.Cell(row, "MUL"), 1),
                SourceValues.Number(definitions.Cell(row, "DIV"), 1),
                SourceValues.Number(definitions.Cell(row, "ADD"), 0),
                bytes(type));
        }

        foreach (var list in lists)
        {
            var name = tables.Keys.FirstOrDefault(k => string.Equals(k, list, StringComparison.OrdinalIgnoreCase));
            if (name is null)
            {
                continue;
            }

            var table = tables[name];
            var values = new HashSet<long>();
            foreach (var row in table.Rows)
            {
                if (row.Length >= 2 && SourceValues.TryHex(row[0], out var value) && values.Add(value)
                    && SourceValues.Text(row[1]) is { } text)
                {
                    Insert(target, "list_entry", sgbd, name, value, text);
                }
            }
        }
    }

    /// <summary>
    /// Qué datos ambientales acompañan a cada avería. La DDE los lista en <c>FORTTEXTE</c>
    /// (columnas <c>UW_n</c>); el resto, en <c>FUMWELTMATRIX</c>.
    /// </summary>
    private static void CopyEnvironmentLists(SqliteConnection target, string sgbd, Dictionary<string, Table> tables)
    {
        if (tables.TryGetValue("FORTTEXTE", out var faults) && faults.Column("UW_1") >= 0)
        {
            var columns = faults.Columns
                .Select((name, index) => (name, index))
                .Where(c => c.name.StartsWith("UW_", StringComparison.OrdinalIgnoreCase))
                .Select(c => c.index)
                .ToList();
            foreach (var row in faults.Rows)
            {
                if (SourceValues.TryHex(faults.Cell(row, "ORT"), out var code))
                {
                    InsertList(target, sgbd, code, columns.Where(i => i < row.Length).Select(i => row[i]));
                }
            }

            return;
        }

        if (!tables.TryGetValue("FUMWELTMATRIX", out var matrix))
        {
            return;
        }

        var uwColumns = matrix.Columns
            .Select((name, index) => (name, index))
            .Where(c => c.name.StartsWith("UW", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.index)
            .ToList();
        foreach (var row in matrix.Rows)
        {
            var location = matrix.Cell(row, "ORT")?.Trim();
            var cells = uwColumns.Where(i => i < row.Length).Select(i => row[i]);
            if (string.Equals(location, "default", StringComparison.OrdinalIgnoreCase))
            {
                InsertList(target, sgbd, null, cells);
            }
            else if (SourceValues.TryHex(location, out var code))
            {
                InsertList(target, sgbd, code, cells);
            }
        }
    }

    private static void InsertList(SqliteConnection target, string sgbd, long? code, IEnumerable<string?> cells)
    {
        // Una referencia que no es un número (por ejemplo «ZEIT») no se puede decodificar:
        // se guarda como -1 para que el decodificador rechace la avería entera.
        var ids = cells
            .Select(SourceValues.Optional)
            .Where(text => text is not null)
            .Select(text => SourceValues.TryHex(text, out var value) ? value : -1);
        // Una fila con todo «-» significa que esa avería no lleva datos ambientales: se guarda vacía.
        Insert(target, "env_list", sgbd, code, string.Join(',', ids.Select(id => id.ToString(CultureInfo.InvariantCulture))));
    }

    private static void CopyDetailLayout(SqliteConnection target, string sgbd, Dictionary<string, Table> tables)
    {
        if (!tables.TryGetValue("FDETAILSTRUKTUR", out var table))
        {
            return;
        }

        foreach (var row in table.Rows)
        {
            if (row.Length >= 2 && row[0] is { } field)
            {
                var present = !string.Equals(row[1]?.Trim(), "nein", StringComparison.OrdinalIgnoreCase);
                Insert(target, "detail_layout", sgbd, field.Trim(), present ? 1 : 0);
            }
        }
    }

    /// <summary>
    /// Los valores que se pueden leer en vivo. En la serie F la tabla mezcla lecturas con órdenes y rutinas: solo entran los que se
    /// leen con el servicio 22, sin argumentos y con una sola cifra como respuesta.
    /// </summary>
    private static int CopyParameters(SqliteConnection target, string sgbd, Dictionary<string, Table> tables, string source)
    {
        if (!tables.TryGetValue(source, out var table))
        {
            return 0;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in table.Rows)
        {
            var name = SourceValues.Optional(table.Cell(row, "ARG"));
            if (name is null || !SourceValues.TryHex(table.Cell(row, "ID"), out var id)
                || id is < 0 or > 0xFFFF || !IsPlainReading(table, row) || !seen.Add(name))
            {
                continue;
            }

            Insert(target, "param", sgbd, name, id,
                table.Cell(row, "DATENTYP")?.Trim() ?? "",
                string.Equals(table.Cell(row, "L/H")?.Trim(), "low", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                SourceValues.Optional(table.Cell(row, "EINHEIT")),
                SourceValues.Number(table.Cell(row, "MUL"), 1),
                SourceValues.Number(table.Cell(row, "DIV"), 1),
                SourceValues.Number(table.Cell(row, "ADD"), 0),
                table.Cell(row, "INFO")?.Trim() ?? "");
        }

        return seen.Count;
    }

    private static bool IsPlainReading(Table table, string?[] row) => table.Column("SERVICE") < 0
        || ((table.Cell(row, "SERVICE") ?? "").Split(';').Any(s => s.Trim() == "22")
            && SourceValues.Optional(table.Cell(row, "ARG_TABELLE")) is null
            && SourceValues.Optional(table.Cell(row, "RES_TABELLE")) is null);

    private static void CopyCbsKinds(SqliteConnection target, string sgbd, Dictionary<string, Table> tables)
    {
        if (!tables.TryGetValue("CBSKENNUNG", out var table))
        {
            return;
        }

        var seen = new HashSet<long>();
        foreach (var row in table.Rows)
        {
            if (SourceValues.TryHex(table.Cell(row, "NR"), out var number) && number is > 0 and <= 0xFF
                && seen.Add(number))
            {
                Insert(target, "cbs_kind", sgbd, number,
                    table.Cell(row, "CBS_K")?.Trim() ?? "", table.Cell(row, "CBS_K_TEXT")?.Trim() ?? "");
            }
        }
    }

    /// <summary>Quién fabricó la centralita. Si la empresa cambió de nombre, la tabla trae los dos.</summary>
    private static void CopySuppliers(SqliteConnection target, string sgbd, Dictionary<string, Table> tables)
    {
        if (!tables.TryGetValue("LIEFERANTEN", out var table))
        {
            return;
        }

        var seen = new HashSet<long>();
        foreach (var row in table.Rows)
        {
            // El último valor de la tabla es «fabricante desconocido».
            if (SourceValues.TryHex(table.Cell(row, "LIEF_NR"), out var code) && code is > 0 and < 0xFF
                && SourceValues.Text(table.Cell(row, "LIEF_TEXT")) is { } name && seen.Add(code))
            {
                Insert(target, "supplier", sgbd, code, name.Replace("=>", "→", StringComparison.Ordinal));
            }
        }
    }

    private static void CopyPcodes(SqliteConnection source, SqliteConnection target)
    {
        var tables = ReadTables(source, PcodeSgbd);
        if (!tables.TryGetValue("PCODETEXTE", out var table))
        {
            throw new InvalidDataException("La base de datos no contiene la tabla PCODETEXTE.");
        }

        var seen = new HashSet<long>();
        foreach (var row in table.Rows)
        {
            if (SourceValues.TryHex(table.Cell(row, "PCODE"), out var code) && code != 0 && seen.Add(code))
            {
                Insert(target, "pcode", code,
                    table.Cell(row, "STRING")?.Trim() ?? "", table.Cell(row, "TEXT")?.Trim() ?? "");
            }
        }
    }

    /// <summary>Huella de las tablas de las que sale la interpretación de una variante y de sus servicios.</summary>
    private static string Fingerprint(Dictionary<string, Table> tables, DocumentedServices services)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{(int)services}\n"));
        foreach (var name in FingerprintTables)
        {
            var key = tables.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
            if (key is null)
            {
                continue;
            }

            var table = tables[key];
            hash.AppendData(Encoding.UTF8.GetBytes($"{name}\n{JsonSerializer.Serialize(table.Columns)}\n"));
            foreach (var row in table.Rows)
            {
                hash.AppendData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(row) + "\n"));
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static SqliteDataReader Query(SqliteConnection connection, string sql, params object?[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < parameters.Length; i++)
        {
            command.Parameters.AddWithValue($"$p{i}", parameters[i] ?? DBNull.Value);
        }

        return command.ExecuteReader();
    }

    private static string? Text(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Insert(SqliteConnection connection, string table, params object?[] values)
    {
        using var command = connection.CreateCommand();
        var names = string.Join(",", Enumerable.Range(0, values.Length).Select(i => $"$p{i}"));
        command.CommandText = $"INSERT INTO {table} VALUES ({names})";
        for (var i = 0; i < values.Length; i++)
        {
            command.Parameters.AddWithValue($"$p{i}", values[i] ?? DBNull.Value);
        }

        command.ExecuteNonQuery();
    }
}
