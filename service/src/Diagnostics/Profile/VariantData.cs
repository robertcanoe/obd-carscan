using System.Numerics;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Profile;

/// <summary>Un dato ambiental de una avería (tabla <c>FUMWELTTEXTE</c>).</summary>
public sealed record EnvironmentDefinition(
    ushort Id,
    string Name,
    string? Unit,
    string Type,
    bool LittleEndian,
    string? ListTable,
    double Multiplier,
    double Divisor,
    double Offset)
{
    /// <summary>Máscara de bits cuando el tipo es, por ejemplo, <c>0x80</c>.</summary>
    public uint? Mask =>
        Type.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        && uint.TryParse(Type.AsSpan(2), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out var mask)
        && mask != 0
            ? mask
            : null;

    public bool Signed => Type is "signed char" or "signed int" or "signed long" or "s int" or "s l";

    /// <summary>
    /// Bytes que ocupa según el perfil, si los dice. En la serie F una máscara tiene tantos bytes como cifras (<c>0x0001</c> son dos)
    /// y hay datos sin interpretar de una longitud dada.
    /// </summary>
    public int? Bytes { get; init; }

    /// <summary>Un número, y no un bloque de datos internos sin escala.</summary>
    public bool IsNumeric => Mask is not null || Type.Contains("char", StringComparison.Ordinal)
        || Type.Contains("int", StringComparison.Ordinal) || Type.Contains("long", StringComparison.Ordinal);

    /// <summary>Bytes que ocupa; 0 si el tipo no se conoce (entonces no se decodifica nada).</summary>
    public int Size => Bytes ?? Type switch
    {
        "unsigned char" or "signed char" or "u c" => 1,
        "unsigned int" or "signed int" or "u int" or "s int" => 2,
        "unsigned long" or "signed long" or "s l" => 4,
        _ when Mask is uint mask => mask <= 0xFF ? 1 : mask <= 0xFFFF ? 2 : 4,
        _ => 0,
    };

    public double Scale(long raw)
    {
        if (Mask is uint mask)
        {
            raw = (raw & mask) >> BitOperations.TrailingZeroCount(mask);
        }

        return (raw * Multiplier / Divisor) + Offset;
    }
}

/// <summary>
/// Un parámetro en vivo: de las tablas de BMW (<c>MESSWERTETAB</c> en la serie E y <c>SG_FUNKTIONEN</c> en la F) o de la norma OBD-II.
/// </summary>
public sealed record ParameterDefinition(
    string Name,
    ushort Id,
    string DataType,
    bool LittleEndian,
    string? Unit,
    double Multiplier,
    double Divisor,
    double Offset,
    string Description)
{
    /// <summary>OBD-II: byte en el que empieza dentro de los de su identificador, que puede traer varias medidas.</summary>
    public int Position { get; init; }

    /// <summary>OBD-II: bit del primer byte que dice si el coche da esta medida; null si no lo dice.</summary>
    public int? SupportBit { get; init; }

    public bool Signed => DataType.StartsWith("signed", StringComparison.Ordinal);

    public int Size => DataType switch
    {
        "unsigned char" or "signed char" => 1,
        "unsigned int" or "signed int" => 2,
        "unsigned long" or "signed long" => 4,
        _ => 0,
    };

    public double Scale(long raw) => (raw * Multiplier / Divisor) + Offset;
}

/// <summary>Campos que envía una variante en el detalle de una avería (<c>FDETAILSTRUKTUR</c>).</summary>
/// <param name="Extended">
/// Byte de tipo ampliado (<c>F_ART_ERW</c>). No es el síntoma: el síntoma son los cuatro bits bajos del estado.
/// </param>
public sealed record DetailLayout(
    bool Extended,
    bool PCode,
    bool PCode7,
    bool Frequency,
    bool Counter,
    bool ExtendedEnvironment);

public sealed record CbsKind(byte Number, string ShortName, string Name);

