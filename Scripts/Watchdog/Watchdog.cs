using System.Diagnostics;
using System.Globalization;
using EnsembleRoot.Autoloading;
using EnsembleRoot.Common.Diagnostics;
using EnsembleRoot.Common.Utils;
using Godot;
using Serilog;

namespace EnsembleRoot.Scripts.Watchdog;

/// <summary>Fails fast when the main thread stops sending heartbeats for too long, i.e., when it hangs.</summary>
/// <remarks>
///     Heartbeats come from <see cref="_Process" />, which keeps running while the scene tree is paused. To block the
///     main thread on purpose, hold <see cref="HangDetection.Suspension" /> for the duration. An attached debugger
///     also suspends it.
/// </remarks>
[GlobalClass]
[Autoload(Order = AutoloadOrder.Last, FailurePolicy = AutoloadFailurePolicy.AskUser)]
public partial class Watchdog : Node, IAutoload
{
	// Four times the longest the game blocks its main thread on purpose (a Lua script's 5 s budget)
	private const int TimeoutMissCount = 20;

#if DEBUG
	private static readonly StringName HangAction = "debug_hang";
#endif

	private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

	private static byte _heartbeatFlag;

	private readonly CancellationTokenSource _cts = new();
	private Thread? _pollThread;
	private int _paused;
	private long _resumeUntil;
	public static event Action? Resumed;
	public override void _Notification(int what)
	{
		if (what == NotificationApplicationPaused) Volatile.Write(ref _paused, 1);
		if (what == NotificationApplicationResumed && Volatile.Read(ref _paused) != 0)
		{
			// Bounded allowance only for the first draw after a real pause.
			Volatile.Write(ref _resumeUntil, Stopwatch.GetTimestamp() + 2 * Stopwatch.Frequency);
			Heartbeat();
			Volatile.Write(ref _paused, 0);
			Resumed?.Invoke();
		}
	}

	public void Initialize()
	{
		ProcessMode = ProcessModeEnum.Always;

		Heartbeat();

		_pollThread = new Thread(Poll) { IsBackground = true, Name = $"{nameof(Watchdog)}.{nameof(Poll)}" };
		_pollThread.Start();
	}

	public override void _ExitTree()
	{
		_cts.Cancel();
		_pollThread?.Join(PollInterval);
	}

#if DEBUG
	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (!Input.IsActionJustPressedByEvent(HangAction, @event))
			return;

		Log.Warning("Hanging main thread (debug action)...");
		Thread.Sleep(Timeout.Infinite);
	}
#endif

	public override void _Process(double delta)
	{
		Heartbeat();
		// Keep the bounded grace through the first present, which follows _Process.
	}

	internal static void Heartbeat() => Volatile.Write(ref _heartbeatFlag, 1);

	private static void OnMissed(int missCount)
	{
		if (missCount == 1)
			PerfTelemetryRecorder.Shared.RecordWarning("watchdog", "heartbeat_missed");
		// Retain the first missed poll in telemetry. Escalate persistent stalls
		// to the on-screen warning without changing the fail-fast deadline.
		if (missCount == 2)
		{
			Log.Warning("{Class} heartbeat missed: {Count} / {MaxCount}", nameof(Watchdog), missCount, TimeoutMissCount);
		}

		if (missCount < TimeoutMissCount)
			return;

		var message = string.Create(
			CultureInfo.InvariantCulture,
			$"Main thread missed {missCount} heartbeat(s) in ~{(missCount * PollInterval).TotalSeconds} s.");

		// FailFast shows the crash popup
		Log.Fatal("{Message}", message);
		Main.FailFast();
	}

	private void Poll()
	{
		try
		{
			var missCount = 0;

			while (!_cts.Token.WaitHandle.WaitOne(PollInterval))
				if (
					Volatile.Read(ref _paused) != 0 || Stopwatch.GetTimestamp() < Volatile.Read(ref _resumeUntil) ||
					Interlocked.Exchange(ref _heartbeatFlag, 0) is 1 || HangDetection.IsSuspended ||
					Debugger.IsAttached)
					missCount = 0;
				else
					OnMissed(++missCount);
		}
		catch (Exception exception)
		{
			Main.FailFast(exception);
		}
	}
}
