using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace EnsembleRoot.Common.Diagnostics;

public readonly record struct PerfFrameSample(
	long TimestampTicks,
	double FrameMs,
	double ProcessMs,
	double PhysicsMs,
	double MobileUiMs,
	double LegacyUiMs,
	double TerrainBuildMs,
	int DrawCalls,
	int TerrainQueued,
	int PhysTiles,
	int ActiveBodies,
	int SleepingBodies,
	int Gen0Collections,
	int Gen1Collections,
	int Gen2Collections,
	long AllocatedBytesDelta);

public readonly record struct PerfEvent(
	long TimestampTicks,
	string Kind,
	string Detail);

public readonly record struct PerfSummary(
	int SampleCount,
	double AvgFps,
	double OnePercentLowFps,
	double P50Ms,
	double P95Ms,
	double P99Ms,
	double AvgProcessMs,
	double AvgPhysicsMs,
	double AvgMobileUiMs,
	double AvgLegacyUiMs,
	double MaxTerrainBuildMs,
	int LastDrawCalls,
	int LastTerrainQueued,
	int LastPhysTiles,
	int LastActiveBodies,
	int LastSleepingBodies,
	int Gen0Delta,
	int Gen1Delta,
	int Gen2Delta,
	long TotalAllocatedBytesDelta,
	int PauseCount,
	int ResumeCount,
	int WarningCount, double PointOnePercentLowFps = 0);

/// <summary>
///     Optional, bounded-memory, zero-personal-data performance telemetry recorder.
///     Disabled by default to keep frame overhead negligible. Never writes to disk per frame.
/// </summary>
public sealed class PerfTelemetryRecorder
{
	public const int DefaultMaxFrames = 8192;
	public const int DefaultMaxEvents = 256;

	public static PerfTelemetryRecorder Shared { get; } = new();

	private readonly object _gate = new();
	private readonly PerfFrameSample[] _frames;
	private readonly PerfEvent[] _events;
	private readonly double[] _sortBuffer;

	private int _frameHead;
	private int _frameCount;
	private int _eventHead;
	private int _eventCount;
	private int _pauseCount;
	private int _resumeCount;
	private int _warningCount;
	private bool _isPaused;
	private long _pausedAtTicks;
	private long _lastAllocatedBytes;
	private int _lastGen0;
	private int _lastGen1;
	private int _lastGen2;
	private bool _gcBaselineInitialized;

	private double _pendingProcessMs;
	private double _pendingPhysicsMs;
	private double _pendingMobileUiMs;
	private double _pendingLegacyUiMs;
	private double _pendingTerrainBuildMs;
	private int _pendingDrawCalls;
	private int _pendingTerrainQueued;
	private int _pendingPhysTiles;
	private int _pendingActiveBodies;
	private int _pendingSleepingBodies;

	private volatile bool _enabled;

	public PerfTelemetryRecorder(int maxFrames = DefaultMaxFrames, int maxEvents = DefaultMaxEvents)
	{
		if (maxFrames < 1)
			throw new ArgumentOutOfRangeException(nameof(maxFrames));
		if (maxEvents < 1)
			throw new ArgumentOutOfRangeException(nameof(maxEvents));

		_frames = new PerfFrameSample[maxFrames];
		_events = new PerfEvent[maxEvents];
		_sortBuffer = new double[maxFrames];
	}

	public bool Enabled
	{
		get => _enabled;
		set
		{
			lock (_gate)
			{
				if (value && !_enabled)
				{
					_isPaused = false;
					_pausedAtTicks = 0;
					ResetGcBaselineLocked();
				}
				_enabled = value;
			}
		}
	}

	public bool IsPaused
	{
		get
		{
			lock (_gate)
				return _isPaused;
		}
	}

	public int FrameCapacity => _frames.Length;
	public int EventCapacity => _events.Length;

	public int SampleCount
	{
		get
		{
			lock (_gate)
				return _frameCount;
		}
	}

	public int EventCount
	{
		get
		{
			lock (_gate)
				return _eventCount;
		}
	}

	public void Reset()
	{
		lock (_gate)
		{
			_frameHead = 0;
			_frameCount = 0;
			_eventHead = 0;
			_eventCount = 0;
			_pauseCount = 0;
			_resumeCount = 0;
			_warningCount = 0;
			_isPaused = false;
			_pausedAtTicks = 0;
			_pendingProcessMs = 0;
			_pendingPhysicsMs = 0;
			_pendingMobileUiMs = 0;
			_pendingLegacyUiMs = 0;
			_pendingTerrainBuildMs = 0;
			_pendingDrawCalls = 0;
			_pendingTerrainQueued = 0;
			_pendingPhysTiles = 0;
			_pendingActiveBodies = 0;
			_pendingSleepingBodies = 0;
			ResetGcBaselineLocked();
		}
	}

