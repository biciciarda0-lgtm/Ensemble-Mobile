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
	private long _wireSource;
	private Vector3? _regionCornerA;
	private Vector3? _regionCornerB;
	private BatchRegionResult? _regionResult;
	private BatchRegionAction _regionAction = BatchRegionAction.Delete;
	private string _regionColorHex = "408BE5";
	public static IReadOnlyList<string> BulkPaintPalette { get; } =
		["FFFFFF", "3A424E", "E04040", "F28C28", "F5C838", "34C759", "408BE5", "9B59B6"];
	private Label? _targetTag;
	private static long Bus(GdInstance part) => part.Properties.Source.All.ContainsKey("controlBus")
		? part.Properties.GetValue("controlBus").AsInt64() : 0;
	private double _saveTimer, _wireTimer;
	private bool _saving, _loading, _starterOffered;
	private GdPlot? _workshopPlot;

	private bool CanEditWorkshop => GSessionManager.IsActive && IsPlotOwner is true && IsLocalPlotSpawned is false && LocalPlot is not null;
	private bool CanRemote => GSessionManager.IsActive && IsPlotOwner is true && IsLocalPlotSpawned is true &&
		PlayerManager.Instance?.LocalHandle is { Seat: null } && ToolCommon.LocalHandle?.Creation is { Drives.Count: > 0 };

	private void BuildWorkshop(Control parent)
	{
		_workshopBar = new HBoxContainer { Visible = false, Name = "WorkshopTools" };
		_workshopBar.AddThemeConstantOverride("separation", 8);
		Pin(parent, _workshopBar, 24, 116);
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
		RefreshHudModeVisibility();
		_wireSource = 0;
		_liftIds = [];
		_selectWorkshopRequested = false;
		_regionCornerA = _regionCornerB = null;
		_regionResult = null;
		ClearWorkshopLines();
		foreach (var child in _workshopBar.GetChildren())
			if (child != _workshopStatus) { _workshopBar.RemoveChild(child); child.QueueFree(); }
		_workshopBar.Visible = mode.Length != 0;
		if (mode.Length == 0) return;
		void Button(string label, Action action)
		{
			var b = MakeButton(label, 78, 66, mode == "lift" ? new Color(.56f,.39f,.06f,.96f) : ButtonBg);
			b.Pressed += action;
			_workshopBar.AddChild(b);
		}
		Button(L("Seç", "Select"), () => _selectWorkshopRequested = true);
		if (mode == "lift")
		{
			Button("↑", () => MoveLift(Vector3.Up, 0));
			Button("↓", () => MoveLift(Vector3.Down, 0));
			Button("←X", () => MoveLift(Vector3.Left, 0));
			Button("X→", () => MoveLift(Vector3.Right, 0));
			Button("↶90°", () => MoveLift(Vector3.Zero, 1));
			Button("↷90°", () => MoveLift(Vector3.Zero, -1));
			Button(L("Kopya", "Copy"), () => WorkshopMessage(PasteVehicle(SelectedParts()) ? L("Kopyalandı", "Copied") : L("Alan yok", "No space")));
			Button(L("Kaydet", "Save"), Templates);
			WorkshopMessage(L("Kaldırıcı: yapıya nişan al ve Seç", "Lift: aim at structure & tap Select"));
		}
		else if (mode == "region")
		{
			Button(L("Sil", "Del"), () => { _regionAction = BatchRegionAction.Delete; WorkshopMessage(L("Mod: Toplu Sil", "Mode: Bulk Delete")); });
			Button(L("Boya", "Paint"), () => { _regionAction = BatchRegionAction.Paint; WorkshopMessage(L($"Mod: Toplu Boya (#{_regionColorHex})", $"Mode: Bulk Paint (#{_regionColorHex})")); });
			foreach (var hex in BulkPaintPalette)
			{
				var capturedHex = hex;
				var swatch = MakeButton("", 42, 42, Color.FromHtml("#" + capturedHex));
				swatch.TooltipText = "#" + capturedHex;
				swatch.Pressed += () =>
				{
					_regionColorHex = capturedHex;
					_regionAction = BatchRegionAction.Paint;
					WorkshopMessage(L($"Boya rengi: #{capturedHex}", $"Paint color: #{capturedHex}"));
				};
				_workshopBar.AddChild(swatch);
			}
			Button(L("Kopya", "Copy"), () => { _regionAction = BatchRegionAction.Copy; WorkshopMessage(L("Mod: Toplu Kopya", "Mode: Bulk Copy")); });
			Button(L("Onayla", "Apply"), ApplyRegionSelection);
			Button(L("Sıfırla", "Reset"), () => { _regionCornerA = _regionCornerB = null; _regionResult = null; WorkshopMessage(L("1. köşeyi seç", "Pick corner 1")); });
			WorkshopMessage(L("Alan Seç: 1. köşeye nişan al → Seç", "Region: aim at corner 1 → Select"));
		}
		else
		{
			Button(L("Kumanda", "Remote"), () => { _wireSource = WiringHelper.RemoteBus; WorkshopMessage(L("Kumanda seçili → hedefe dokun", "Remote selected → tap target")); });
			Button(L("Oto", "Auto"), () => { _wireSource = WiringHelper.AutoBus; WorkshopMessage(L("Oto kaynak → bağlı araç", "Auto source → connected vehicle")); });
			Button(L("Bağ Kes", "Cut"), () => { _wireSource = WiringHelper.DisconnectBus; WorkshopMessage(L("Kesilecek hedefe dokun", "Tap target to disconnect")); });
			Button(WiringHelper.GetChannelShortLabel(WiringHelper.ChannelThrottle, MobileLanguage.IsTurkish), () => SetWireChannel(WiringHelper.ChannelThrottle));
			Button(WiringHelper.GetChannelShortLabel(WiringHelper.ChannelSteer, MobileLanguage.IsTurkish), () => SetWireChannel(WiringHelper.ChannelSteer));
			Button(WiringHelper.GetChannelShortLabel(WiringHelper.ChannelBrake, MobileLanguage.IsTurkish), () => SetWireChannel(WiringHelper.ChannelBrake));
			Button(WiringHelper.GetChannelShortLabel(WiringHelper.ChannelAux1, MobileLanguage.IsTurkish), () => SetWireChannel(WiringHelper.ChannelAux1));
			Button(WiringHelper.GetChannelShortLabel(WiringHelper.ChannelAux2, MobileLanguage.IsTurkish), () => SetWireChannel(WiringHelper.ChannelAux2));
			WorkshopMessage(L("1) Koltuk/Kumanda seç  2) Hedefe dokun", "1) Pick seat/remote  2) Tap targets"));
		}
		Button("×", () => SetWorkshopMode(""));
	}

	private void SetWireChannel(int channel)
	{
		_wireChannel = channel;
		WorkshopMessage(WiringHelper.GetChannelLabel(channel, MobileLanguage.IsTurkish));
	}

	private static (Key Forward, Key Reverse) ChannelKeys(int channel) => WiringHelper.GetKeys(channel);

	private void WorkshopPhysics()
	{
		if (_resetVehicle)
		{
			_resetVehicle = false;
			var selected = SelectedVehicle();
			if (selected >= 0 && ToolCommon.LocalHandle?.Creation?.RestoreVehicle(selected) != true)
			{
				SetWorldMenuVisible(true);
				if (_worldStatusLabel != null) _worldStatusLabel.Text=L("Başlangıç alanını boşalt","Clear the original parking space");
			}
		}
		if (_pickPart)
		{
			_pickPart=false;
			if (CanEditWorkshop && ToolCommon.FindInHierarchy<AssetHandle>(ToolCommon.CastCursorRay(GetViewport())?.Collider) is { } part && ToolCommon.IsHandleLocal(part)) AssignAndEquipAsset(part.Instance.Asset.Id);
		}
		if (!_selectWorkshopRequested) return;
		_selectWorkshopRequested = false;
		if (!CanEditWorkshop || LocalPlot is not { } plot || ToolCommon.LocalHandle is not { } handle) return;
		var hit = ToolCommon.CastCursorRay(GetViewport());
		var asset = ToolCommon.FindInHierarchy<AssetHandle>(hit?.Collider);
		if (asset is null || !ToolCommon.IsHandleLocal(asset) || asset.IsQueuedForDeletion()) return;
		if (_workshopMode == "wire")
		{
			var instance = asset.Instance;
			var propKeys = instance.Properties.Source.All.Keys.ToArray();
			if (WiringHelper.IsControlSource(propKeys))
			{
				_wireSource = Bus(instance);
				if (_wireSource <= 0)
				{
					_wireSource = Random.Shared.Next(1, int.MaxValue);
					GToolManager.UndoRedo.SetProperties([(instance, new Dictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>
					{ ["controlBus"] = ((Variant)_wireSource).FromGodot() })]);
				}
				WorkshopMessage(L("Koltuk seçili — birden fazla hedefe bağlayabilirsin", "Seat selected — tap multiple targets"));
				return;
			}
			var pair = WiringHelper.ResolveBindingPair(propKeys);
			if (pair is null)
			{
				WorkshopMessage(L("Uyarı: Bu parça kumanda desteklemiyor", "Warning: Part has no control bindings"));
				return;
			}
			var existingBus = Bus(instance);
			if (WiringHelper.AreBusesIsolated(_wireSource, existingBus))
			{
				WorkshopMessage(L("Uyarı: Parça başka araca bağlı (önce Bağ Kes)", "Warning: Part wired to another vehicle (Cut first)"));
				return;
			}
			var keys = WiringHelper.GetKeys(_wireChannel);
			GToolManager.UndoRedo.SetProperties([(instance, new Dictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>
			{
				["controlBus"] = ((Variant)_wireSource).FromGodot(),
				[pair.Value.ForwardKeyName] = ((Variant)(long)keys.Forward).FromGodot(),
				[pair.Value.ReverseKeyName] = ((Variant)(long)keys.Reverse).FromGodot()
			})]);
			var hint = WiringHelper.GetRecommendedHint(instance.Asset.Id, MobileLanguage.IsTurkish);
			WorkshopMessage(_wireSource == WiringHelper.DisconnectBus
				? L("Bağ kesildi", "Disconnected")
				: $"{WiringHelper.GetChannelShortLabel(_wireChannel, MobileLanguage.IsTurkish)} • {hint}");
			return;
		}
		if (_workshopMode == "region")
		{
			var gp = asset.Instance.Position;
			if (_regionCornerA is null || _regionCornerB is not null)
			{
				_regionCornerA = gp;
				_regionCornerB = null;
				_regionResult = null;
				WorkshopMessage(L("1. köşe ayarlandı → 2. köşeye nişan al & Seç", "Corner 1 set → aim at corner 2 & Select"));
			}
			else
			{
				_regionCornerB = gp;
				var candidates = plot.Instances.GetAll().Select(inst =>
					new BatchRegionCandidate(inst.Id, inst.Position, true));
				_regionResult = BatchSelectionHelper.Select(_regionCornerA.Value, _regionCornerB.Value, candidates);
				var capNote = _regionResult.WasClamped ? L($" (limit {BatchSelectionHelper.MaxRegionCount})", $" (capped {BatchSelectionHelper.MaxRegionCount})") : "";
				WorkshopMessage(L(
					$"Seçilen: {_regionResult.SelectedIds.Count}{capNote} • Onayla'ya dokun",
					$"Selected: {_regionResult.SelectedIds.Count}{capNote} • Tap Apply"));
			}
			return;
		}
		if (_workshopMode != "lift") return;
		_liftIds = EnsembleRoot.Scripts.Creations.LiveCreation.ConnectedParts(plot.Instances.GetAll(),asset.InstanceId);
		if (_liftIds.Length > MoveStructureAction.MaxCount)
		{
			_liftIds = [];
			WorkshopMessage(L("Yapı çok büyük (128 sınır)", "Structure too large (128 limit)"));
			return;
		}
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

	private void ApplyRegionSelection()
	{
		if (!CanEditWorkshop || LocalPlot is not { } plot || _regionResult is null || _regionResult.SelectedIds.Count == 0)
		{
			WorkshopMessage(L("Önce iki köşe seç", "Select two corners first"));
			return;
		}
		var instances = _regionResult.SelectedIds
			.Select(plot.Instances.GetInstance)
			.OfType<GdInstance>()
			.ToArray();
		if (instances.Length == 0)
			return;

		switch (_regionAction)
		{
			case BatchRegionAction.Delete:
				GToolManager.UndoRedo.Remove(instances);
				WorkshopMessage(L($"Silindi: {instances.Length}", $"Deleted: {instances.Length}"));
				break;
			case BatchRegionAction.Paint:
				var colorVal = ((Variant)_regionColorHex).FromGodot();
				var edits = instances
					.Where(p => p.Properties.Source.All.ContainsKey("_colorHex"))
					.Select(p => (p, (IReadOnlyDictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>)
						new Dictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant> { ["_colorHex"] = colorVal }))
					.ToArray();
				if (edits.Length > 0) GToolManager.UndoRedo.SetProperties(edits);
				WorkshopMessage(L($"Boyandı: {edits.Length}", $"Painted: {edits.Length}"));
				break;
			case BatchRegionAction.Copy:
				var specs = instances.Select(InstanceEdits.Capture).ToArray();
				WorkshopMessage(PasteVehicle(specs) ? L($"Kopyalandı: {specs.Length}", $"Copied: {specs.Length}") : L("Alan yok", "No space"));
				break;
		}
		_regionCornerA = _regionCornerB = null;
		_regionResult = null;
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
		if (_workshopMode == "region" && _regionCornerA is { } ca)
		{
			var cb = _regionCornerB ?? ca;
			var (min, max) = BatchSelectionHelper.NormalizeBounds(ca, cb);
			var col = _regionAction == BatchRegionAction.Delete ? Colors.Crimson : Colors.Aqua;
			for (var i = 0; i < 8; i++)
			{
				Vector3 Corner(int n) => handle.OriginTransform * new Vector3(
					((n & 1) == 0 ? min.X : max.X) * GridToWorldScale,
					((n & 2) == 0 ? min.Y : max.Y) * GridToWorldScale,
					((n & 4) == 0 ? min.Z : max.Z) * GridToWorldScale);
				for (var k = 0; k < 3; k++) if ((i & (1 << k)) == 0) lines.Add((Corner(i), Corner(i | (1 << k)), col));
			}
		}
		else if (_workshopMode == "lift")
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
			var sources = new Dictionary<long, Vector3>();
			foreach (var part in plot.Instances.GetAll())
				if (part.Properties.Source.All.ContainsKey("hasControls") && Bus(part) > 0)
					sources[Bus(part)] = handle.GridToWorld(part.Position, part.Rotation).Origin;
			var count = 0;
			foreach (var inst in plot.Instances.GetAll())
			{
				var f = inst.Properties.Source.All.ContainsKey("forwardKey") ? "forwardKey" : "extendKey";
				if (inst.Properties.Source.All.ContainsKey("powerUpKey")) f = "powerUpKey";
				if (!inst.Properties.Source.All.ContainsKey(f)) continue;
				var bus = Bus(inst);
				if (!sources.TryGetValue(bus, out var anchor))
				{
					if (bus != -1) continue;
					anchor = handle.OriginTransform.Origin + Vector3.Up * 2;
				}
				var key = (Key)inst.Properties.GetValue(f).AsInt64();
				var channel = WiringHelper.FindChannelByForwardKey(key);
				if (channel < 0) continue;
				var color = WiringHelper.GetWireColor(channel);
				var end = handle.GridToWorld(inst.Position, inst.Rotation).Origin;
				lines.Add((anchor, end, color));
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
		if (_targetTag != null) _targetTag.Visible = false;
		if (TouchInput.RemoteActive && ToolCommon.LocalHandle?.Creation is { } live &&
		    live.RemoteGroup >= 0 && GetViewport().GetCamera3D() is { } camera)
		{
			var body = live.Assemblies[live.RemoteGroup];
			if (body.IsKilled || live.Plot.GetController(live.RemoteGroup) != PlayerManager.Instance?.LocalHandle)
				TouchInput.RemoteActive = false;
			else if (!camera.IsPositionBehind(body.GlobalPosition))
			{
				if (_targetTag == null)
				{
					_targetTag = new Label { MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = Colors.Aquamarine };
					_playLayer!.AddChild(_targetTag);
				}
				_targetTag.Visible = true;
				_targetTag.Text = $"◆ RC {live.RemoteGroup+1}";
				_targetTag.Position = camera.UnprojectPosition(body.GlobalPosition + Vector3.Up) / _root!.Scale - _root.Position / _root.Scale;
			}
		}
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

	private bool _resetVehicle;
	private void ResetTestVehicle() => _resetVehicle = true;

	private int SelectedVehicle()
	{
		if (IsPlotOwner is not true || IsLocalPlotSpawned is not true ||
		    ToolCommon.LocalHandle is not { IsSimulatedLocally:true, Creation: { } live } plot ||
		    PlayerManager.Instance?.LocalHandle is not { } local) return -1;
		var group = local.Seat?.Handle.Assembly?.ControlGroup ??
			(TouchInput.RemoteActive ? live.RemoteGroup : live.Drives.Count == 1 ? live.Drives.Keys.First() : -1);
		return group >= 0 && plot.GetController(group) == local ? group : -1;
	}

	private void ToggleRemote()
	{
		if (!CanRemote || IsLocalPlayerSeated()) return;
		if (ToolCommon.LocalHandle is not { Creation: { } creation } plot) return;
		if (!TouchInput.RemoteActive)
		{
			var cam = GetViewport().GetCamera3D();
			if (cam == null) return;
			var center = GetViewport().GetVisibleRect().GetCenter();
			var selected = creation.Assemblies.Where(a => !a.IsKilled && creation.Drives.ContainsKey(a.ControlGroup)
				&& plot.GetController(a.ControlGroup) == PlayerManager.Instance?.LocalHandle && !cam.IsPositionBehind(a.GlobalPosition))
				.MinBy(a => cam.UnprojectPosition(a.GlobalPosition).DistanceSquaredTo(center));
			if (selected == null) return;
			creation.RemoteGroup = selected.ControlGroup;
		}
		TouchInput.RemoteActive = !TouchInput.RemoteActive;
		SetWorkshopMode("");
		UpdateDriveMode();
	}
}
