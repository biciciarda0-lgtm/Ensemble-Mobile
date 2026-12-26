namespace EnsembleRoot.Scripts.Creations;

/// <summary>Strongly-typed category for live Alpha 0.5.0 telemetry sources (NativeAOT-safe, zero reflection).</summary>
public enum TelemetryPartKind : byte
{
	Motor = 0,
	Servo = 1,
	Transmission = 2,
	Piston = 3,
	Suspension = 4
}

/// <summary>Reusable value-type buffer populated by <see cref="ITelemetrySource.ReadTelemetry" />.</summary>
public struct TelemetrySample
{
	public float ValueA;
	public float ValueB;
	public float ValueC;
	public float ValueD;
	public float ValueE;
	public float? OptionalFloat;
	public int IntValue;
	public string? Text;
}

/// <summary>
///     Implemented by live mechanical asset handles so <c>Ui</c> can read real telemetry
///     without reflection, NativeAOT trimming issues, or <c>Ui -> BuildAssets</c> NsDepCop violations.
/// </summary>
public interface ITelemetrySource
{
	TelemetryPartKind TelemetryKind { get; }
	void ReadTelemetry(ref TelemetrySample sample);
}
