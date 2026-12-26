using EnsembleRoot.Common.Input;
using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.GdCore.Plots;
using EnsembleRoot.GdCore.Utils;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Saving;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Scripts.Plots.Placement;
using EnsembleRoot.Sessions;
using EnsembleRoot.Sessions.Api;
using EnsembleRoot.Sessions.Actions;
using EnsembleRoot.Tooling.Tools;
using Godot;
using Serilog;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private HBoxContainer? _workshopBar;
	private Label? _workshopStatus;
	private MeshInstance3D? _workshopLines;
	private ImmediateMesh? _workshopMesh;
	private int[] _liftIds = [];
	private string _workshopMode = "";
	private bool _selectWorkshopRequested;
	private int _wireChannel;
	private double _saveTimer, _wireTimer;
	private bool _saving, _loading, _starterOffered;
	private GdPlot? _workshopPlot;

	private bool CanEditWorkshop => GSessionManager.IsActive && IsPlotOwner is true && IsLocalPlotSpawned is false && LocalPlot is not null;
	private bool CanRemote => GSessionManager.IsActive && IsPlotOwner is true && IsLocalPlotSpawned is true &&
		PlayerManager.Instance?.LocalHandle is { } local && ToolCommon.LocalHandle?.GetController() == local;

	private void BuildWorkshop(Control parent)
	{
		_workshopBar = new HBoxContainer { Visible = false, Name = "WorkshopTools" };
		_workshopBar.AddThemeConstantOverride("separation", 8);
		Pin(parent, _workshopBar, 160, 206);
		_workshopStatus = new Label { Text = "", VerticalAlignment = VerticalAlignment.Center };
		_workshopStatus.AddThemeColorOverride("font_color", Colors.Gold);
		_workshopBar.AddChild(_workshopStatus);
		WorldMenuHooks.SaveWorldHandler = () => _ = SaveWorkshopAsync(false);
		WorldMenuHooks.SpawnTestVehicleHandler = SpawnTestVehicle;
		WorldMenuHooks.ResetTestVehicleHandler = ResetTestVehicle;
	}

	private void WorkshopMessage(string message)
	{
		if (_workshopStatus is not null) _workshopStatus.Text = message;
		Log.Information("Workshop: {Message}", message);
	}

	private void SetWorkshopMode(string mode)
	{
		if (_workshopBar is null) return;
		_workshopMode = mode;
		_liftIds = [];
		_selectWorkshopRequested = false;
		ClearWorkshopLines();
		foreach (var child in _workshopBar.GetChildren())
			if (child != _workshopStatus) { _workshopBar.RemoveChild(child); child.QueueFree(); }
		_workshopBar.Visible = mode.Length != 0;
		if (mode.Length == 0) return;
		void Button(string label, Action action)
		{
			var b = MakeButton(label, 70, 46, mode == "lift" ? new Color(.56f,.39f,.06f,.96f) : ButtonBg);
			b.Pressed += action;
			_workshopBar.AddChild(b);
		}
		Button(L("Seç", "Select"), () => _selectWorkshopRequested = true);
		if (mode == "lift")
		{
			Button("↑", () => MoveLift(Vector3.Up, 0));
			Button("↓", () => MoveLift(Vector3.Down, 0));
			Button("↶", () => MoveLift(Vector3.Zero, 1));
			Button("↔", () => MoveLift(Vector3.Right, 0));
			Button("←", () => MoveLift(Vector3.Left, 0));
			Button("Z+", () => MoveLift(Vector3.Back, 0));
			Button("Z−", () => MoveLift(Vector3.Forward, 0));
			WorkshopMessage(L("Yapıya nişan al", "Aim at structure"));
		}
		else
		{
			Button("W/S", () => SetWireChannel(0));
			Button("A/D", () => SetWireChannel(1));
			Button("T/G", () => SetWireChannel(2));
			Button("R/F", () => SetWireChannel(3));
			WorkshopMessage(L("Kanal seç, parçaya nişan al", "Choose channel, aim at part"));
		}
		Button("×", () => SetWorkshopMode(""));
	}

	private void SetWireChannel(int channel)
	{
		_wireChannel = channel;
		WorkshopMessage(L("Kanal ", "Channel ") + (channel + 1));
	}

	private static (Key Forward, Key Reverse) ChannelKeys(int channel) => channel switch
	{
		1 => (Key.A, Key.D), 2 => (Key.T, Key.G), 3 => (Key.R, Key.F), _ => (Key.W, Key.S)
	};

	private void WorkshopPhysics()
	{
		if (!_selectWorkshopRequested) return;
		_selectWorkshopRequested = false;
		if (!CanEditWorkshop || LocalPlot is not { } plot || ToolCommon.LocalHandle is not { } handle) return;
		var hit = ToolCommon.CastCursorRay(GetViewport());
		var asset = ToolCommon.FindInHierarchy<AssetHandle>(hit?.Collider);
		if (asset is null || !ToolCommon.IsHandleLocal(asset) || asset.IsQueuedForDeletion()) return;
		if (_workshopMode == "wire")
		{
			var instance = asset.Instance;
			var f = instance.Properties.Source.All.ContainsKey("forwardKey") ? "forwardKey" : "extendKey";
			var r = f == "forwardKey" ? "reverseKey" : "retractKey";
			if (!instance.Properties.Source.All.ContainsKey(f) || !instance.Properties.Source.All.ContainsKey(r))
			{
				WorkshopMessage(L("Bu parça kumanda desteklemiyor", "No control bindings on this part"));
				return;
			}
			var keys = ChannelKeys(_wireChannel);
			GToolManager.UndoRedo.SetProperties([(instance, new Dictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>
			{
				[f] = ((Variant)(long)keys.Forward).FromGodot(),
				[r] = ((Variant)(long)keys.Reverse).FromGodot()
			})]);
			WorkshopMessage(L("Bağlandı", "Connected"));
			return;
		}
		if (_workshopMode != "lift") return;
		var seen = new HashSet<int> { asset.InstanceId };
		var queue = new Queue<int>(); queue.Enqueue(asset.InstanceId);
		var candidates = new List<int>();
		while (queue.TryDequeue(out var id))
		{
			if (!handle.InstanceBoxes.TryGet(id, out var box)) continue;
			handle.InstanceBoxes.Query(box with { Extents = box.Extents + Vector3.One * .005f }, candidates);
			foreach (var other in candidates)
				if (!seen.Contains(other) && handle.InstanceBoxes.TryGet(other, out var next) && box.Abuts(next))
				{
					seen.Add(other); queue.Enqueue(other);
					if (seen.Count > MoveStructureAction.MaxCount)
					{
						_liftIds = [];
						WorkshopMessage(L("Yapı çok büyük (128 sınır)", "Structure too large (128 limit)"));
						return;
					}
				}
		}
		_liftIds = [asset.InstanceId, .. seen.Where(id => id != asset.InstanceId).Order()];
		WorkshopMessage(L("Seçilen: ", "Selected: ") + _liftIds.Length);
	}

	private void MoveLift(Vector3 delta, int turns)
	{
		if (!CanEditWorkshop || LocalPlot is not { } plot || _liftIds.Length == 0) return;
		var list = _liftIds.Select(plot.Instances.GetInstance).OfType<GdInstance>().Select(InstanceReference.From).ToArray();
		if (list.Length != _liftIds.Length) { _liftIds = []; return; }
		var action = new MoveStructureAction(list, delta, turns);
		// Undo uses the exact IDs and new transforms, not a new ray selection.
		var moved = list.Select(item =>
		{
			var (pos, rot) = MoveStructureAction.Destination(item, list[0].Position, delta, turns);
			return item with { Position = pos, Rotation = rot };
		}).ToArray();
		GToolManager.UndoRedo.Do(() => action.Submit(), () => new MoveStructureAction(moved, -delta, -turns).Submit());
	}

	private void ClearWorkshopLines()
	{
		if (_workshopLines is not null && IsInstanceValid(_workshopLines)) _workshopLines.QueueFree();
		_workshopLines = null; _workshopMesh = null;
	}

	private void UpdateWorkshopLines()
	{
		if (!CanEditWorkshop || _workshopMode.Length == 0 || LocalPlot is not { } plot || ToolCommon.LocalHandle is not { } handle)
		{ ClearWorkshopLines(); return; }
		if (_workshopLines is null)
		{
			_workshopMesh = new ImmediateMesh();
			_workshopLines = new MeshInstance3D { Mesh = _workshopMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true } };
			AddChild(_workshopLines);
		}
		var mesh = _workshopMesh!;
		mesh.ClearSurfaces();
		var lines = new List<(Vector3 A, Vector3 B, Color Color)>();
		if (_workshopMode == "lift")
		{
			foreach (var id in _liftIds)
			{
				if (!handle.InstanceBoxes.TryGet(id, out var box)) continue;
				var b = box.Envelope; var c = box.Center;
				for (var i = 0; i < 8; i++)
				{
					Vector3 Corner(int n) => handle.OriginTransform * (c + new Vector3((n & 1) == 0 ? -b.X : b.X, (n & 2) == 0 ? -b.Y : b.Y, (n & 4) == 0 ? -b.Z : b.Z));
					for (var k = 0; k < 3; k++) if ((i & (1 << k)) == 0) lines.Add((Corner(i), Corner(i | (1 << k)), Colors.Gold));
				}
			}
		}
		else
		{
			var anchor = handle.OriginTransform.Origin + Vector3.Up * 2;
			var count = 0;
			foreach (var inst in plot.Instances.GetAll())
			{
				var f = inst.Properties.Source.All.ContainsKey("forwardKey") ? "forwardKey" : "extendKey";
				if (!inst.Properties.Source.All.ContainsKey(f)) continue;
				var key = (Key)inst.Properties.GetValue(f).AsInt64();
				var channel = Enumerable.Range(0, 4).FirstOrDefault(i => ChannelKeys(i).Forward == key, -1);
				if (channel < 0) continue;
				var color = new[] { Colors.Orange, Colors.Cyan, Colors.LimeGreen, Colors.Magenta }[channel];
				var end = handle.GridToWorld(inst.Position, inst.Rotation).Origin;
				lines.Add((anchor + Vector3.Up * (channel * .25f), end, color));
				if (++count >= 128) break;
			}
		}
		if (lines.Count == 0) return;
		mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
		foreach (var (a,b,color) in lines) { mesh.SurfaceSetColor(color); mesh.SurfaceAddVertex(a); mesh.SurfaceAddVertex(b); }
		mesh.SurfaceEnd();
	}

	private void WorkshopTick(double delta)
	{
		if (!ReferenceEquals(_workshopPlot, LocalPlot))
		{
			_workshopPlot = LocalPlot;
			SetWorkshopMode("");
			TouchInput.RemoteActive = false;
		}
		if (!_starterOffered && CanEditWorkshop && GSessionManager.Mode is SessionMode.SinglePlayer && LocalPlot is { } starter)
		{
			_starterOffered = true;
			if (starter.Instances.Count == 0 && !File.Exists(WorkshopSavePath(starter.Id, false)) &&
			    !File.Exists(WorkshopSavePath(starter.Id, true)))
				SpawnTestVehicle();
		}
		if (!CanEditWorkshop && _workshopMode.Length > 0) SetWorkshopMode("");
		if (!CanRemote || IsLocalPlayerSeated()) TouchInput.RemoteActive = false;
		_wireTimer += delta;
		if (_wireTimer >= .2) { _wireTimer = 0; UpdateWorkshopLines(); }
		_saveTimer += delta;
		if (_saveTimer >= 30) { _saveTimer = 0; if (IsPlotOwner is true && LocalPlot is { Instances.Count: > 0 }) _ = SaveWorkshopAsync(true); }
	}

	private static string WorkshopSavePath(int plotId, bool automatic) =>
		ProjectSettings.GlobalizePath($"user://workshop/{plotId}-{(automatic ? "auto" : "manual")}.ensb");

	private async Task SaveWorkshopAsync(bool automatic)
	{
		if (_saving || !GSessionManager.IsActive || IsPlotOwner is not true || LocalPlot is not { } plot) return;
		_saving = true;
		try
		{
			await CreationSaves.SaveAsync(plot, WorkshopSavePath(plot.Id, automatic), SaveOptions.Optimal(plot.Instances.Count), null, CancellationToken.None).ConfigureAwait(true);
			if (!automatic) WorkshopMessage(L("Yapı kaydedildi", "Build saved"));
		}
		catch (Exception ex) { Log.Warning(ex, "Workshop save failed"); WorkshopMessage(L("Kayıt başarısız", "Save failed")); }
		finally { _saving = false; }
	}

	private async Task LoadWorkshopAsync()
	{
		if (_loading || !CanEditWorkshop || LocalPlot is not { Instances.Count: 0 } plot) return;
		var path = WorkshopSavePath(plot.Id, false);
		if (!File.Exists(path)) path = WorkshopSavePath(plot.Id, true);
		if (!File.Exists(path)) { WorkshopMessage(L("Kayıt bulunamadı", "No saved build")); return; }
		_loading = true;
		try
		{
			var save = await CreationSaves.LoadAsync(path, null, CancellationToken.None).ConfigureAwait(true);
			if (!CanEditWorkshop || !ReferenceEquals(plot, LocalPlot) || plot.Instances.Count != 0) return;
			var specs = save.Instances.Where(x => GAssets.GetAsset(x.AssetId) is not null)
				.Select(x => new InstanceSpec(x.AssetId, x.Position.ToGodot(), x.Rotation.ToGodot(),
					x.Properties is null ? new Godot.Collections.Dictionary() : Converter.ToGodotProperties(x.Properties))).ToArray();
			foreach (var chunk in specs.Chunk(AddInstancesAction.MaxCount)) new AddInstancesAction(chunk).Submit();
		}
		catch (Exception ex) { Log.Warning(ex, "Workshop load failed"); }
		finally { _loading = false; }
	}

	private void SpawnTestVehicle()
	{
		if (!CanEditWorkshop || LocalPlot is not { } plot || ToolCommon.LocalHandle is not { } handle) return;
		// Find vacant space, never clear existing creations.
		var center = handle.WorldToGrid(handle.BoundaryTransform.Origin);
		if (PlayerManager.Instance?.LocalHandle is { } player)
		{
			var near = handle.WorldToGrid(player.Body.GlobalPosition);
			var bounds = PlotPlacement.GetBounds(handle);
			if (bounds.HasPoint(new Vector3(near.X * GridToWorldScale, bounds.Position.Y + .01f, near.Z * GridToWorldScale))) center = near;
		}
		var floor = PlotPlacement.GetBounds(handle).Position.Y / GridToWorldScale;
		foreach (var i in Enumerable.Range(0, 25).OrderBy(i => Math.Abs(i % 5 - 2) + Math.Abs(i / 5 - 2)))
		{
			var origin = new Vector3(MathF.Round(center.X) + (i % 5 - 2) * 11, floor, MathF.Round(center.Z) + (i / 5 - 2) * 9);
			var specs = TestVehicleBlueprint.Create(origin);
			if (plot.Instances.MaxCount >= 0 && plot.Instances.Count + specs.Count > plot.Instances.MaxCount) return;
			if (specs.Any(s => GAssets.GetAsset(s.AssetId) is null || PlotPlacement.Evaluate(handle, s.AssetId, s.Position, s.Rotation) != PlacementState.Valid)) continue;
			var boxes = specs.Select(s => PlotPlacement.GetBox(s.AssetId, s.Position, s.Rotation)).ToArray();
			if (boxes.SelectMany((a, index) => boxes.Skip(index + 1).Select(a.Overlaps)).Any(static x => x)) continue;
			new AddInstancesAction(specs).Submit();
			WorkshopMessage(L("Test aracı eklendi", "Test vehicle added"));
			return;
		}
		WorkshopMessage(L("Araç için boş alan yok", "No free space for vehicle"));
	}

	private void ResetTestVehicle()
	{
		if (IsPlotOwner is true && IsLocalPlotSpawned is true)
			new SetPlotSpawnedAction(false).Submit(); // Existing simulator despawn restores the build pose.
	}

	private void ToggleRemote()
	{
		if (!CanRemote || IsLocalPlayerSeated()) return;
		TouchInput.RemoteActive = !TouchInput.RemoteActive;
		SetWorkshopMode("");
		UpdateDriveMode();
	}
}
