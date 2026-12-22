using ObdCarScan.Diagnostics.Policy;

namespace ObdCarScan.Tests.Support;

/// <summary>Un coche del que consta que está parado, o por qué no consta.</summary>
internal sealed class Parked(string? problem) : IMotionInterlock
{
    public static Parked Yes { get; } = new(null);

    public string? MotionProblem => problem;
}
