using System.Diagnostics;
using System.Globalization;
using EnsembleRoot.Autoloading;
using EnsembleRoot.Common.Audio;
using EnsembleRoot.Common.Diagnostics;
using EnsembleRoot.Common.Graphics;
using EnsembleRoot.Common.Interop;
using EnsembleRoot.Common.Text;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.Sessions;
using EnsembleRoot.Scripts.World;
using Godot;
using Serilog;
using TinyDialogsNet;
using Environment = System.Environment;

namespace EnsembleRoot;

/// <summary>
///     The entry point of Ensemble's code-behind. Boot-loads the nodes marked with <see cref="AutoloadAttribute" />
///     and owns error reporting, the application lifetime, and shutdown.
/// </summary>
public partial class Main : Node
{
	private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);

	private bool _isConfirmingQuit;
	private bool _isQuitting;
	private bool _isShutDown;
	private long _perfPreviousTicks;
	private long _perfNextWorldTicks;
	private long _perfNextReportTicks;
	private string _perfWorldStats = "world=unavailable";

	private bool _discardStreamPeak;
	private double _cpuPeak, _gpuPeak, _streamPeak;
	private int _gpuSamples;
	private double _previousReportMs;

	public bool IsPerfRecording => !IsHeadlessServer && PerfTelemetryRecorder.Shared.Enabled;

	// Explicit opt-in: no file I/O or world traversal when not recording.
	public void SetPerfRecording(bool enabled)
	{
		if (IsHeadlessServer || enabled == IsPerfRecording) return;
		RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), enabled);
		var recorder = PerfTelemetryRecorder.Shared;
		if (enabled)
		{
			recorder.Reset();
			_ = Scripts.Creations.LiveCreation.TakeDriveReport();
			_lastGcPause = GC.GetTotalPauseDuration();
			_cpuPeak = _gpuPeak = _streamPeak = _previousReportMs = 0;
			_gpuSamples = 0;
			_discardStreamPeak = true;
			_perfPreviousTicks = _perfNextWorldTicks = 0;
			_perfNextReportTicks = Stopwatch.GetTimestamp() + 10 * Stopwatch.Frequency;
			_perfWorldStats = "world=unavailable";
			recorder.Enabled = true;
			SetProcess(true);
			Log.Information("PERF_DEV1 recording started (rolling {Frames} frames, Stopwatch frequency {Frequency})",
				recorder.FrameCapacity, Stopwatch.Frequency);
		}
		else
		{
			recorder.Enabled = false;
			SetProcess(false);
			FlushPerfReport("stop");
			_perfPreviousTicks = 0;
		}
	}

	private TimeSpan _lastGcPause;

	private void FlushPerfReport(string reason)
	{
		var start = Stopwatch.GetTimestamp();
		var gcPause = GC.GetTotalPauseDuration();
		var metrics = string.Create(CultureInfo.InvariantCulture,
			$"PERF_DEV51 gc_pause_ms={(gcPause - _lastGcPause).TotalMilliseconds:F2} requested={MobileGraphicsSettings.FpsLimit} cap={Engine.MaxFps} vsync={DisplayServer.WindowGetVsyncMode()} hz={DisplayServer.ScreenGetRefreshRate():F2} {Scripts.Creations.LiveCreation.TakeDriveReport()} viewport_cpu_peak_ms={_cpuPeak:F2} viewport_gpu_peak_ms={(_gpuSamples == 0 ? -1 : _gpuPeak):F2} gpu_samples={_gpuSamples} stream_peak_ms={_streamPeak:F2} heap_bytes={GC.GetTotalMemory(false)} previous_report_ms={_previousReportMs:F2}");
		_lastGcPause = gcPause;
		Log.Information("PERF_DEV1 {Reason}: {Report} | {World} | {Metrics}", reason, PerfTelemetryRecorder.Shared.FlushReportBatch(), _perfWorldStats, metrics);
		_cpuPeak = _gpuPeak = _streamPeak = 0;
		_gpuSamples = 0;
		_previousReportMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
	}

	public override void _Process(double delta)
	{
		if (IsHeadlessServer) return;
		var recorder = PerfTelemetryRecorder.Shared;
		if (!recorder.Enabled || recorder.IsPaused) return;
		var now = Stopwatch.GetTimestamp();
		if (_perfPreviousTicks == 0)
		{
			_perfPreviousTicks = now;
			return;
		}
		recorder.SetProcessMs(FrameTimes.ProcessMs);
		recorder.SetPhysicsMs(FrameTimes.PhysicsMs);

		// Main viewport only. GPU results may lag and zero means unavailable.
		var rid = GetViewport().GetViewportRid();
		var gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
		var cpu = RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid);
		if (gpu > 0 && double.IsFinite(gpu))
		{
			_gpuSamples++;
			_gpuPeak = Math.Max(_gpuPeak, gpu);
		}
		if (cpu > 0 && double.IsFinite(cpu)) _cpuPeak = Math.Max(_cpuPeak, cpu);

		// Snapshot already collected world data, not another traversal of all rigid bodies.
		if (now >= _perfNextWorldTicks)
		{
			_perfNextWorldTicks = now + Stopwatch.Frequency / 4;
			var openWorld = WorldManager.Instance?.World?.GetNodeOrNull("Map/OpenWorld");
			var queued = -1;
			var tiles = -1;
			var active = -1;
			var sleeping = -1;
			double buildMs = 0;
			_perfWorldStats = "world=unavailable";
			if (openWorld is { } world && world.HasMethod("get_perf_stats"))
			{
				var peak = world.Call("take_stream_peak_ms").AsDouble();
				if (!_discardStreamPeak) _streamPeak = Math.Max(_streamPeak, peak);
				_discardStreamPeak = false;
				var stats = world.Call("get_perf_stats").AsGodotDictionary();
				queued = stats["inflight_jobs"].AsInt32(); // includes ready jobs until applied
				tiles = stats["phys_tiles"].AsInt32();
				active = stats["active_vehicle_bodies"].AsInt32();
				sleeping = stats["sleeping_vehicle_bodies"].AsInt32();
				buildMs = stats["last_build_ms"].AsDouble();
				_perfWorldStats = string.Create(CultureInfo.InvariantCulture,
					$"frozen_bodies={stats["frozen_vehicle_bodies"].AsInt32()} raw_focus={stats["raw_focus_count"].AsInt32()} tile_buckets={stats["focus_tile_buckets"].AsInt32()} empty_foliage={stats["empty_foliage_regions"].AsInt32()} avoided={stats["foliage_requeue_avoided"].AsInt64()} view_requested={stats["view_distance_requested"].AsDouble():F0} view_effective={stats["view_distance_effective"].AsDouble():F0}");
			}
			recorder.SetTerrainSnapshot(buildMs, queued, tiles);
			recorder.SetRenderAndBodySnapshot(
				(int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame), active, sleeping);
		}
		recorder.RecordFrame((now - _perfPreviousTicks) * 1000.0 / Stopwatch.Frequency, now);
		_perfPreviousTicks = now;
		if (now >= _perfNextReportTicks)
		{
			_perfNextReportTicks = now + 10 * Stopwatch.Frequency;
			FlushPerfReport("rolling");
		}
	}

	public static Main? Instance { get; private set; }

	public static bool IsHeadlessServer { get; } =
		string.Equals(DisplayServer.GetName(), "headless", StringComparison.Ordinal);

	public static bool AreAutoloadsLoaded { get; private set; }

	private static AutoloadScope RuntimeScope =>
		IsHeadlessServer ? AutoloadScope.HeadlessServer : AutoloadScope.RegularClient;

	public static event Action? AutoloadsReady;

	public override void _EnterTree()
	{
		Instance = this;
		BootTrace.Mark("Main enter tree");

		AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
		TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
	}

	public override void _Ready()
	{
		SetProcess(false); // telemetry opt-in only
		Console.WriteLine($"Starting {nameof(Main)}... (IsHeadlessServer={IsHeadlessServer})");
		BootTrace.Mark("Main ready");
		Volume.Restore();
		AppCulture.Restore();
		if (!IsHeadlessServer)
		{
			BootTrace.Mark("Graphics settings begin");
			MobileGraphicsSettings.Apply(GetTree());
			BootTrace.Mark("Graphics settings done");
			MobileGraphicsSettings.SettingsChanged += OnGraphicsSettingsChanged;
			GetTree().Root.SizeChanged += OnGraphicsSettingsChanged;
		}

		if (IsHeadlessServer)
			Load();
		else
			_ = LoadDeferredAsync();
	}

	public override void _ExitTree()
	{
		MobileGraphicsSettings.SettingsChanged -= OnGraphicsSettingsChanged;
		if (!IsHeadlessServer && GetTree()?.Root is { } root)
			root.SizeChanged -= OnGraphicsSettingsChanged;
		AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
		TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

		if (ReferenceEquals(Instance, this))
			Instance = null;

		// Finalizers release Godot objects, and one running while the engine tears down segfaults the process, so the
		// pending ones run while it still stands
		GC.Collect();
		GC.WaitForPendingFinalizers();
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationResumed && !IsHeadlessServer && OS.HasFeature("android"))
			Callable.From(MobileGraphicsSettings.ResumeFramePolicy).CallDeferred();
		if (what == NotificationApplicationPaused && IsPerfRecording)
		{
			PerfTelemetryRecorder.Shared.RecordPause();
			_perfPreviousTicks = 0;
		}
		else if (what == NotificationApplicationResumed && IsPerfRecording)
		{
			PerfTelemetryRecorder.Shared.RecordResume();
			_discardStreamPeak = true;
			_perfPreviousTicks = _perfNextWorldTicks = 0;
			_perfNextReportTicks = Stopwatch.GetTimestamp() + 10 * Stopwatch.Frequency;
		}
		if (what == NotificationWMCloseRequest)
			RequestQuit();
		else if (what == NotificationQuitting)
			_ = OnQuitAsync();
	}

	/// <summary>
	///     Quits as closing the window does: after the player confirms, if others are connected to a session they host.
	/// </summary>
	public void RequestQuit() => _ = RequestQuitAsync();

	public void Quit() => GetTree().Root.PropagateNotification(NotificationQuitting);

	/// <summary>
	///     Asks the player to confirm ending a session they host while others are connected, as it ends for them too.
	///     True when confirmed, or when no one else is affected.
	/// </summary>
	public static async Task<bool> ConfirmEndingSessionAsync(string title, string action)
	{
		if (IsHeadlessServer || SessionManager.Instance is not { IsServer: true, RemotePeerCount: > 0 and var count })
			return true;

		var message = string.Create(
			CultureInfo.InvariantCulture,
			$"{count} other player(s) are in the session you host.\n{action} ends it for all of them.\n\nContinue?");

		// A box that can't open answers No, which would leave no way to quit
		try
		{
			if (await Task.Run(static () => YesNoDialog.IsAvailable).ConfigureAwait(true))
				return await YesNoDialog.AskAsync(title, message, MessageBoxIconType.Warning, false)
					.ConfigureAwait(true);

			Log.Warning("Ending the session without asking, as no dialog can open here");
		}
		catch (Exception exception)
		{
			Log.Error(exception, "Failed to show dialog; ending the session without asking");
		}

		return true;
	}

	public static void FailFast(Exception? exception = null)
	{
		BootTrace.Mark("FATAL: " + (exception?.ToString() ?? "explicit FailFast"));
		if (!IsHeadlessServer && !OS.HasFeature("android"))
			ShowCrashPopup();

		PCall(Log.CloseAndFlush);
		Environment.FailFast(null, exception);
	}

	public static bool AskUser(string title, string message)
	{
		// No one can answer a headless process, where tinyfd would wait on the console, so it answers No
		if (IsHeadlessServer || OS.HasFeature("android"))
			return false;

		var token = new object();
		HangDetection.Suspension.Acquire(token);

		try
		{
			return YesNoDialog.Ask(title, message, MessageBoxIconType.Error, false);
		}
		catch (Exception exception)
		{
			Log.Error(exception, "Failed to show dialog");
			return false;
		}
		finally
		{
			HangDetection.Suspension.Release(token);
		}
	}

	public static string FormatFailureMessage(string action, Exception exception, string consequence) =>
		$"{action}:\n\n{exception}\n\nContinue anyway?\n{consequence}";

	private static void ShowCrashPopup()
	{
		try
		{
			TinyDialogs.Beep();

			TinyDialogs.NotifyPopup(
				NotificationIconType.Error, $"{GameName} Crashed",
				$"{GameName} crashed. Please contact the developer(s) or review the logs. " +
				"Run the game in a console (Command Prompt, PowerShell, Terminal, etc.) to view stdout/stderr.");
		}
		catch (Exception exception)
		{
			PCall(() => Log.Error(exception, "Failed to show crash popup"));
		}
	}

	private static void PCall(Action action)
	{
		try
		{
			action();
		}
		catch
		{
			// Best effort: there is nowhere left to report a failure
		}
	}

	private void OnGraphicsSettingsChanged()
	{
		if (!IsHeadlessServer && IsInsideTree())
			MobileGraphicsSettings.Apply(GetTree());
	}

	private static void OnUnhandledException(object? _, UnhandledExceptionEventArgs e)
	{
		if (e.ExceptionObject is Exception exception)
			Log.Fatal(
				exception,
				GameName + " intercepted an unhandled exception (IsTerminating={IsTerminating})", e.IsTerminating);
		else
			Log.Fatal(
				GameName + " intercepted an unhandled exception (IsTerminating={IsTerminating}):\n{Exception}",
				e.IsTerminating, e.ExceptionObject);

		if (e.IsTerminating)
			FailFast(e.ExceptionObject as Exception);
	}

	private static void OnUnobservedTaskException(object? _, UnobservedTaskExceptionEventArgs e)
	{
		e.SetObserved();
		Log.Error(e.Exception, GameName + " mitigated an unobserved task exception");
	}

	private static void OnAutoloadFailed(AutoloadDefinition definition, AutoloadLoadStage stage, Exception exception)
	{
		Log.Error(exception, "Failed to load {Type} during {Stage} stage", definition.Type.FullName, stage);

		switch (definition.Attribute.FailurePolicy)
		{
			case AutoloadFailurePolicy.LogAndContinue:
				break;

			case AutoloadFailurePolicy.FailFast:
				FailFast(exception);
				break;

			case AutoloadFailurePolicy.AskUser:
			{
				var message = FormatFailureMessage(
					$"Failed to load the {definition.Type.Name} autoload during the {stage} stage", exception,
					$"{GameName} may be left in an unstable or partially initialized state.");

				if (!AskUser("Autoload Initialization Failed", message))
					FailFast(exception);

				break;
			}

			default:
				throw new UnreachableException();
		}
	}

	// Asking again means the first request is stuck, e.g., on a dialog that never showed or a teardown that hangs
	private async Task RequestQuitAsync()
	{
		if (_isQuitting)
		{
			Log.Warning("Close requested again while quitting, so quitting at once");
			GetTree().Quit();

			return;
		}

		if (_isConfirmingQuit)
		{
			Log.Warning("Close requested again while confirming, so quitting without an answer");
			Quit();

			return;
		}

		_isConfirmingQuit = true;

		try
		{
			if (await ConfirmEndingSessionAsync($"Quit {GameName}?", "Quitting").ConfigureAwait(true))
				Quit();
		}
		finally
		{
			_isConfirmingQuit = false;
		}
	}

	private async Task OnQuitAsync()
	{
		if (_isQuitting)
			return;

		_isQuitting = true;
		SetPerfRecording(false);
		Log.Debug("Shutdown notification received. Starting shutdown sequence...");

		var children = GetChildren();

		// Queued frees run in order, so reversing the load order tears dependents down before what they depend on
		for (var i = children.Count - 1; i >= 0; i--)
			children[i].QueueFree();

		var tree = GetTree();
		var rootChildren = tree.Root.GetChildren();

		for (var i = rootChildren.Count - 1; i >= 0; i--)
		{
			var child = rootChildren[i];

			if (!ReferenceEquals(child, this))
				child.QueueFree();
		}

		Log.Debug("Queued children to be freed. Awaiting children removal...");

		// Doesn't rely on this method resuming, so a stuck teardown can't keep the game open (the logger is gone)
		tree.CreateTimer(ShutdownTimeout.TotalSeconds, true, false, true).Timeout += () =>
		{
			if (_isShutDown)
				return;

			Console.Error.WriteLine(string.Create(
				CultureInfo.InvariantCulture,
				$"Shutdown didn't finish within {ShutdownTimeout.TotalSeconds} s. Quitting anyway..."));

			tree.Quit();
		};

		while (tree.Root.GetChildCount() > 1 || GetChildCount() > 0)
			await tree.ToSignalAsync(SceneTree.SignalName.ProcessFrame);

		_isShutDown = true;

		Console.WriteLine("All children removed. Quitting the application...");
		tree.Quit();
	}

	private async Task LoadDeferredAsync()
	{
		// Testing showed that the Avalonia UI takes exactly 3 frames to appear, for unclear reasons
		var renderingServer = RenderingServer.Singleton;

		for (var i = 0; i < 3; i++)
		{
			RenderingServer.ForceDraw();
			await renderingServer.ToSignalAsync(RenderingServer.SignalName.FramePostDraw);
		}

		CallDeferred(MethodName.Load);
	}

	private void Load()
	{
		// Autoloads added mid-shutdown would never be freed, so the quit sequence would wait on them forever
		if (_isQuitting)
			return;

		Console.WriteLine($"Starting {nameof(Main)} loading sequence (boot-load autoloads)...");
		BootTrace.Mark("autoloads begin");
		LoadAutoloads();

		Log.Debug("Finished {Class} loading sequence. Emitting {Event}...", nameof(Main), nameof(AutoloadsReady));

		AreAutoloadsLoaded = true;
		AutoloadsReady?.Invoke();
		BootTrace.Mark("autoloads ready");
	}

	private void LoadAutoloads()
	{
		var stopwatch = Stopwatch.StartNew();

		var definitions = AutoloadRegistry.GetAll()
			.Where(static definition => (definition.Attribute.Scope & RuntimeScope) is not AutoloadScope.None)
			.OrderBy(static definition => definition.Attribute.Order);

		var loadedCount = 0;

		// ReSharper disable once LoopCanBeConvertedToQuery
		foreach (var definition in definitions)
			if (LoadAutoload(definition))
				loadedCount++;

		stopwatch.Stop();
		Log.Debug("Loaded {Count} autoload(s) in {ElapsedMs:F3} ms", loadedCount, stopwatch.Elapsed.TotalMilliseconds);
	}

	private bool LoadAutoload(AutoloadDefinition definition)
	{
		var fullName = definition.Type.FullName!;
		BootTrace.Mark("autoload begin " + fullName);
		var stage = AutoloadLoadStage.Factory;
		Node? instance = null;

		Log.Debug(
			"Loading {Type}... (Scope={Scope}, Order={Order}, FailurePolicy={FailurePolicy})",
			fullName, definition.Attribute.Scope, definition.Attribute.Order, definition.Attribute.FailurePolicy);

		try
		{
			var stopwatch = Stopwatch.StartNew();

			instance = definition.Factory();
			instance.Name = fullName[(fullName.IndexOf('.', StringComparison.Ordinal) + 1)..].Replace('.', '-');

			stage = AutoloadLoadStage.AddChild;
			AddChild(instance);
			instance.TreeExited += () => Log.Debug("Unloaded {Type}", fullName);

			stage = AutoloadLoadStage.Initialize;
			if (instance is IAutoload autoload)
				autoload.Initialize();

			stopwatch.Stop();
			Log.Debug("Loaded {Type} in {ElapsedMs:F3} ms", fullName, stopwatch.Elapsed.TotalMilliseconds);

			BootTrace.Mark("autoload ready " + fullName);
			return true;
		}
		catch (Exception exception)
		{
			BootTrace.Mark("autoload failed " + fullName + ": " + exception);
			instance?.QueueFree();
			OnAutoloadFailed(definition, stage, exception);

			return false;
		}
	}

	private enum AutoloadLoadStage : byte
	{
		Factory,
		AddChild,
		Initialize
	}
}
