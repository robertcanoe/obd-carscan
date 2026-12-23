using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ObdCarScan.Tests.Support;

/// <summary>El programa de verdad, en su propio proceso, como lo abre el usuario.</summary>
internal sealed partial class RunningProgram : IDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _output = new();

    private RunningProgram(Process process) => _process = process;

    public string Output
    {
        get
        {
            lock (_output)
            {
                return _output.ToString();
            }
        }
    }

    public int Id => _process.Id;

    public static RunningProgram Start(string data, params string[] options) => Start(data, stuck: false, options);

    /// <param name="stuck">Con un hilo atascado dentro (<see cref="StartupHook"/>).</param>
    public static RunningProgram Start(string data, bool stuck, params string[] options)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        foreach (var argument in (string[])[Path.Combine(AppContext.BaseDirectory, "obd-carscan.dll"), "--no-browser", "--data", data, .. options])
        {
            start.ArgumentList.Add(argument);
        }

        if (stuck)
        {
            start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(StartupHook).Assembly.Location;
        }

        var program = new RunningProgram(Process.Start(start)!);
        program._process.OutputDataReceived += (_, e) => program.Add(e.Data);
        program._process.ErrorDataReceived += (_, e) => program.Add(e.Data);
        program._process.BeginOutputReadLine();
        program._process.BeginErrorReadLine();
        return program;
    }

    private void Add(string? line)
    {
        lock (_output)
        {
            _output.AppendLine(line);
        }
    }

    /// <summary>La dirección que imprime al arrancar.</summary>
    public async Task<string> Url()
    {
        for (var i = 0; i < 300; i++)
        {
            if (Address().Match(Output) is { Success: true } match)
            {
                return match.Value;
            }

            Assert.False(_process.HasExited, $"El programa ha terminado:\n{Output}");
            await Task.Delay(100);
        }

        throw new TimeoutException($"El programa no ha dicho su dirección:\n{Output}");
    }

    /// <returns>El código de salida.</returns>
    public async Task<int> Exit()
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await _process.WaitForExitAsync(patience.Token);
        return _process.ExitCode;
    }

    public void Kill()
    {
        _process.Kill();
        _process.WaitForExit();
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            Kill();
        }

        _process.Dispose();
    }

    [GeneratedRegex(@"http://\S+#k=[\w-]+")]
    private static partial Regex Address();
}
