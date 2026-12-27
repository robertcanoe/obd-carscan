using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.CableSimulator;

/// <summary>Valores inventados pero verosímiles, codificados con las escalas de la variante.</summary>
internal static class DemoValues
{
    /// <param name="own">Lo que vale en este coche lo que cambia de uno a otro, como el kilometraje.</param>
    public static byte[]? Live(
        VariantData? variant, ushort id, double seconds, bool engineRunning, bool chargerConnected,
        IReadOnlyDictionary<string, double> own)
    {
        var parameter = variant?.Parameters.FirstOrDefault(p => p.Id == id && p.Size > 0);
        if (parameter is null)
        {
            return null;
        }

        var wave = Math.Sin(seconds * 1.7);
        double? stopped = engineRunning
            ? null
            : parameter.Name switch
            {
                "INMOT" or "OBD_PID0C_Epm_nEngRaw" or "IPRDR" or "SPRDR" or "ILMMG" or "SLMMG" or "IMEIA" or "IMOAK"
                    or "OBD_PID04_CoETS_rTrq" => 0,
                // Con el motor parado, los 13 V o más solo salen de un cargador.
                "IUBAT2" => (chargerConnected ? 13_600 : 12_520) + (10 * wave),
                "IUBAT" => (chargerConnected ? 13.6 : 12.52) + (0.01 * wave),
                "IPLAD" or "SPLAD" or "IPUMG" => 1008,
                _ => null,
            };
        double physical = stopped ?? (own.TryGetValue(parameter.Name, out var here) ? here : null as double?) ?? parameter.Name switch
        {
            "INMOT" or "OBD_PID0C_Epm_nEngRaw" => 830 + (25 * wave),
            "OBD_PID0D_VehV_vSens" or "IVKMH" => 0,
            "T15_stRaw" => 1,
            "OBD_PID04_CoETS_rTrq" => 18,
            "OBD_PID05_CEngDsT_tSens" => 84,
            "OBD_PID0F_Air_tSensTAFS" => 21,
            "Dspl_volFlTnkQnt" => 34,
            "ITMOT" => 86,
            "ITOEL" => 91,
            "ITKRS" => 34,
            "ITLAL" => 39,
            "ITUMG" => 14,
            "IUBAT2" => 13_900 + (40 * wave),
            "IUBAT" => 13.9 + (0.04 * wave),
            "IIBAT" => 8,
            "IPLAD" => 1045 + (6 * wave),
            "SPLAD" => 1024,
            "IPUMG" => 1008,
            "IPRDR" => 305 + (8 * wave),
            "SPRDR" => 307,
            "OBD_PID10_AFS_dmSens" => 12,
            "ILMMG" => 508 + (6 * wave),
            "SLMMG" => 505,
            "IMEIA" => 9,
            "IMOAK" => 22,
            "IAAGR" => 5,
            "ITAVO" => 112,
            "ITAVP1" => 104,
            "IPDIP" => 13 + (2 * wave),
            "IMRUP" => 12.5,
            "IMPAS" => 11.9,
            "IDSLRE" => 170_747,
            "IKMZWREG" => 371,
            "PFltRgn_numRgn" => 0,
            "CoEOM_stOpModeAct" => 0,
            "ISRBF" => 0,
            "PCBS_lDistanceOut" => 89_760,
            "ISOED" => 1,
            "ISKME" => 187_654,
            "PFltRgn_tiSnceRgn" => 15_300,
            "PFltRgn_ctRgnSucEEP_mp" => 214,
            "PCBS_lSumDPFChng" => 187_650,
            "IKMRE0" => 187_483_000,
            "IKMRE1" => 187_110_000,
            "IKMRE2" => 186_740_000,
            "IKMRE3" => 186_370_000,
            "IKMRE4" => 185_990_000,
            _ => 0,
        };

        return Encode(physical, parameter.Size, parameter.Signed, parameter.LittleEndian,
            parameter.Multiplier, parameter.Divisor, parameter.Offset);
    }

