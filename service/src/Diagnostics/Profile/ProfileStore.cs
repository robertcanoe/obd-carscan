using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Profile;

public sealed record RoutingEntry(byte Address, int VariantIndex, string? Family, string Sgbd, string Chassis);

public sealed record PcodeText(string Code, string Text);

/// <summary>De dónde salen las tablas con las que se interpreta lo que dicen las centralitas de un coche.</summary>
public interface IVariantTables
{
    /// <summary>Qué variante es una centralita, o null si no se reconoce.</summary>
    string? Recognize(byte address, Identification identification);

    /// <param name="identification">
    /// Lo que ha dicho de sí misma la centralita, si se sabe: en OBD-II, el motor solo tiene los valores que dice tener.
    /// </param>
    VariantData? Variant(string sgbd, Identification? identification = null);

    PcodeText? Pcode(ushort code);
}

/// <summary>Las de los BMW: el perfil local generado por <see cref="ProfileBuilder"/>.</summary>
public sealed class ProfileStore : IVariantTables
{
    private readonly string _connectionString;
    private readonly ConcurrentDictionary<string, VariantData?> _variants = new(StringComparer.Ordinal);
    private readonly Lazy<IReadOnlyList<RoutingEntry>> _routing;

    private ProfileStore(string path)
    {
        Path = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
        _routing = new Lazy<IReadOnlyList<RoutingEntry>>(ReadRouting);
    }

    public string Path { get; }

    public string SourceSha256 { get; private set; } = "";

    public string GeneratedAt { get; private set; } = "";