	public void RecordPause(string reason = "app_paused", long? timestampTicks = null)
	{
		if (!_enabled)
			return;

		var now = timestampTicks ?? Stopwatch.GetTimestamp();
		lock (_gate)
		{
			if (!_enabled || _isPaused) return;
			_isPaused = true;
			_pausedAtTicks = now;
			_pauseCount++;
			AddEventLocked(now, "pause", SanitizeDetail(reason));
		}
	}

	public void RecordResume(string reason = "app_resumed", long? timestampTicks = null)
	{
		if (!_enabled)
			return;

		var now = timestampTicks ?? Stopwatch.GetTimestamp();
		lock (_gate)
		{
			if (!_enabled || !_isPaused) return;
			var pauseMs = _isPaused && now >= _pausedAtTicks
				? (now - _pausedAtTicks) * 1000.0 / Stopwatch.Frequency
				: 0.0;
			_isPaused = false;
			_pausedAtTicks = 0;
			_resumeCount++;
			ResetGcBaselineLocked();
			_pendingMobileUiMs = _pendingLegacyUiMs = 0;
			AddEventLocked(
				now,
				"resume",
				string.Create(CultureInfo.InvariantCulture, $"{SanitizeDetail(reason)} paused_ms={pauseMs:F1}"));
		}
	}

	public void RecordWarning(string kind, string detail, long? timestampTicks = null)
	{
		if (!_enabled)
			return;

		var now = timestampTicks ?? Stopwatch.GetTimestamp();
		lock (_gate)
		{
			if (!_enabled) return;
			_warningCount++;
			AddEventLocked(now, SanitizeDetail(kind), SanitizeDetail(detail));
		}
	}

	public void SetProcessMs(double ms)
	{
		if (!_enabled)
			return;
		lock (_gate)
			_pendingProcessMs = ms;
	}

	public void SetPhysicsMs(double ms)
	{
		if (!_enabled)
			return;
		lock (_gate)
			_pendingPhysicsMs = ms;
	}

	public void SetMobileUiMs(double ms)
	{
		if (!_enabled)
			return;
		lock (_gate)
			_pendingMobileUiMs += ms;
	}

	public void SetLegacyUiMs(double ms)
	{
		if (!_enabled)
			return;
		lock (_gate)
			_pendingLegacyUiMs += ms;
	}

	public void SetTerrainSnapshot(double buildMs, int queued, int physTiles)
	{
		if (!_enabled)
			return;
		lock (_gate)
		{
			_pendingTerrainBuildMs = buildMs;
			_pendingTerrainQueued = queued;
			_pendingPhysTiles = physTiles;
		}
	}

	public void SetRenderAndBodySnapshot(int drawCalls, int activeBodies, int sleepingBodies)
	{
		if (!_enabled)
			return;
		lock (_gate)
		{
			_pendingDrawCalls = drawCalls;
			_pendingActiveBodies = activeBodies;
			_pendingSleepingBodies = sleepingBodies;
		}
	}

	/// <summary>
	///     Records one frame sample in O(1) without allocating. Skips frames while paused so
	///     background suspension time never pollutes frame-time percentiles.
	/// </summary>
	public bool RecordFrame(double frameMs, long? timestampTicks = null)
	{
		if (!_enabled || !double.IsFinite(frameMs) || frameMs <= 0.0)
			return false;

		var now = timestampTicks ?? Stopwatch.GetTimestamp();
		lock (_gate)
		{
			if (!_enabled || _isPaused)
				return false;

			if (!_gcBaselineInitialized)
				ResetGcBaselineLocked();

			var gen0 = GC.CollectionCount(0);
			var gen1 = GC.CollectionCount(1);
			var gen2 = GC.CollectionCount(2);
			var alloc = GC.GetTotalAllocatedBytes(false);

			var sample = new PerfFrameSample(
				now,
				frameMs,
				_pendingProcessMs,
				_pendingPhysicsMs,
				_pendingMobileUiMs,
				_pendingLegacyUiMs,
				_pendingTerrainBuildMs,
				_pendingDrawCalls,
				_pendingTerrainQueued,
				_pendingPhysTiles,
				_pendingActiveBodies,
				_pendingSleepingBodies,
				gen0 - _lastGen0,
				gen1 - _lastGen1,
				gen2 - _lastGen2,
				Math.Max(0L, alloc - _lastAllocatedBytes));

			_pendingMobileUiMs = _pendingLegacyUiMs = 0;
			_lastGen0 = gen0;
			_lastGen1 = gen1;
			_lastGen2 = gen2;
			_lastAllocatedBytes = alloc;

			_frames[_frameHead] = sample;
			_frameHead = (_frameHead + 1) % _frames.Length;
			if (_frameCount < _frames.Length)
				_frameCount++;

			return true;
		}
	}

