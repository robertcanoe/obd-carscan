namespace ObdCarScan.Diagnostics;

/// <summary>
/// Dónde guarda la aplicación sus datos: <c>$OBD_CARSCAN_DATA</c>, o la carpeta de datos del usuario
/// (<c>~/.local/share/obd-carscan</c> en Linux, <c>%LOCALAPPDATA%\obd-carscan</c> en Windows).
/// </summary>
public static class DataPaths
{
    public static string DefaultDirectory()
    {
        var configured = Environment.GetEnvironmentVariable("OBD_CARSCAN_DATA");
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "obd-carscan")
            : configured;
    }

    public static string DefaultProfilePath() => Path.Combine(DefaultDirectory(), "perfil-e90.sqlite");
}