    public static byte[]? Detail(VariantData? variant, SimulatedFault fault)
    {
        var layout = variant?.Layout;
        if (variant is null || layout is null || layout.PCode7)
        {
            return null;
        }

        var answer = new List<byte> { 0x57, 0x01, (byte)(fault.Code >> 8), (byte)fault.Code, fault.Status };
        if (layout.Extended)
        {
            answer.Add(0x00);
        }

        if (layout.PCode)
        {
            answer.Add(0x00);
            answer.Add(0x00);
        }

        if (layout.Frequency)
        {
            answer.Add(fault.Frequency);
        }

        if (layout.Counter)
        {
            answer.Add(fault.Counter);
        }

        var km = fault.MileageKm / 8;
        answer.Add((byte)(km >> 8));
        answer.Add((byte)km);
        if (!layout.ExtendedEnvironment)
        {
            return [.. answer];
        }

        if (!variant.EnvironmentByCode.TryGetValue(fault.Code, out var list))
        {
            list = variant.DefaultEnvironment ?? [];
        }

        foreach (var id in list)
        {
            if (!variant.Environment.TryGetValue(id, out var definition) || definition.Size == 0)
            {
                return null;
            }

            answer.AddRange(Saved(definition));
        }

        return [.. answer];
    }

    /// <summary>
    /// Serie F: lo que se guardó la primera vez y, si se ha repetido, la última. Cada registro lleva el kilometraje, la hora del
    /// coche, lo que pide BMW y los datos propios de la avería.
    /// </summary>
    public static byte[] Snapshot(VariantData? variant, SimulatedFault fault)
    {
        var own = fault.Saved.Select(id => variant?.Environment.GetValueOrDefault(id))
            .OfType<EnvironmentDefinition>().Where(d => d.Size > 0).ToList();
        var answer = new List<byte>();
        byte number = 1;
        foreach (var km in fault.Frequency > 1 ? [fault.MileageKm - 1_250, fault.MileageKm] : new[] { fault.MileageKm })
        {
            answer.AddRange([number++, (byte)(3 + own.Count)]);
            answer.AddRange([0x17, 0x00, (byte)(km >> 16), (byte)(km >> 8), (byte)km]);
            answer.AddRange([0x17, 0x01, 0x05, (byte)(km >> 12), (byte)(km >> 4), 0x00]);
            answer.AddRange([0x17, 0x31, fault.Urgency]);
            foreach (var definition in own)
            {
                answer.AddRange([(byte)(definition.Id >> 8), (byte)definition.Id, .. Saved(definition)]);
            }
        }

        return [.. answer];
    }

    /// <summary>Un dato guardado con una avería, inventado según su unidad.</summary>
    private static byte[] Saved(EnvironmentDefinition definition)
    {
        if (definition.Mask is not null || definition.ListTable is not null)
        {
            return new byte[definition.Size];
        }

        var physical = definition.Unit?.ToUpperInvariant() switch
        {
            "RPM" => 1850,
            "DEGC" => 78,
            // Así escribe la unidad quien solo mide la temperatura de la calle.
            "°C" => 19,
            "BAR" => 320,
            "HPA" => 1010,
            "MV" => 13_600,
            "VOLT" or "V" => 13.6,
            "KM/H" => 62,
            "%" => 18,
            "MG/HUB" => 420,
            "H" => 290,
            _ => 0,
        };
        return Encode(physical, definition.Size, definition.Signed, definition.LittleEndian,
            definition.Multiplier, definition.Divisor, definition.Offset);
    }

    public static byte[] Encode(
        double physical, int size, bool signed, bool littleEndian, double multiplier, double divisor, double offset)
    {
        var raw = multiplier == 0 ? 0 : Math.Round((physical - offset) * divisor / multiplier);
        var bits = size * 8;
        var min = signed ? -Math.Pow(2, bits - 1) : 0;
        var max = signed ? Math.Pow(2, bits - 1) - 1 : Math.Pow(2, bits) - 1;
        var value = (long)Math.Clamp(raw, min, max);
        var bytes = new byte[size];
        for (var i = 0; i < size; i++)
        {
            var shift = 8 * (littleEndian ? i : size - 1 - i);
            bytes[i] = (byte)(value >> shift);
        }

        return bytes;
    }
}