	/// <summary>
	///     Computes summary statistics over the bounded frame buffer.
	///     1% low FPS is defined as 1000.0 divided by the mean frame time of the slowest 1% of frames (at least 1 frame).
	/// </summary>
	public PerfSummary GetSummary()
	{
		lock (_gate)
			return GetSummaryLocked();
	}

	public string FlushReportBatch()
	{
		lock (_gate)
		{
			var summary = GetSummaryLocked();
			var sb = new StringBuilder(512);
			sb.Append(CultureInfo.InvariantCulture,
				$"frames={summary.SampleCount} fps_avg={summary.AvgFps:F1} fps_1pct_low={summary.OnePercentLowFps:F1} fps_0_1pct_low={summary.PointOnePercentLowFps:F1} ");
			sb.Append(CultureInfo.InvariantCulture,
				$"p50_ms={summary.P50Ms:F2} p95_ms={summary.P95Ms:F2} p99_ms={summary.P99Ms:F2} ");
			sb.Append(CultureInfo.InvariantCulture,
				$"proc_ms={summary.AvgProcessMs:F2} phys_ms={summary.AvgPhysicsMs:F2} ");
			sb.Append(CultureInfo.InvariantCulture,
				$"mob_ui_ms={summary.AvgMobileUiMs:F2} av_ui_ms={summary.AvgLegacyUiMs:F2} ");
			sb.Append(CultureInfo.InvariantCulture,
				$"terrain_max_ms={summary.MaxTerrainBuildMs:F2} terrain_q={summary.LastTerrainQueued} phys_tiles={summary.LastPhysTiles} ");
			sb.Append(CultureInfo.InvariantCulture,
				$"draw_calls={summary.LastDrawCalls} bodies_active={summary.LastActiveBodies} bodies_sleep={summary.LastSleepingBodies} ");
			sb.Append(CultureInfo.InvariantCulture,
				$"gc={summary.Gen0Delta}/{summary.Gen1Delta}/{summary.Gen2Delta} alloc_bytes={summary.TotalAllocatedBytesDelta} ");
			sb.Append(CultureInfo.InvariantCulture,
				$"pauses={summary.PauseCount} resumes={summary.ResumeCount} warnings={summary.WarningCount}");

			// Last ten wall-clock seconds in one-second buckets; empty/paused buckets are omitted.
			// This makes recurring stalls visible rather than hiding them in a rolling average.
			if (_frameCount > 0)
			{
				Span<int> counts = stackalloc int[10];
				Span<double> sums = stackalloc double[10];
				Span<double> peaks = stackalloc double[10];
				counts.Clear(); sums.Clear(); peaks.Clear();
				int slow = 0, severe = 0, withGc = 0;
				PerfFrameSample worst = default;
				var latest = _frames[(_frameHead - 1 + _frames.Length) % _frames.Length].TimestampTicks;
				var first = (_frameHead - _frameCount + _frames.Length) % _frames.Length;
				for (var i = 0; i < _frameCount; i++)
				{
					var f = _frames[(first + i) % _frames.Length];
					var age = latest - f.TimestampTicks;
					if (age < 0 || age >= 10 * Stopwatch.Frequency) continue;
					if (f.FrameMs > worst.FrameMs) worst = f;
					if (f.FrameMs >= 33.333)
					{
						slow++;
						if (f.FrameMs >= 50) severe++;
						if (f.Gen0Collections > 0 || f.Gen1Collections > 0 || f.Gen2Collections > 0) withGc++;
					}
					var bucket = (int)(age / Stopwatch.Frequency);
					counts[bucket]++;
					sums[bucket] += f.FrameMs;
					peaks[bucket] = Math.Max(peaks[bucket], f.FrameMs);
				}
				sb.Append(CultureInfo.InvariantCulture,
					$" slow33_10s={slow} slow50_10s={severe} slow_with_gc_10s={withGc} worst_ticks={worst.TimestampTicks} worst_ms={worst.FrameMs:F2} worst_proc_ms={worst.ProcessMs:F2} worst_phys_ms={worst.PhysicsMs:F2} worst_mobile_ms={worst.MobileUiMs:F2} worst_legacy_ms={worst.LegacyUiMs:F2} worst_alloc={worst.AllocatedBytesDelta}");
				sb.Append(CultureInfo.InvariantCulture, $"\nlatest_ticks={latest} one_second_buckets (age_s:fps/max_ms):");
				for (var i = 9; i >= 0; i--)
					if (counts[i] > 0)
						sb.Append(CultureInfo.InvariantCulture, $" {i}:{1000.0 * counts[i] / sums[i]:F1}/{peaks[i]:F1}");
			}

			if (_eventCount > 0)
			{
				var evStart = (_eventHead - _eventCount + _events.Length) % _events.Length;
				for (var i = 0; i < _eventCount; i++)
				{
					var ev = _events[(evStart + i) % _events.Length];
					sb.Append('\n');
					sb.Append(CultureInfo.InvariantCulture, $"event ts={ev.TimestampTicks} kind={ev.Kind} detail={ev.Detail}");
				}
				_eventHead = 0;
				_eventCount = 0;
			}

			return sb.ToString();
		}
	}

