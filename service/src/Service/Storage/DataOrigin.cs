using Microsoft.Data.Sqlite;

namespace ObdCarScan.Service.Storage;

/// <summary>De dónde salen los datos. Los de un coche y los inventados por el simulador no se mezclan nunca.</summary>
public enum DataOrigin
{
    Real,
    Simulated,
}

public static class DataOrigins
{
    /// <summary>Lo que se antepone al nombre de todo fichero con datos inventados.</summary>
    public const string FilePrefix = "SIMULADO-";

    public const string Notice = "DATOS SIMULADOS: son inventados, no describen ningún coche.";

    /// <summary>El nombre de un fichero que se exporta: si los datos son inventados, se ve sin abrirlo.</summary>
    public static string FileName(this DataOrigin origin, string name) =>
        origin == DataOrigin.Simulated ? FilePrefix + name : name;

    /// <summary>De dónde son los datos de una base ya creada; null si no consta o si están mezclados.</summary>
    internal static DataOrigin? Of(SqliteConnection connection)
    {
        // Desde el esquema 4 lo dice la propia base.
        if (Has(connection, "origin"))
        {
            return connection.Query("SELECT kind FROM origin", r => r.GetString(0)) switch
            {
                ["real"] => DataOrigin.Real,
                ["simulated"] => DataOrigin.Simulated,
                _ => null,
            };
        }

        // Antes solo quedaba en el registro: cada arranque anotaba si era el simulador.
        if (!Has(connection, "audit"))
        {
            return null;
        }

        return connection.Query(
            "SELECT DISTINCT json_extract(detail, '$.simulador') FROM audit WHERE kind = 'servicio iniciado'",
            r => r.LongOrNull(0)) switch
        {
            [0] => DataOrigin.Real,
            [1] => DataOrigin.Simulated,
            _ => null,
        };
    }

    internal static string Name(DataOrigin origin) => origin == DataOrigin.Simulated ? "simulated" : "real";

    private static bool Has(SqliteConnection connection, string table) => connection.Query(
        "SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = $name", _ => 1, ("$name", table)).Count > 0;
}
