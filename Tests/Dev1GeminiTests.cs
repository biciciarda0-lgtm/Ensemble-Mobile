using EnsembleRoot.Common.Diagnostics;
using EnsembleRoot.Ui.Mobile;
using Xunit;

namespace EnsembleRoot.Tests;

public class Dev1GeminiTests
{
	[Fact]
	public void PerfTelemetry_DisabledByDefault_IgnoresSamplesAndEvents()
	{
		var rec = new PerfTelemetryRecorder(maxFrames: 16, maxEvents: 8);
		Assert.False(rec.Enabled);
		Assert.False(rec.RecordFrame(16.6));
		rec.RecordPause("bg");
		rec.RecordResume("fg");
		rec.RecordWarning("watchdog", "heartbeat_missed");
		Assert.Equal(0, rec.SampleCount);
		Assert.Equal(0, rec.EventCount);
	}

	[Fact]
	public void PerfTelemetry_BoundedRingBuffer_ComputesPercentilesAndOnePercentLow()
	{
		var rec = new PerfTelemetryRecorder(maxFrames: 100, maxEvents: 4) { Enabled = true };
		for (var i = 0; i < 99; i++)
			Assert.True(rec.RecordFrame(10.0));
		Assert.True(rec.RecordFrame(50.0));

		var summary = rec.GetSummary();
		Assert.Equal(100, summary.SampleCount);
		Assert.Equal(10.0, summary.P50Ms, precision: 3);
		Assert.Equal(10.0, summary.P95Ms, precision: 3);
		Assert.Equal(10.0, summary.P99Ms, precision: 3);
		Assert.Equal(20.0, summary.OnePercentLowFps, precision: 2);

		// Overflow wraps cleanly without growing past capacity
		Assert.True(rec.RecordFrame(12.0));
		Assert.Equal(100, rec.SampleCount);
	}

	[Fact]
	public void PerfTelemetry_PauseExcludesBackgroundFrames_AndFlushClearsEvents()
	{
		var rec = new PerfTelemetryRecorder(maxFrames: 16, maxEvents: 2) { Enabled = true };
		Assert.True(rec.RecordFrame(16.0));

		rec.RecordPause("android_pause", timestampTicks: 1000);
		Assert.True(rec.IsPaused);
		Assert.False(rec.RecordFrame(5000.0, timestampTicks: 2000));
		rec.RecordResume("android_resume", timestampTicks: 3000);
		Assert.False(rec.IsPaused);

		rec.RecordWarning("vulkan", "surface_lost", timestampTicks: 4000);
		Assert.Equal(2, rec.EventCount);

		var summary = rec.GetSummary();
		Assert.Equal(1, summary.SampleCount);
		Assert.Equal(16.0, summary.P99Ms, precision: 3);
		Assert.Equal(1, summary.PauseCount);
		Assert.Equal(1, summary.ResumeCount);
		Assert.Equal(1, summary.WarningCount);

		var batch = rec.FlushReportBatch();
		Assert.Contains("fps_1pct_low=", batch);
		Assert.Contains("kind=vulkan", batch);
		Assert.Equal(0, rec.EventCount);
	}

	[Fact]
	public void PerfTelemetry_RejectsInvalidFramesAndDoesNotRepeatUiCost()
	{
		var rec = new PerfTelemetryRecorder(8, 4) { Enabled = true };
		Assert.False(rec.RecordFrame(double.NaN));
		Assert.False(rec.RecordFrame(0));
		rec.SetMobileUiMs(2);
		rec.SetMobileUiMs(1);
		rec.SetLegacyUiMs(4);
		Assert.True(rec.RecordFrame(10));
		Assert.True(rec.RecordFrame(10));
		Assert.Equal(1.5, rec.GetSummary().AvgMobileUiMs);
		Assert.Equal(2.0, rec.GetSummary().AvgLegacyUiMs);
	}

	[Fact]
	public void PerfTelemetry_LifecycleIsIdempotent_ResetStartsFresh()
	{
		var rec = new PerfTelemetryRecorder(2, 4) { Enabled = true };
		rec.RecordPause();
		rec.RecordPause();
		rec.RecordResume();
		rec.RecordResume();
		Assert.Equal(1, rec.GetSummary().PauseCount);
		Assert.Equal(1, rec.GetSummary().ResumeCount);
		rec.RecordFrame(50);
		rec.RecordFrame(10);
		rec.RecordFrame(20);
		Assert.Equal(2, rec.SampleCount);
		Assert.Equal(20.0, rec.GetSummary().P99Ms);
		rec.Enabled = false;
		rec.Reset();
		rec.Enabled = true;
		Assert.Equal(0, rec.SampleCount);
		Assert.Equal(0, rec.GetSummary().PauseCount);
		Assert.False(rec.IsPaused);
	}

	[Fact]
	public void DynamicDrivingCapabilities_DetectsPartsAndFormatsGears()
	{
		var caps = DynamicDrivingCapabilities.DetectFromAssetIds([222, 210, 206, 200, 205, 201, 20]);
		Assert.True(caps.HasThrottle);
		Assert.True(caps.HasSteering);
		Assert.True(caps.HasBrake);
		Assert.True(caps.HasGearbox);
		Assert.True(caps.HasClutch);
		Assert.True(caps.HasDiffLock);
		Assert.True(caps.HasPiston);
		Assert.True(caps.HasAux);

		Assert.Equal("R", DynamicDrivingCapabilities.FormatGearIndicator(-1, true));
		Assert.Equal("N", DynamicDrivingCapabilities.FormatGearIndicator(0, true));
		Assert.Equal("3", DynamicDrivingCapabilities.FormatGearIndicator(3, false));
	}
}
