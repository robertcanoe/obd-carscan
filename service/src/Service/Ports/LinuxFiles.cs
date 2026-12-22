using System.Runtime.InteropServices;

namespace ObdCarScan.Service.Ports;

/// <summary>Las pocas llamadas a Linux que .NET no ofrece.</summary>
internal static class LinuxFiles
{
    // errno.
    public const int NotPermitted = 1;
    public const int NoEntry = 2;
    public const int InputOutput = 5;
    public const int NoDeviceOrAddress = 6;
    public const int AccessDenied = 13;
    public const int Busy = 16;
    public const int NoDevice = 19;

    // Leer y escribir, sin que pase a ser la terminal del programa, sin esperar y sin heredarlo a otros procesos.
    private const int OpenFlags = 0x2 | 0x100 | 0x800 | 0x80000;

    public static bool CanReadAndWrite(string path) => access(path, 4 | 2) == 0;

    /// <summary>Abre el dispositivo y lo cierra en el acto: es la única forma de saber por qué no se deja abrir.</summary>
    public static int TryOpen(string path)
    {
        var descriptor = open(path, OpenFlags);
        if (descriptor < 0)
        {
            return Marshal.GetLastPInvokeError();
        }

        _ = close(descriptor);
        return 0;
    }

    /// <summary>A dónde apunta un enlace, sin seguirlo: vale para los de <c>/proc</c>, que apuntan a ficheros abiertos.</summary>
    public static string? ReadLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string? RealPath(string path)
    {
        var resolved = realpath(path, IntPtr.Zero);
        if (resolved == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(resolved);
        }
        finally
        {
            free(resolved);
        }
    }

#pragma warning disable SYSLIB1054 // DllImport basta aquí y evita código no seguro.
    [DllImport("libc", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern IntPtr realpath(string path, IntPtr resolved);

    [DllImport("libc")]
    private static extern void free(IntPtr pointer);

    [DllImport("libc", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int access(string path, int mode);

    [DllImport("libc", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true, SetLastError = true)]
    private static extern int open(string path, int flags);

    [DllImport("libc")]
    private static extern int close(int descriptor);
#pragma warning restore SYSLIB1054
}
