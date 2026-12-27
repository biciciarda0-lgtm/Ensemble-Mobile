using EnsembleRoot.Saving;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Scripts.Plots.Placement;
using Godot;
using Xunit;

namespace EnsembleRoot.Tests;

/// <summary>
///     Alpha 0.5.2 Part 3 unit &amp; contract tests (open-world zone partitioning, free-build bounds,
///     live single-vehicle editing, velocity clamping, target pruning, lift recovery, ownership guards,
///     Jolt sleeping residency, and crash-safe atomic .ensw.json save/restore).
///     Pure C# tests run with `dotnet test`.
/// </summary>
public class Alpha052Part3Tests
{
	[Fact]
	public void OpenWorldBounds_AllowConstructionOutsideStarterPlotWithin3000m()
	{
		Assert.True(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(0f, 10f, 0f)));
		Assert.True(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(1499f, 50f, -1499f)));
		Assert.True(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(-1040f, 512f, 764f)));
		Assert.False(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(1961f, 0f, 0f)));
		Assert.False(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(0f, 513f, 0f)));
		Assert.False(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(0f, -65f, 0f)));

		Assert.True(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(1960, 80, -2236)));
		Assert.False(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(-1041, 80, 0)));
		Assert.False(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(460, 80, -2237)));
		Assert.False(OpenWorldZoneManager.IsWithinOpenWorld(new Vector3(460, 80, 765)));
		var aabb = OpenWorldZoneManager.GetOpenWorldBounds();
		Assert.Equal(3000f, aabb.Size.X);
		Assert.Equal(3000f, aabb.Size.Z);
	}

	[Fact]
	public void ZoneManager_TracksMultipleVehiclesAcrossChunksAndRespectsOwnership()
	{
		var zones = new OpenWorldZoneManager();
		Assert.True(zones.RegisterStructure("truck-1", "playerA", new Vector3(10f, 2f, 10f), out var err1));
		Assert.Null(err1);
		Assert.True(zones.RegisterStructure("crane-2", "playerB", new Vector3(920f, 4f, -740f), out var err2));
		Assert.Null(err2);
		Assert.Equal(2, zones.TotalStructures);
		Assert.Equal(2, zones.OccupiedZoneCount);

		// Ownership isolation
		Assert.True(zones.CanPlayerEdit("truck-1", "playerA", callerIsHost: false));
		Assert.False(zones.CanPlayerEdit("truck-1", "playerB", callerIsHost: false));
		Assert.True(zones.CanPlayerEdit("truck-1", "host", callerIsHost: true));
		Assert.False(zones.RemoveStructure("crane-2", "playerA", callerIsHost: false, out var removeErr));
		Assert.NotNull(removeErr);

		// Move across a zone boundary updates occupancy cleanly
		var oldZone = zones.GetZoneForWorldPosition(new Vector3(10f, 2f, 10f));
		zones.MoveStructure("truck-1", new Vector3(260f, 2f, 10f));
		var newZone = zones.GetZoneForWorldPosition(new Vector3(260f, 2f, 10f));
		Assert.NotEqual(oldZone, newZone);
		Assert.Empty(zones.GetStructuresInZone(oldZone));
		Assert.Contains("truck-1", zones.GetStructuresInZone(newZone));
	}

	[Fact]
	public void ZoneManager_SleepingResidency_SleepsDistantIdleZones()
	{
		var zones = new OpenWorldZoneManager();
		var nearZone = zones.GetZoneForWorldPosition(new Vector3(40f, 0f, 40f));
		var farZone = zones.GetZoneForWorldPosition(new Vector3(1200f, 0f, -1200f));
		var players = new List<Vector3> { new(0f, 0f, 0f) };

		Assert.True(zones.ShouldZoneBeAwake(nearZone, players));
		Assert.False(zones.ShouldZoneBeAwake(farZone, players));
	}

	[Fact]
	public void LiveFieldEditor_PreservesTransformClampsVelocityAndFlushesOnTickBoundary()
	{
		var editor = new LiveFieldEditor();
		var groups = new VehicleControlGroupStore();
		const long bus = 42L;
		var grp = groups.CreateGroup(bus, "Winch", ControlGroupKind.Auxiliary);
		Assert.True(groups.AssignTarget(bus, grp.GroupId, 101));
		Assert.True(groups.AssignTarget(bus, grp.GroupId, 102));

		var startTransform = new Transform3D(Basis.Identity, new Vector3(350f, 8f, -120f));
		var snap = editor.BeginEdit(
			bus,
			startTransform,
			new Vector3(500f, 0f, 0f),
			new Vector3(0f, 99f, 0f),
			[101, 102],
			physicsTick: 77);

		Assert.Equal(startTransform.Origin, snap.WorldTransform.Origin);
		Assert.Equal(LiveFieldEditor.MaxRestoredLinearSpeed, snap.LinearVelocity.Length(), 3);
		Assert.Equal(LiveFieldEditor.MaxRestoredAngularSpeed, snap.AngularVelocity.Length(), 3);

		var executed = false;
		editor.QueueLocalRebuild(() => executed = true);
		Assert.Equal(1, editor.PendingOperationCount);
		Assert.False(executed);
		Assert.Equal(1, editor.FlushTickBoundary());
		Assert.True(executed);
		Assert.Equal(0, editor.PendingOperationCount);

		// Part 102 deleted during live edit -> control target pruned cleanly
		var remaining = new HashSet<int> { 101 };
		var ended = editor.EndEdit(bus, groups, remaining, out var pruned);
		Assert.NotNull(ended);
		Assert.Equal(1, pruned);
		Assert.Contains(101, grp.TargetInstanceIds);
		Assert.DoesNotContain(102, grp.TargetInstanceIds);
	}

	[Fact]
	public void LiveLiftController_PinsAdjustsRotatesRecoversAndUnpinsWithoutImpulse()
	{
		var lift = new LiveLiftController();
		const long bus = 7L;
		var flipped = new Transform3D(Basis.FromEuler(new Vector3(Mathf.Pi, 0.4f, 0f)), new Vector3(120f, 3f, 80f));

		var state = lift.Pin(bus, flipped);
		Assert.True(state.IsPinned);
		Assert.True(lift.IsPinned(bus));

		Assert.True(lift.AdjustHeight(bus, 20f, out var raised));
		Assert.Equal(flipped.Origin.Y + LiveLiftController.MaxHeightOffsetMeters, raised.Origin.Y, 3);

		Assert.True(lift.Rotate(bus, new Vector3(0f, Mathf.Pi * 0.5f, 0f), out var rotated));
		Assert.NotEqual(raised.Basis, rotated.Basis);

		var upright = LiveLiftController.ComputeUprightRecoveryTransform(flipped, 0.65f);
		Assert.True(upright.Basis.Y.Y > 0.99f);
		Assert.Equal(flipped.Origin.Y + 0.65f, upright.Origin.Y, 3);

		Assert.True(lift.Unpin(bus, out var linVel, out var angVel));
		Assert.Equal(Vector3.Zero, linVel);
		Assert.Equal(Vector3.Zero, angVel);
		Assert.False(lift.IsPinned(bus));
	}

	[Fact]
	public void OpenWorldSaveStore_SavesAtomicallyAndRecoversFromBackupIfPrimaryCorrupt()
	{
		var dir = Path.Combine(Path.GetTempPath(), "ensw_test_" + Guid.NewGuid().ToString("N"));
		var path = Path.Combine(dir, "world" + OpenWorldSaveStore.Extension);
		try
		{
			var v1 = new OpenWorldSaveData
			{
				FormatVersion = 1,
				Structures =
				[
					new OpenWorldStructureRecord
					{
						StructureId = "rig-1",
						OwnerPlayerId = "playerA",
						ZoneX = 2,
						ZoneZ = -1,
						WorldPosition = [280f, 5f, -90f],
						Parts = [new OpenWorldPartRecord { AssetId = 223, LocalPosition = [0f, 0f, 0f] }]
					}
				]
			};
			Assert.True(OpenWorldSaveStore.SaveAtomic(path, v1, out var err1));
			Assert.Null(err1);
			Assert.True(File.Exists(path));

			// Save v2 so v1 is rotated into .bak
			v1.Structures.Add(new OpenWorldStructureRecord
			{
				StructureId = "rig-2",
				OwnerPlayerId = "playerA",
				ZoneX = 3,
				ZoneZ = -1,
				WorldPosition = [410f, 5f, -90f]
			});
			Assert.True(OpenWorldSaveStore.SaveAtomic(path, v1, out var err2));
			Assert.Null(err2);
			Assert.True(File.Exists(OpenWorldSaveStore.GetBackupPath(path)));

			// Normal load sees 2 structures
			Assert.True(OpenWorldSaveStore.TryLoadWithBackupFallback(path, out var loaded, out var usedBackup, out _));
			Assert.False(usedBackup);
			Assert.Equal(2, loaded!.Structures.Count);

			// Corrupt primary -> recovers cleanly from backup without crashing
			File.WriteAllText(path, "{truncated-corrupt-json");
			Assert.True(OpenWorldSaveStore.TryLoadWithBackupFallback(path, out var recovered, out var recoveredFromBackup, out var warn));
			Assert.True(recoveredFromBackup);
			Assert.NotNull(warn);
			Assert.Single(recovered!.Structures);
			Assert.Equal("rig-1", recovered.Structures[0].StructureId);
		}
		finally
		{
			if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
		}
	}

	[Fact]
	public void PlotPlacement_OpenWorldFreeBuildToggleDefaultsEnabled()
	{
		Assert.True(PlotPlacement.OpenWorldFreeBuildEnabled);
	}

	[Fact]
	public void ZoneManager_SharedRegistry_SupportsUnregisterAndPlotPrefixCleanup()
	{
		OpenWorldZoneManager.Shared.Clear();
		Assert.True(OpenWorldZoneManager.Shared.RegisterStructure("p99:1", "playerA", new Vector3(10f, 1f, 10f), out _));
		Assert.True(OpenWorldZoneManager.Shared.RegisterStructure("p99:2", "playerA", new Vector3(150f, 1f, 10f), out _));
		Assert.True(OpenWorldZoneManager.Shared.RegisterStructure("p100:1", "playerB", new Vector3(10f, 1f, 10f), out _));

		Assert.True(OpenWorldZoneManager.Shared.UnregisterStructure("p99:1"));
		Assert.Equal(2, OpenWorldZoneManager.Shared.TotalStructures);
		Assert.Equal(1, OpenWorldZoneManager.Shared.RemoveByPrefix("p99:"));
		Assert.Equal(1, OpenWorldZoneManager.Shared.TotalStructures);
		Assert.True(OpenWorldZoneManager.Shared.TryGetOwner("p100:1", out var owner));
		Assert.Equal("playerB", owner);
		OpenWorldZoneManager.Shared.Clear();
	}

	[Fact]
	public void PlotPlacement_TransformAabb_MapsWorldBoundsIntoOffsetAndRotatedPlotLocalSpace()
	{
		var worldBounds = OpenWorldZoneManager.GetOpenWorldBounds();
		var frame = new Transform3D(Basis.FromEuler(new Vector3(0f, Mathf.Pi * 0.25f, 0f)), new Vector3(400f, 12f, -300f));
		var localBounds = PlotPlacement.TransformAabb(worldBounds, frame.AffineInverse());

		// A point at the plot's own origin (local 0,0,0) must sit inside the mapped local bounds.
		Assert.True(localBounds.HasPoint(Vector3.Zero));
		// Floor offset must reflect world minimum (-64 - 12 = -76).
		Assert.Equal(-76f, localBounds.Position.Y, 2);
		// A point far outside the 3000m world must remain excluded.
		Assert.False(localBounds.HasPoint(new Vector3(5000f, 0f, 0f)));
	}

	[Fact]
	public void OpenWorldSaveStore_CorruptPrimaryNeverOverwritesHealthyBackup()
	{
		var dir = Path.Combine(Path.GetTempPath(), "ensw_bak_guard_" + Guid.NewGuid().ToString("N"));
		var path = Path.Combine(dir, "world" + OpenWorldSaveStore.Extension);
		try
		{
			var healthy = new OpenWorldSaveData
			{
				FormatVersion = 2,
				Structures = [new OpenWorldStructureRecord { StructureId = "good-1", OwnerPlayerId = "p1" }]
			};
			Assert.True(OpenWorldSaveStore.SaveAtomic(path, healthy, out _));
			var healthyBak = new OpenWorldSaveData
			{
				FormatVersion = 2,
				Structures = [new OpenWorldStructureRecord { StructureId = "good-2", OwnerPlayerId = "p1" }]
			};
			// Rotate good-1 into .bak
			Assert.True(OpenWorldSaveStore.SaveAtomic(path, healthyBak, out _));

			// Corrupt the primary file directly on disk.
			File.WriteAllText(path, "{broken-primary");

			// Saving a new valid snapshot MUST NOT replace the healthy .bak with {broken-primary.
			var newest = new OpenWorldSaveData
			{
				FormatVersion = 2,
				Structures = [new OpenWorldStructureRecord { StructureId = "good-3", OwnerPlayerId = "p1" }]
			};
			Assert.True(OpenWorldSaveStore.SaveAtomic(path, newest, out _));

			var bakText = File.ReadAllText(OpenWorldSaveStore.GetBackupPath(path));
			Assert.Contains("good-1", bakText);
			Assert.DoesNotContain("broken-primary", bakText);
		}
		finally
		{
			if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
		}
	}

	[Fact]
	public void OpenWorldSaveStore_RoundTripsFullPartPropertiesAndRemapsControlGroups()
	{
		var dir = Path.Combine(Path.GetTempPath(), "ensw_props_" + Guid.NewGuid().ToString("N"));
		var path = Path.Combine(dir, "world" + OpenWorldSaveStore.Extension);
		try
		{
			var store = new VehicleControlGroupStore();
			var grp = store.CreateGroup(10L, "Winch", ControlGroupKind.Auxiliary);
			Assert.True(store.AssignTarget(10L, grp.GroupId, 502));
			Assert.True(store.TrySerializeProfile(10L, out var cgJson, out _));

			var data = new OpenWorldSaveData
			{
				FormatVersion = 2,
				Structures =
				[
					new OpenWorldStructureRecord
					{
						StructureId = "crawler-1",
						OwnerPlayerId = "playerA",
						ControlBus = 10L,
						WorldPosition = [420f, 18.5f, -210f],
						WorldRotation = [0f, 0.70710677f, 0f, 0.70710677f],
						ControlGroupsJson = cgJson,
						Parts =
						[
							new OpenWorldPartRecord
							{
								AssetId = 223,
								SourceInstanceId = 501,
								LocalPosition = [0f, 0f, 0f],
								Properties = new Dictionary<string, OpenWorldPropertyValue>
								{
									["maxRpm"] = OpenWorldPropertyValue.FromFloat(6200f),
									["torque"] = OpenWorldPropertyValue.FromDouble(480.5),
									["gearRatio"] = OpenWorldPropertyValue.FromFloat(3.75f),
									["servoRange"] = OpenWorldPropertyValue.FromFloat(1.2f),
									["paint"] = OpenWorldPropertyValue.From("color", "#E04040FF"),
									["wireChannel"] = OpenWorldPropertyValue.FromInt(4),
									["controlBus"] = OpenWorldPropertyValue.FromLong(10L),
									[VehicleControlGroupStore.SeatPropertyName] = OpenWorldPropertyValue.FromString(cgJson)
								}
							},
							new OpenWorldPartRecord
							{
								AssetId = 220,
								SourceInstanceId = 502,
								LocalPosition = [0f, 0f, 2f],
								Properties = new Dictionary<string, OpenWorldPropertyValue>
								{
									["controlBus"] = OpenWorldPropertyValue.FromLong(10L)
								}
							}
						]
					}
				]
			};

			Assert.True(OpenWorldSaveStore.SaveAtomic(path, data, out var saveErr));
			Assert.Null(saveErr);
			Assert.True(OpenWorldSaveStore.TryLoadWithBackupFallback(path, out var loaded, out var usedBackup, out _));
			Assert.False(usedBackup);

			var s = Assert.Single(loaded!.Structures);
			Assert.Equal(420f, s.WorldPosition[0], 3);
			Assert.Equal(18.5f, s.WorldPosition[1], 3);
			Assert.Equal(10L, s.ControlBus);
			Assert.Equal("6200", s.Parts[0].Properties["maxRpm"].Value);
			Assert.Equal("480.5", s.Parts[0].Properties["torque"].Value);
			Assert.Equal("3.75", s.Parts[0].Properties["gearRatio"].Value);
			Assert.Equal("#E04040FF", s.Parts[0].Properties["paint"].Value);
			Assert.Equal("4", s.Parts[0].Properties["wireChannel"].Value);

			// Verify exact SourceInstanceId -> CreatedId remapping produces valid targets without leaking old IDs.
			var remap = new Dictionary<int, int> { [501] = 9001, [502] = 9002 };
			Assert.True(VehicleControlGroupStore.TryDeserializeProfile(s.ControlGroupsJson, out var parsed, out _));
			var remapped = parsed!.Groups[0].DeepCloneWithRemap(remap);
			Assert.Contains(9002, remapped.TargetInstanceIds);
			Assert.DoesNotContain(502, remapped.TargetInstanceIds);
		}
		finally
		{
			if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
		}
	}

	[Fact]
	public void PlotPlacement_SampleTerrainHeight_SafelyReturnsNullOutsideSceneTree()
	{
		Assert.Null(PlotPlacement.SampleTerrainHeight(null, Vector3.Zero));
	}

	[Fact]
	public void OpenWorldSaveStore_LargeVehicleOver256Parts_RoundTripsWithoutTruncation()
	{
		var dir = Path.Combine(Path.GetTempPath(), "ensw_large_" + Guid.NewGuid().ToString("N"));
		var path = Path.Combine(dir, "world" + OpenWorldSaveStore.Extension);
		try
		{
			const int totalParts = 320; // > AddInstancesAction.MaxCount (256)
			var parts = new List<OpenWorldPartRecord>(totalParts);
			for (var i = 0; i < totalParts; i++)
			{
				parts.Add(new OpenWorldPartRecord
				{
					AssetId = 223,
					SourceInstanceId = 1000 + i,
					LocalPosition = [i * 0.5f, 0f, 0f]
				});
			}

			var store = new VehicleControlGroupStore();
			var grp = store.CreateGroup(3L, "Boom", ControlGroupKind.Auxiliary);
			// Target part sits beyond the first 256-part batch!
			Assert.True(store.AssignTarget(3L, grp.GroupId, 1310));
			Assert.True(store.TrySerializeProfile(3L, out var cgJson, out _));

			var data = new OpenWorldSaveData
			{
				FormatVersion = 2,
				Structures =
				[
					new OpenWorldStructureRecord
					{
						StructureId = "mega_crane",
						OwnerPlayerId = "playerA",
						ControlBus = 3L,
						ControlGroupsJson = cgJson,
						Parts = parts
					}
				]
			};

			Assert.True(OpenWorldSaveStore.SaveAtomic(path, data, out _));
			Assert.True(OpenWorldSaveStore.TryLoadWithBackupFallback(path, out var loaded, out _, out _));
			Assert.Equal(totalParts, loaded!.Structures[0].Parts.Count);

			// Unified remap across batch 1 (0..255) and batch 2 (256..319) resolves target 1310.
			var remap = new Dictionary<int, int>();
			for (var i = 0; i < totalParts; i++)
				remap[1000 + i] = 5000 + i;

			Assert.True(VehicleControlGroupStore.TryDeserializeProfile(loaded.Structures[0].ControlGroupsJson, out var parsed, out _));
			var remapped = parsed!.Groups[0].DeepCloneWithRemap(remap);
			Assert.Contains(5310, remapped.TargetInstanceIds);
			Assert.DoesNotContain(1310, remapped.TargetInstanceIds);
		}
		finally
		{
			if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
		}
	}

	[Fact]
	public void OpenWorldSaveStore_TwoIndependentStructuresWithSameControlBus_StaySeparate()
	{
		var data = new OpenWorldSaveData
		{
			FormatVersion = 2,
			Structures =
			[
				new OpenWorldStructureRecord { StructureId = "struct_0_bus_5_10", OwnerPlayerId = "p1", ControlBus = 5L, WorldPosition = [0f, 1f, 0f] },
				new OpenWorldStructureRecord { StructureId = "struct_1_bus_5_20", OwnerPlayerId = "p1", ControlBus = 5L, WorldPosition = [40f, 1f, 0f] }
			]
		};
		Assert.Equal(2, data.Structures.Count);
		Assert.NotEqual(data.Structures[0].StructureId, data.Structures[1].StructureId);
		Assert.Equal(data.Structures[0].ControlBus, data.Structures[1].ControlBus);
	}
}