	private PerfSummary GetSummaryLocked()
	{
		if (_frameCount == 0)
		{
			return new PerfSummary(
				0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
				0, 0, 0, 0, _pauseCount, _resumeCount, _warningCount);
		}

		double sumFrame = 0, sumProcess = 0, sumPhysics = 0, sumMobileUi = 0, sumLegacyUi = 0;
		double maxTerrain = 0;
		long totalAlloc = 0;
		int gc0 = 0, gc1 = 0, gc2 = 0;

		var start = (_frameHead - _frameCount + _frames.Length) % _frames.Length;
		for (var i = 0; i < _frameCount; i++)
		{
			var s = _frames[(start + i) % _frames.Length];
			_sortBuffer[i] = s.FrameMs;
			sumFrame += s.FrameMs;
			sumProcess += s.ProcessMs;
			sumPhysics += s.PhysicsMs;
			sumMobileUi += s.MobileUiMs;
			sumLegacyUi += s.LegacyUiMs;
			if (s.TerrainBuildMs > maxTerrain)
				maxTerrain = s.TerrainBuildMs;
			totalAlloc += s.AllocatedBytesDelta;
			gc0 += s.Gen0Collections;
			gc1 += s.Gen1Collections;
			gc2 += s.Gen2Collections;
		}

		Array.Sort(_sortBuffer, 0, _frameCount);

		var p50 = Percentile(_sortBuffer, _frameCount, 0.50);
		var p95 = Percentile(_sortBuffer, _frameCount, 0.95);
		var p99 = Percentile(_sortBuffer, _frameCount, 0.99);

		var slowCount = Math.Max(1, (int)Math.Ceiling(_frameCount * 0.01));
		double slowSum = 0;
		for (var i = _frameCount - slowCount; i < _frameCount; i++)
			slowSum += _sortBuffer[i];
		var slowMeanMs = slowSum / slowCount;
		var tailCount = Math.Max(1, (int)Math.Ceiling(_frameCount * .001));
		double tailSum = 0;
		for (var i = _frameCount - tailCount; i < _frameCount; i++) tailSum += _sortBuffer[i];

		var avgFrameMs = sumFrame / _frameCount;
		var last = _frames[(_frameHead - 1 + _frames.Length) % _frames.Length];

		return new PerfSummary(
			_frameCount,
			avgFrameMs > 0 ? 1000.0 / avgFrameMs : 0,
			slowMeanMs > 0 ? 1000.0 / slowMeanMs : 0,
			p50,
			p95,
			p99,
			sumProcess / _frameCount,
			sumPhysics / _frameCount,
			sumMobileUi / _frameCount,
			sumLegacyUi / _frameCount,
			maxTerrain,
			last.DrawCalls,
			last.TerrainQueued,
			last.PhysTiles,
			last.ActiveBodies,
			last.SleepingBodies,
			gc0,
			gc1,
			gc2,
			totalAlloc,
			_pauseCount,
			_resumeCount,
			_warningCount, tailSum > 0 ? 1000 * tailCount / tailSum : 0);
	}

	private void AddEventLocked(long ts, string kind, string detail)
	{
		_events[_eventHead] = new PerfEvent(ts, kind, detail);
		_eventHead = (_eventHead + 1) % _events.Length;
		if (_eventCount < _events.Length)
			_eventCount++;
	}

	private void ResetGcBaselineLocked()
	{
		_lastGen0 = GC.CollectionCount(0);
		_lastGen1 = GC.CollectionCount(1);
		_lastGen2 = GC.CollectionCount(2);
		_lastAllocatedBytes = GC.GetTotalAllocatedBytes(false);
		_gcBaselineInitialized = true;
	}

	private static double Percentile(double[] sorted, int count, double p)
	{
		if (count <= 0)
			return 0;
		var idx = (int)Math.Ceiling(p * count) - 1;
		idx = Math.Clamp(idx, 0, count - 1);
		return sorted[idx];
	}

	private static string SanitizeDetail(string value)
	{
		if (string.IsNullOrEmpty(value))
			return "-";
		var trimmed = value.Length > 120 ? value[..120] : value;
		return trimmed.Replace('\n', ' ').Replace('\r', ' ');
	}
}