/// <summary>
/// Lo que las tablas de BMW documentan para una variante. A una centralita no se le pide lo que no documenta.
/// </summary>
[Flags]
public enum DocumentedServices
{
    None = 0,
    /// <summary>Detalle de una avería (<c>FS_LESEN_DETAIL</c>, servicio 17).</summary>
    FaultDetail = 1,
    /// <summary>Memoria de información (<c>IS_LESEN</c>, servicio 22, identificador 2000).</summary>
    InfoMemory = 2,
    /// <summary>Intervalos de servicio (<c>CBS_DATEN_LESEN</c>, servicio 22).</summary>
    ServiceIntervals = 4,
    /// <summary>Borrar toda la memoria de averías (<c>FS_LOESCHEN</c>, servicio 14 con <c>0xFFFF</c>).</summary>
    ClearAllFaults = 8,
}

/// <summary>Un significado del byte de tipo ampliado.</summary>
/// <param name="Mask">Ocho posiciones, del bit 7 al 0: <c>0</c>, <c>1</c> o <c>x</c> (da igual).</param>
public sealed record ExtendedType(string Mask, string Text);

/// <summary>Todo lo que el perfil sabe de una variante de centralita.</summary>
public sealed class VariantData
{
    public required string Sgbd { get; init; }

    public required string EcuName { get; init; }

    public string? Revision { get; init; }

    /// <summary>Revisiones 0.x: sus tablas no sirven para interpretar (se muestra en bruto).</summary>
    public required bool IsImmature { get; init; }

    public string? Comment { get; init; }

    /// <summary>Cómo se le pregunta.</summary>
    public DiagnosticProtocol Protocol { get; init; }

    /// <summary>Sus textos son propios y ya están en español: no hay un original que traducir ni que enseñar.</summary>
    public bool OwnTexts { get; init; }

    /// <summary>Huella SHA-256 de las tablas usadas, para detectar cambios no revisados.</summary>
    public required string Fingerprint { get; init; }

    public required IReadOnlyDictionary<int, string> FaultTexts { get; init; }

    public required IReadOnlyDictionary<int, string> InfoTexts { get; init; }

    /// <summary>Textos de síntoma genéricos, por el valor de los cuatro bits bajos del estado.</summary>
    public IReadOnlyDictionary<ushort, string> SymptomTexts { get; init; } = new Dictionary<ushort, string>();

    /// <summary>
    /// Causa concreta que BMW da a cada avería según el bit de síntoma (tabla <c>FARTTYP</c>), como número de
    /// <see cref="TypeTexts"/>. Vacío en las variantes que solo usan los síntomas genéricos.
    /// </summary>
    public IReadOnlyDictionary<(int Code, byte Bit), ushort> FaultTypes { get; init; } =
        new Dictionary<(int, byte), ushort>();

    /// <summary>Textos de las causas concretas (tabla <c>FARTTEXTEINDIVIDUELL</c>).</summary>
    public IReadOnlyDictionary<ushort, string> TypeTexts { get; init; } = new Dictionary<ushort, string>();

    /// <summary>Grupos de bits del tipo ampliado (<c>F_ART_ERW</c>): un dígito por bit; 0 es un bit sin uso.</summary>
    public string? ExtendedGroups { get; init; }

    public IReadOnlyList<ExtendedType> ExtendedTypes { get; init; } = [];

    /// <summary>Servicios documentados por BMW para esta variante.</summary>
    public required DocumentedServices Services { get; init; }

    public bool Documents(DocumentedServices service) => (Services & service) == service;

    public DetailLayout? Layout { get; init; }

    public required IReadOnlyDictionary<int, IReadOnlyList<ushort>> EnvironmentByCode { get; init; }

    public IReadOnlyList<ushort>? DefaultEnvironment { get; init; }

    public required IReadOnlyDictionary<ushort, EnvironmentDefinition> Environment { get; init; }

    /// <summary>Tablas de texto para valores enumerados, por nombre (sin distinguir mayúsculas).</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<long, string>> Lists { get; init; }

    public required IReadOnlyList<ParameterDefinition> Parameters { get; init; }

    public required IReadOnlyDictionary<byte, CbsKind> CbsKinds { get; init; }

    /// <summary>Fabricantes de la centralita, por el número con el que se identifica.</summary>
    public IReadOnlyDictionary<byte, string> Suppliers { get; init; } = new Dictionary<byte, string>();

    public ParameterDefinition? Parameter(string name) =>
        Parameters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));
}