    /// <summary>Abre el perfil si existe y tiene el formato actual; si no, explica por qué.</summary>
    public static ProfileStore? TryOpen(string path, out string? problem)
    {
        if (!File.Exists(path))
        {
            problem = "Todavía no se ha generado el perfil de datos.";
            return null;
        }

        try
        {
            var store = new ProfileStore(path);
            using var connection = store.Open();
            var meta = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var reader = Query(connection, "SELECT key, value FROM meta"))
            {
                while (reader.Read())
                {
                    meta[reader.GetString(0)] = reader.GetString(1);
                }
            }

            if (meta.GetValueOrDefault("schema_version") != ProfileSchema.Version.ToString(CultureInfo.InvariantCulture))
            {
                problem = "El perfil es de un formato anterior: vuelve a generarlo.";
                return null;
            }

            store.SourceSha256 = meta.GetValueOrDefault("source_sha256", "");
            store.GeneratedAt = meta.GetValueOrDefault("generated_at", "");
            problem = null;
            return store;
        }
        catch (SqliteException e)
        {
            problem = $"El perfil no se puede leer ({e.Message}). Vuelve a generarlo.";
            return null;
        }
    }

    public IReadOnlyList<RoutingEntry> Routing => _routing.Value;

    public string? Recognize(byte address, Identification identification) =>
        VariantResolver.Resolve(Routing, address, identification.VariantIndex, identification.Family).Sgbd;

    public VariantData? Variant(string sgbd, Identification? identification = null) => _variants.GetOrAdd(sgbd, ReadVariant);

    public PcodeText? Pcode(ushort code)
    {
        using var connection = Open();
        using var reader = Query(connection, "SELECT string, text FROM pcode WHERE code = $p0", (int)code);
        return reader.Read() ? new PcodeText(reader.GetString(0), reader.GetString(1)) : null;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private IReadOnlyList<RoutingEntry> ReadRouting()
    {
        using var connection = Open();
        using var reader = Query(connection, "SELECT address, variant_index, family, sgbd, chassis FROM routing");
        var entries = new List<RoutingEntry>();
        while (reader.Read())
        {
            entries.Add(new RoutingEntry((byte)reader.GetInt64(0), reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3), reader.GetString(4)));
        }

        return entries;
    }

    private VariantData? ReadVariant(string sgbd)
    {
        using var connection = Open();
        string ecuName;
        string? revision;
        string? comment;
        bool immature;
        string fingerprint;
        DocumentedServices services;
        string? extendedGroups;
        DiagnosticProtocol protocol;
        using (var reader = Query(connection,
            "SELECT ecu_name, revision, comment, immature, fingerprint, services, extended_groups, protocol FROM variant " +
            "WHERE sgbd = $p0", sgbd))
        {
            if (!reader.Read())
            {
                return null;
            }

            ecuName = reader.GetString(0);
            revision = reader.IsDBNull(1) ? null : reader.GetString(1);
            comment = reader.IsDBNull(2) ? null : reader.GetString(2);
            immature = reader.GetInt64(3) != 0;
            fingerprint = reader.GetString(4);
            services = (DocumentedServices)reader.GetInt32(5);
            extendedGroups = reader.IsDBNull(6) ? null : reader.GetString(6);
            protocol = reader.GetString(7) == "uds" ? DiagnosticProtocol.Uds : DiagnosticProtocol.Kwp;
        }

        var faultTexts = new Dictionary<int, string>();
        var infoTexts = new Dictionary<int, string>();
        var symptomTexts = new Dictionary<ushort, string>();
        var typeTexts = new Dictionary<ushort, string>();
        using (var reader = Query(connection, "SELECT kind, code, text FROM text WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                var code = reader.GetInt32(1);
                var text = reader.GetString(2);
                _ = reader.GetString(0) switch
                {
                    "fault" => faultTexts.TryAdd(code, text),
                    "info" => infoTexts.TryAdd(code, text),
                    "symptom" => symptomTexts.TryAdd((ushort)code, text),
                    "type" => typeTexts.TryAdd((ushort)code, text),
                    _ => false,
                };
            }
        }

        var faultTypes = new Dictionary<(int Code, byte Bit), ushort>();
        using (var reader = Query(connection, "SELECT code, bit, type FROM fault_type WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                faultTypes.TryAdd((reader.GetInt32(0), (byte)reader.GetInt64(1)), (ushort)reader.GetInt64(2));
            }
        }

        var extended = new List<ExtendedType>();
        using (var reader = Query(connection,
            "SELECT mask, text FROM extended_type WHERE sgbd = $p0 ORDER BY position", sgbd))
        {
            while (reader.Read())
            {
                extended.Add(new ExtendedType(reader.GetString(0), reader.GetString(1)));
            }
        }

        var lists = new Dictionary<int, IReadOnlyList<ushort>>();
        IReadOnlyList<ushort>? defaultList = null;
        using (var reader = Query(connection, "SELECT code, uws FROM env_list WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                var ids = ParseIds(reader.GetString(1));
                if (reader.IsDBNull(0))
                {
                    defaultList ??= ids;
                }
                else
                {
                    lists.TryAdd(reader.GetInt32(0), ids);
                }
            }
        }

        var environment = new Dictionary<ushort, EnvironmentDefinition>();
        using (var reader = Query(connection,
            "SELECT uw, name, unit, type, little_endian, list_table, mul, div, off, bytes FROM env_def WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                var id = (ushort)reader.GetInt64(0);
                environment[id] = new EnvironmentDefinition(id, reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3), reader.GetInt64(4) != 0,
                    reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetDouble(6), reader.GetDouble(7),
                    reader.GetDouble(8))
                {
                    Bytes = reader.IsDBNull(9) ? null : reader.GetInt32(9),
                };
            }
        }

        var layout = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        using (var reader = Query(connection, "SELECT field, present FROM detail_layout WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                layout[reader.GetString(0)] = reader.GetInt64(1) != 0;
            }
        }

        var parameters = new List<ParameterDefinition>();
        using (var reader = Query(connection,
            "SELECT name, id, type, little_endian, unit, mul, div, off, description FROM param WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                parameters.Add(new ParameterDefinition(reader.GetString(0), (ushort)reader.GetInt64(1),
                    reader.GetString(2), reader.GetInt64(3) != 0, reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.GetDouble(5), reader.GetDouble(6), reader.GetDouble(7), reader.GetString(8)));
            }
        }

        var listTables = new Dictionary<string, Dictionary<long, string>>(StringComparer.OrdinalIgnoreCase);
        using (var reader = Query(connection, "SELECT list, value, text FROM list_entry WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                if (!listTables.TryGetValue(reader.GetString(0), out var entries))
                {
                    listTables[reader.GetString(0)] = entries = [];
                }

                entries.TryAdd(reader.GetInt64(1), reader.GetString(2));
            }
        }

        var cbs = new Dictionary<byte, CbsKind>();
        using (var reader = Query(connection, "SELECT number, short, name FROM cbs_kind WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                var number = (byte)reader.GetInt64(0);
                cbs.TryAdd(number, new CbsKind(number, reader.GetString(1), reader.GetString(2)));
            }
        }

        var suppliers = new Dictionary<byte, string>();
        using (var reader = Query(connection, "SELECT code, name FROM supplier WHERE sgbd = $p0", sgbd))
        {
            while (reader.Read())
            {
                suppliers.TryAdd((byte)reader.GetInt64(0), reader.GetString(1));
            }
        }

        return new VariantData
        {
            Sgbd = sgbd,
            EcuName = ecuName,
            Revision = revision,
            Comment = comment,
            IsImmature = immature,
            Protocol = protocol,
            Fingerprint = fingerprint,
            FaultTexts = faultTexts,
            InfoTexts = infoTexts,
            SymptomTexts = symptomTexts,
            TypeTexts = typeTexts,
            FaultTypes = faultTypes,
            ExtendedGroups = extendedGroups,
            ExtendedTypes = extended,
            Services = services,
            Layout = layout.Count == 0 ? null : new DetailLayout(
                Extended: layout.GetValueOrDefault("F_ART_ERW"),
                PCode: layout.GetValueOrDefault("F_PCODE"),
                PCode7: layout.GetValueOrDefault("F_PCODE7"),
                Frequency: layout.GetValueOrDefault("F_HFK"),
                Counter: layout.GetValueOrDefault("F_LZ"),
                ExtendedEnvironment: layout.GetValueOrDefault("F_UWB_ERW")),
            EnvironmentByCode = lists,
            DefaultEnvironment = defaultList,
            Environment = environment,
            Lists = listTables.ToDictionary(p => p.Key,
                p => (IReadOnlyDictionary<long, string>)p.Value, StringComparer.OrdinalIgnoreCase),
            Parameters = parameters,
            CbsKinds = cbs,
            Suppliers = suppliers,
        };
    }

    /// <summary>Una referencia desconocida (-1) queda como 0xFFFF, que ninguna tabla define.</summary>
    private static IReadOnlyList<ushort> ParseIds(string list) =>
        [.. list.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(text =>
            long.TryParse(text, CultureInfo.InvariantCulture, out var id) && id is >= 0 and <= 0xFFFF
                ? (ushort)id
                : (ushort)0xFFFF)];

    private static SqliteDataReader Query(SqliteConnection connection, string sql, params object[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < parameters.Length; i++)
        {
            command.Parameters.AddWithValue($"$p{i}", parameters[i]);
        }

        return command.ExecuteReader();
    }
}
