using System.Numerics;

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

    /// <summary>Bytes que ocupa; 0 si el tipo no se conoce (entonces no se decodifica nada).</summary>
    public int Size => Type switch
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

/// <summary>Un parámetro en vivo (tabla <c>MESSWERTETAB</c>).</summary>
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
public sealed record DetailLayout(
    bool Symptom,
    bool PCode,
    bool PCode7,
    bool Frequency,
    bool Counter,
    bool ExtendedEnvironment);

public sealed record CbsKind(byte Number, string ShortName, string Name);

/// <summary>Todo lo que el perfil sabe de una variante de centralita.</summary>
public sealed class VariantData
{
    public required string Sgbd { get; init; }

    public required string EcuName { get; init; }

    public string? Revision { get; init; }

    /// <summary>Revisiones 0.x: sus tablas no sirven para interpretar (se muestra en bruto).</summary>
    public required bool IsImmature { get; init; }

    public string? Comment { get; init; }

    /// <summary>Huella SHA-256 de las tablas usadas, para detectar cambios no revisados.</summary>
    public required string Fingerprint { get; init; }

    public required IReadOnlyDictionary<ushort, string> FaultTexts { get; init; }

    public required IReadOnlyDictionary<ushort, string> InfoTexts { get; init; }

    /// <summary>Textos de síntoma, por código.</summary>
    public IReadOnlyDictionary<ushort, string> SymptomTexts { get; init; } = new Dictionary<ushort, string>();

    public DetailLayout? Layout { get; init; }

    public required IReadOnlyDictionary<ushort, IReadOnlyList<ushort>> EnvironmentByCode { get; init; }

    public IReadOnlyList<ushort>? DefaultEnvironment { get; init; }

    public required IReadOnlyDictionary<ushort, EnvironmentDefinition> Environment { get; init; }

    /// <summary>Tablas de texto para valores enumerados, por nombre (sin distinguir mayúsculas).</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<long, string>> Lists { get; init; }

    public required IReadOnlyList<ParameterDefinition> Parameters { get; init; }

    public required IReadOnlyDictionary<byte, CbsKind> CbsKinds { get; init; }

    public ParameterDefinition? Parameter(string name) =>
        Parameters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));
}
