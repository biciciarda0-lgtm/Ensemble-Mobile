using EnsembleRoot.Common.Diagnostics;
using EnsembleRoot.Ui.Mobile;
using Xunit;

namespace EnsembleRoot.Tests;

public sealed class Dev52Tests
{
	private static string RepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir != null && !File.Exists(Path.Combine(dir.FullName, "EnsembleGame.csproj")))
			dir = dir.Parent;
		Assert.NotNull(dir);
		return dir!.FullName;
	}

	[Fact]
	public void ChatRateLimiter_EnforcesWindowAndCleansUpRemovedPlayers()
	{
		var limiter = new ChatRateLimiter(maxMessages: 2, windowSeconds: 3.0);

		Assert.True(limiter.Allow("p1", 10.0));
		Assert.True(limiter.Allow("p1", 11.0));
		Assert.False(limiter.Allow("p1", 12.0));
		Assert.True(limiter.Allow("p2", 12.0));

		// Window expires after 3.0 s
		Assert.True(limiter.Allow("p1", 13.5));

		// Removing a disconnected player resets their rate-limit state immediately
		limiter.Remove("p1");
		Assert.True(limiter.Allow("p1", 13.6));
		Assert.True(limiter.Allow("p1", 13.7));
		Assert.False(limiter.Allow("p1", 13.8));
	}

	[Fact]
	public void MobileChatHistory_TracksUnreadAndBoundsCapacity()
	{
		var history = new MobileChatHistory(capacity: 3);
		Assert.Equal(0, history.UnreadCount);

		history.Add(new MobileChatEntry("p1", "Ali", MobileChatHistory.FormatJoinMessage("Ali", true), DateTime.UtcNow, true), panelOpen: false);
		history.Add(new MobileChatEntry("p2", "Veli", "Merhaba", DateTime.UtcNow, false), panelOpen: false);
		Assert.Equal(1, history.UnreadCount); // system join messages do not increment unread

		history.MarkAllRead();
		Assert.Equal(0, history.UnreadCount);

		history.Add(new MobileChatEntry("p1", "Ali", MobileChatHistory.FormatLeaveMessage("Ali", false), DateTime.UtcNow, true), panelOpen: true);
		history.Add(new MobileChatEntry("p3", "Ayşe", "Test", DateTime.UtcNow, false), panelOpen: true);
		Assert.Equal(3, history.Entries.Count);
		Assert.Equal(0, history.UnreadCount);
		Assert.Equal("Merhaba", history.Entries.First().Text);
	}

	[Fact]
	public void MobileChatSanitizer_StripsBbCodeAndPreservesTurkish()
	{
		var cleaned = MobileChatSanitizer.SanitizeMessage("[color=red]Şampiyon araç hazır![/color]");
		Assert.Equal("Şampiyon araç hazır!", cleaned);
		Assert.True(MobileChatSanitizer.IsValidMessage(cleaned));
	}

	[Fact]
	public void PerfTelemetryRecorder_RecordsFramesAndComputesSummary()
	{
		var rec = new PerfTelemetryRecorder();
		rec.Enabled = true;
		rec.RecordFrame(16.0);
		rec.RecordFrame(35.0);
		rec.RecordFrame(55.0);
		var summary = rec.GetSummary();
		rec.Enabled = false;
		rec.Reset();

		Assert.Equal(3, summary.SampleCount);
		Assert.True(summary.P95Ms >= 35.0);
		Assert.True(summary.P99Ms >= 50.0);
	}

	[Fact]
	public void WorldData_InitializesRoadCacheUnderMutexBeforePublishingFlag()
	{
		var src = File.ReadAllText(Path.Combine(RepoRoot(), "scenes", "world", "world_data.gd"));
		var ensureIdx = src.IndexOf("static func ensure_roads()", StringComparison.Ordinal);
		Assert.True(ensureIdx >= 0);

		var lockIdx = src.IndexOf("_roads_mutex.lock()", ensureIdx, StringComparison.Ordinal);
		var readIdx = src.IndexOf("if _roads_built:", ensureIdx, StringComparison.Ordinal);
		var rebuildIdx = src.IndexOf("_rebuild_road_accel_cache()", ensureIdx, StringComparison.Ordinal);
		var publishIdx = src.IndexOf("_roads_built = true", rebuildIdx, StringComparison.Ordinal);
		var unlockIdx = src.IndexOf("_roads_mutex.unlock()", publishIdx, StringComparison.Ordinal);

		Assert.True(lockIdx > ensureIdx && readIdx > lockIdx && rebuildIdx > readIdx && publishIdx > rebuildIdx && unlockIdx > publishIdx,
			"All _roads_built reads and writes must be guarded inside _roads_mutex for ARM64 acquire/release safety.");
		Assert.Contains("_seg_a := PackedVector2Array()", src, StringComparison.Ordinal);
		Assert.Contains("_seg_ab := PackedVector2Array()", src, StringComparison.Ordinal);
	}

	[Fact]
	public void OpenWorldAndLifecycleInvariantsRemainIntact()
	{
		var root = RepoRoot();
		var ow = File.ReadAllText(Path.Combine(root, "scenes", "world", "open_world.gd"));
		Assert.Contains("WorldData.ensure_roads()", ow, StringComparison.Ordinal);
		Assert.Contains("const PHYS_TILE_SIZE := 50.0", ow, StringComparison.Ordinal);
		Assert.Contains("const PHYS_SAMPLES := 51", ow, StringComparison.Ordinal);
		Assert.Contains("heights.resize(PHYS_SAMPLES * PHYS_SAMPLES)", ow, StringComparison.Ordinal);
		Assert.Contains("_ground.add_child(col)", ow, StringComparison.Ordinal);
		Assert.Contains("_ground.remove_child(old)", ow, StringComparison.Ordinal);
		Assert.Contains("shape.map_data=data.heights", ow, StringComparison.Ordinal);

		var proj = File.ReadAllText(Path.Combine(root, "project.godot"));
		Assert.Contains("common/physics_ticks_per_second=120", proj, StringComparison.Ordinal);

		var thumbs = File.ReadAllText(Path.Combine(root, "Ui", "Impl", "Mobile", "PartThumbnailCache.cs"));
		Assert.Contains("SetSuspended", thumbs, StringComparison.Ordinal);
		Assert.Contains("using var image =", thumbs, StringComparison.Ordinal);

		var wd = File.ReadAllText(Path.Combine(root, "Scripts", "Watchdog", "Watchdog.cs"));
		Assert.Contains("TimeoutMissCount = 20", wd, StringComparison.Ordinal);
	}
}
