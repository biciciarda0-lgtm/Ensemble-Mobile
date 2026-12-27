using System.Diagnostics;
using EnsembleRoot.Common.Diagnostics;
using Xunit;

namespace EnsembleRoot.Tests;

public class Dev51Tests
{
	[Fact]
	public void SlowFramesUseLastTenSecondsAndKeepWorstContext()
	{
		var recorder = new PerfTelemetryRecorder(8, 4) { Enabled = true };
		var end = Stopwatch.Frequency * 20;
		recorder.RecordFrame(200, end - Stopwatch.Frequency * 10);
		recorder.SetMobileUiMs(7);
		recorder.RecordFrame(51, end - 2);
		recorder.RecordFrame(34, end - 1);
		recorder.RecordFrame(16, end);
		var report = recorder.FlushReportBatch();
		Assert.Contains("slow33_10s=2 slow50_10s=1", report);
		Assert.Contains("worst_ms=51.00", report);
		Assert.Contains("worst_mobile_ms=7.00", report);
	}

	[Fact]
	public void PauseAndOverwrittenSamplesDoNotCountAsStalls()
	{
		var recorder = new PerfTelemetryRecorder(2, 4) { Enabled = true };
		recorder.RecordFrame(150);
		recorder.RecordPause();
		Assert.False(recorder.RecordFrame(900));
		recorder.RecordResume();
		recorder.RecordFrame(16);
		recorder.RecordFrame(17);
		Assert.Contains("slow33_10s=0 slow50_10s=0", recorder.FlushReportBatch());
	}
}
