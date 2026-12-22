using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ObdCarScan.Tests.Support;

/// <summary>Escribe una base de datos diminuta con el formato de bmw-unified-db.</summary>
internal sealed class MiniSource
{
    private readonly List<(string Sgbd, string Name, string Revision)> _variants = [];
    private readonly List<object?[]> _routing = [];
    private readonly List<(string Sgbd, string Name, string[] Columns, List<string?[]> Rows)> _tables = [];
    private readonly List<(string Sgbd, string Code, string Text, string Table)> _dtc = [];
    private readonly List<(string Chassis, string Sgbd)> _vehicle = [];

    public MiniSource Variant(string sgbd, string revision = "1.000", string? name = null)
    {
        _variants.Add((sgbd, name ?? $"Prueba {sgbd}", revision));
        return this;
    }

    public MiniSource Route(string sgbd, byte address, ushort index, string family, string chassis = "[\"E90\"]")
    {
        _routing.Add([sgbd, $"0x{address:X2}", $"0x{index:X2}", chassis, $"{address:X2} .{family}. {index:X4}", "D_PRUEBA"]);
        return this;
    }

    public MiniSource RouteWithoutAddress(string sgbd)
    {
        _routing.Add([sgbd, null, null, "[\"E90\"]", null, null]);
        return this;
    }

    public MiniSource Table(string sgbd, string name, string[] columns, params string?[][] rows)
    {
        _tables.Add((sgbd, name, columns, [.. rows]));
        return this;
    }

    public MiniSource Fault(string sgbd, ushort code, string text) => Dtc(sgbd, code, text, "FORTTEXTE");

    public MiniSource Info(string sgbd, ushort code, string text) => Dtc(sgbd, code, text, "IORTTEXTE");

    public MiniSource InFamily(string sgbd, string chassis = "E89")
    {
        _vehicle.Add((chassis, sgbd));
        return this;
    }

    private MiniSource Dtc(string sgbd, ushort code, string text, string table)
    {
        _dtc.Add((sgbd, string.Create(CultureInfo.InvariantCulture, $"0x{code:X4}"), text, table));
        return this;
    }

    public void Write(string path)
    {
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        Execute(connection, """
            CREATE TABLE dtc(sgbd TEXT, code TEXT, location_text TEXT, source_table TEXT);
            CREATE TABLE table_row(sgbd TEXT, "table" TEXT, idx INTEGER, cells TEXT);
            CREATE TABLE ecu_table(sgbd TEXT, name TEXT, columns TEXT);
            CREATE TABLE ecu_variant(sgbd TEXT, ecu_name TEXT, revision TEXT, comment TEXT);
            CREATE TABLE routing(sgbd TEXT, diag_address TEXT, sgbd_index TEXT, chassis TEXT, addr_raw TEXT, ecu_group TEXT);
            CREATE TABLE vehicle_ecu(chassis TEXT, sgbd TEXT);
            """);
        using var transaction = connection.BeginTransaction();
        foreach (var (sgbd, name, revision) in _variants)
        {
            Insert(connection, "ecu_variant", sgbd, name, revision, "datos de prueba");
        }

        foreach (var row in _routing)
        {
            Insert(connection, "routing", row);
        }

        foreach (var (sgbd, name, columns, rows) in _tables)
        {
            Insert(connection, "ecu_table", sgbd, name, JsonSerializer.Serialize(columns));
            for (var i = 0; i < rows.Count; i++)
            {
                Insert(connection, "table_row", sgbd, name, i, JsonSerializer.Serialize(rows[i]));
            }
        }

        foreach (var (sgbd, code, text, table) in _dtc)
        {
            Insert(connection, "dtc", sgbd, code, text, table);
        }

        foreach (var (chassis, sgbd) in _vehicle)
        {
            Insert(connection, "vehicle_ecu", chassis, sgbd);
        }

        transaction.Commit();
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Insert(SqliteConnection connection, string table, params object?[] values)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"INSERT INTO {table} VALUES ({string.Join(",", Enumerable.Range(0, values.Length).Select(i => $"$p{i}"))})";
        for (var i = 0; i < values.Length; i++)
        {
            command.Parameters.AddWithValue($"$p{i}", values[i] ?? DBNull.Value);
        }

        command.ExecuteNonQuery();
    }
}
