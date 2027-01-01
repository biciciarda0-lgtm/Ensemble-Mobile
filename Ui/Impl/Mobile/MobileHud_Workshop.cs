using EnsembleRoot.Common.Input;
using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.GdCore.Plots;
using EnsembleRoot.GdCore.Utils;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Saving;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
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
	private ScrollContainer? _workshopScroll;
	private Button? _closeWorkshop;
	private MeshInstance3D? _workshopLines;
	private ImmediateMesh? _workshopMesh;
	private int[] _liftIds = [];
	private string _workshopMode = "";
	private bool _selectWorkshopRequested;
	private readonly Dictionary<string, int[]> _loadedWorldParts = new(StringComparer.Ordinal);
	private long _wireSource;
	private bool _wireInvert;
	private readonly VehicleControlGroupStore _controlGroups = new();
	private static OpenWorldZoneManager _worldZones => OpenWorldZoneManager.Shared;
	private static LiveFieldEditor? _liveFieldEditor => ToolCommon.LocalHandle?.FieldEditor;
	private readonly LiveLiftController _liveLift = new();
	private bool _worldLoadInFlight;
	private bool _lateWorldLoadHooked;
	private readonly Queue<string> _timedOutWorldLoadOrder = new();
	private readonly HashSet<string> _timedOutWorldLoadIds = new(StringComparer.Ordinal);
	private const int MaxTrackedTimedOutRequests = 128;
	private string? _activeWireGroupId;
	private LineEdit? _groupNameEdit;
	private Vector3? _regionCornerA;
	private Vector3? _regionCornerB;
	private BatchRegionResult? _regionResult;
	private BatchRegionAction _regionAction = BatchRegionAction.Delete;
	private bool _singleCoat;
	private string _regionColorHex = "408BE5";
	public static IReadOnlyList<string> BulkPaintPalette { get; } =
		["FFFFFF", "3A424E", "E04040", "F28C28", "F5C838", "34C759", "408BE5", "9B59B6"];
	private Label? _targetTag;
	private int _lastTargetTagGroup = -1;
	private static long Bus(GdInstance part) => part.Properties.Source.All.ContainsKey("controlBus")
		? part.Properties.GetValue("controlBus").AsInt64() : 0;
	private double _saveTimer, _wireTimer;
	private bool _saving, _loading, _starterOffered;
	private GdPlot? _workshopPlot;

	private bool CanEditWorkshop => GSessionManager.IsActive && BuildMember && IsLocalPlotSpawned is false && LocalPlot is not null;
	private bool CanRemote => GSessionManager.IsActive && IsPlotOwner is true && IsLocalPlotSpawned is true &&
		PlayerManager.Instance?.LocalHandle is { Seat: null } && ToolCommon.LocalHandle?.Creation is { Drives.Count: > 0 };

	private void BuildWorkshop(Control parent)
	{
		_workshopBar = new HBoxContainer { Visible = false, Name = "WorkshopTools" };
		_workshopBar.AddThemeConstantOverride("separation", 8);
		// FitDisplay always provides at least 1600 logical pixels. Keep the exit
		// outside scrolling content and reserve the right side for the minimap.
		_closeWorkshop = MakeButton(L("İptal", "Cancel"), 112, 66, ButtonBg);
		_closeWorkshop.Visible = false;
		_closeWorkshop.ZIndex = 20;
		_closeWorkshop.Name = "WorkshopCancel";
		_closeWorkshop.Pressed += () => SetWorkshopMode("");
		Pin(parent, _closeWorkshop, 24, 116);
		_workshopScroll = new ScrollContainer
		{
			Visible = false, Size = new Vector2(1110, 92),
			VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
			FollowFocus = true
		};
		Pin(parent, _workshopScroll, 148, 116);
		_workshopScroll.AddChild(_workshopBar);
		_workshopStatus = new Label { Text = "", ClipText = true, CustomMinimumSize = new Vector2(240, 54), AutowrapMode = TextServer.AutowrapMode.WordSmart, VerticalAlignment = VerticalAlignment.Center };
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
		if (mode.Length != 0 && PrepareBuild(() => SetWorkshopMode(mode))) return;
		if (mode.Length > 0) StowBlock();
		_workshopMode = mode;
		RefreshHudModeVisibility();
		_wireSource = 0;
		_activeWireGroupId = null;
		_groupNameEdit = null;
		_liftIds = [];
		_selectWorkshopRequested = false;
		_regionCornerA = _regionCornerB = null;
		_regionResult = null;
		ClearWorkshopLines();
		foreach (var child in _workshopBar.GetChildren())
			if (child != _workshopStatus) { _workshopBar.RemoveChild(child); child.QueueFree(); }
		_closeWorkshop!.Visible = _workshopScroll!.Visible = _workshopBar.Visible = mode.Length != 0;
		_workshopScroll.ScrollHorizontal = 0;
		if (mode.Length != 0) _closeWorkshop.MoveToFront();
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
			var axis = 1;
			var axisButton = MakeButton("Y", 54, 66, AccentBg);
			axisButton.Pressed += () => { axis = axis % 3 + 1; axisButton.Text = axis == 1 ? "Y" : axis == 2 ? "X" : "Z"; };
			_workshopBar.AddChild(axisButton);
			Button("↶90°", () => MoveLift(Vector3.Zero, axis));
			Button("↷90°", () => MoveLift(Vector3.Zero, -axis));
			Button(L("Kopya", "Copy"), () => WorkshopMessage(PasteVehicle(SelectedParts(), _liftIds, null, out var copyErr) ? L("Yerleştirme bekleniyor", "Placement pending") : (copyErr ?? L("Alan yok", "No space"))));
			Button(L("Sabitle", "Pin"), ToggleLivePin);
			Button(L("Düzelt", "Right"), () => _rightRequested = true);
			Button(L("Dünya", "World"), () => _ = SaveOpenWorldAsync());
			Button(L("Yükle", "Load"), () => _ = LoadOpenWorldAsync());
			Button(L("Kaydet", "Save"), Templates);
			WorkshopMessage(L("Kaldırıcı: yapıya nişan al ve Seç", "Lift: aim at structure & tap Select"));
		}
		else if (mode == "region")
		{
			Button(L("Sil", "Del"), () => { _regionAction = BatchRegionAction.Delete; WorkshopMessage(L("Mod: Toplu Sil", "Mode: Bulk Delete")); });
			Button(L("Boya", "Paint"), () => { _regionAction = BatchRegionAction.Paint; WorkshopMessage(L($"Mod: Toplu Boya (#{_regionColorHex})", $"Mode: Bulk Paint (#{_regionColorHex})")); });
			Button(L("Tek / Alan","One / Area"), () => {
				_singleCoat=!_singleCoat;
				_regionAction=BatchRegionAction.Paint;
				_regionCornerA=_regionCornerB=null;
				_regionResult=null;
				WorkshopMessage(_singleCoat ? L("Tek parça • Seç","Paint one • Select") : L("İki köşe seç","Pick two corners"));
			});
			foreach (var hex in BulkPaintPalette)
			{
				var capturedHex = hex;
				var swatch = MakeButton("", 42, 42, Color.FromHtml("#" + capturedHex));
				var pigment = new StyleBoxFlat { BgColor = Color.FromHtml("#"+capturedHex), CornerRadiusTopLeft=7, CornerRadiusTopRight=7, CornerRadiusBottomLeft=7, CornerRadiusBottomRight=7 };
				swatch.AddThemeStyleboxOverride("normal",pigment);
				swatch.AddThemeStyleboxOverride("hover",pigment);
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
			Button(L("Ters Yön", "Invert"), () => { _wireInvert = !_wireInvert; WorkshopMessage(_wireInvert ? L("Yön: TERS", "Dir: INVERTED") : L("Yön: Normal", "Dir: Normal")); });
			_groupNameEdit = new LineEdit
			{
				PlaceholderText = L("Grup adı (ör. Ana kol)", "Group name (e.g. Boom)"),
				MaxLength = 28,
				CustomMinimumSize = new Vector2(160, 56)
			};
			_workshopBar.AddChild(_groupNameEdit);
			Button(L("+Grup", "+Group"), CreateActiveWireGroup);
			Button(L("Adlandır", "Rename"), RenameActiveWireGroup);
			Button(L("Sonraki", "Next"), CycleActiveWireGroup);
			Button(L("Grup Sil", "DelGrp"), DeleteActiveWireGroup);
			WorkshopMessage(L("1) Koltuk/Kumanda seç  2) Grup seç/oluştur  3) Hedefe dokun", "1) Pick seat/remote  2) Pick/add group  3) Tap target"));
		}
		
	}

	private bool CommitControlGroupMutation(long bus, Action mutate)
	{
		var hasPrev = _controlGroups.TryGetProfile(bus, out var prevProfile) && prevProfile is not null;
		string? prevJson = hasPrev && _controlGroups.TrySerializeProfile(bus, out var sj, out _) ? sj : null;
		mutate();
		if (SyncSeatControlGroups(bus, out var err))
			return true;
		// Roll back in-memory profile so client and server never diverge.
		if (prevJson is not null && VehicleControlGroupStore.TryDeserializeProfile(prevJson, out var restored, out _) && restored is not null)
			_controlGroups.SetProfile(restored);
		else if (!hasPrev)
			_controlGroups.RemoveProfile(bus);
		WorkshopMessage(err ?? L("İşlem reddedildi, değişiklik geri alındı.", "Change rejected, rolled back."));
		return false;
	}

	private bool SyncSeatControlGroups(long bus, out string? error)
	{
		error = null;
		if (!CanEditWorkshop || LocalPlot is not { } plot || bus <= 0) return true;
		var validIds = plot.Instances.GetAll().Select(i => i.Id).ToHashSet();
		_controlGroups.PruneMissingTargets(bus, validIds);
		if (!_controlGroups.TrySerializeProfile(bus, out var json, out error))
		{
			WorkshopMessage(error ?? L("Kontrol profili boyutu aşıldı", "Control profile size limit exceeded"));
			return false;
		}
		foreach (var inst in plot.Instances.GetAll())
		{
			if (!inst.Properties.Source.All.ContainsKey("hasControls") || Bus(inst) != bus) continue;
			if (!inst.Properties.Source.All.ContainsKey(VehicleControlGroupStore.SeatPropertyName)) continue;
			GToolManager.UndoRedo.SetProperties([(inst, new Dictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>
			{
				[VehicleControlGroupStore.SeatPropertyName] = ((Variant)json).FromGodot()
			})]);
		}
		return true;
	}

	private bool SyncSeatControlGroups(long bus) => SyncSeatControlGroups(bus, out _);

	private void HydrateControlGroupsFromPlot(GdPlot plot)
	{
		var validIds = plot.Instances.GetAll().Select(i => i.Id).ToHashSet();
		foreach (var inst in plot.Instances.GetAll())
		{
			if (!inst.Properties.Source.All.ContainsKey(VehicleControlGroupStore.SeatPropertyName)) continue;
			var raw = inst.Properties.GetValue(VehicleControlGroupStore.SeatPropertyName).AsString();
			if (string.IsNullOrWhiteSpace(raw)) continue;
			if (!VehicleControlGroupStore.TryDeserializeProfile(raw, out var profile, out var err) || profile is null)
			{
				Log.Warning("Skipped invalid controlGroupsJson on seat {SeatId}: {Error}", inst.Id, err);
				continue;
			}
			var bus = Bus(inst);
			if (bus != 0) profile.ControlBus = bus;
			_controlGroups.SetProfile(profile);
			_controlGroups.PruneMissingTargets(profile.ControlBus, validIds);
		}
	}

	private void CreateActiveWireGroup()
	{
		var bus = _wireSource == 0 ? WiringHelper.RemoteBus : _wireSource;
		var name = _groupNameEdit?.Text?.Trim();
		if (!_controlGroups.TryCreateGroup(bus, name ?? string.Empty, ControlGroupKind.Hydraulic, out var group, out var err) || group is null)
		{
			WorkshopMessage(err ?? L("Grup oluşturulamadı (limit doldu)", "Cannot create group (limit reached)"));
			return;
		}
		_activeWireGroupId = group.GroupId;
		if (_groupNameEdit is not null) _groupNameEdit.Text = group.Name;
		if (!SyncSeatControlGroups(bus, out var syncErr))
		{
			_controlGroups.DeleteGroupAndUnbind(bus, group.GroupId);
			_activeWireGroupId = null;
			WorkshopMessage(syncErr ?? L("Grup sınırı aşıldı, geri alındı", "Profile limit exceeded, rolled back"));
			return;
		}
		WorkshopMessage(L($"Grup oluşturuldu: {group.Name} ({group.ForwardKey}/{group.ReverseKey})",
			$"Group created: {group.Name} ({group.ForwardKey}/{group.ReverseKey})"));
	}

	private void RenameActiveWireGroup()
	{
		var bus = _wireSource == 0 ? WiringHelper.RemoteBus : _wireSource;
		var newName = _groupNameEdit?.Text?.Trim() ?? string.Empty;
		if (_activeWireGroupId is null || newName.Length == 0)
		{
			WorkshopMessage(L("Önce grup seç ve yeni ad yaz", "Select a group and type a name first"));
			return;
		}
		if (CommitControlGroupMutation(bus, () => _controlGroups.RenameGroup(bus, _activeWireGroupId, newName)))
			WorkshopMessage(L($"Grup adı güncellendi: {newName}", $"Group renamed: {newName}"));
	}

	private void CycleActiveWireGroup()
	{
		var bus = _wireSource == 0 ? WiringHelper.RemoteBus : _wireSource;
		if (!_controlGroups.TryGetProfile(bus, out var profile) || profile is null || profile.Groups.Count == 0)
		{
			WorkshopMessage(L("Bu araçta özel grup yok (+Grup)", "No custom groups on this vehicle (+Group)"));
			return;
		}
		var idx = profile.Groups.FindIndex(g => g.GroupId == _activeWireGroupId);
		var next = profile.Groups[(idx + 1) % profile.Groups.Count];
		_activeWireGroupId = next.GroupId;
		if (_groupNameEdit is not null) _groupNameEdit.Text = next.Name;
		WorkshopMessage(L($"Aktif grup: {next.Name} ({next.ForwardKey}/{next.ReverseKey})",
			$"Active group: {next.Name} ({next.ForwardKey}/{next.ReverseKey})"));
	}

	private void DeleteActiveWireGroup()
	{
		var bus = _wireSource == 0 ? WiringHelper.RemoteBus : _wireSource;
		if (_activeWireGroupId is null)
		{
			WorkshopMessage(L("Silinecek aktif grup yok", "No active group to delete"));
			return;
		}
		var unboundIds = _controlGroups.DeleteGroupAndUnbind(bus, _activeWireGroupId);
		if (LocalPlot is { } plot && unboundIds.Count > 0)
		{
			var edits = unboundIds
				.Select(plot.Instances.GetInstance)
				.OfType<GdInstance>()
				.Where(inst => inst.Properties.Source.All.ContainsKey("controlBus"))
				.Select(inst => (inst, (IReadOnlyDictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>)
					new Dictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>
					{
						["controlBus"] = ((Variant)WiringHelper.DisconnectBus).FromGodot()
					}))
				.ToArray();
			if (edits.Length > 0) GToolManager.UndoRedo.SetProperties(edits);
		}
		_activeWireGroupId = null;
		if (!SyncSeatControlGroups(bus, out var delErr))
		{
			if (LocalPlot is { } pDel) HydrateControlGroupsFromPlot(pDel);
			WorkshopMessage(delErr ?? L("Silme işlemi sunucuya eşitlenemedi", "Delete could not sync to seat"));
			return;
		}
		WorkshopMessage(L($"Grup silindi ({unboundIds.Count} parça bağlantısı kesildi)", $"Group deleted ({unboundIds.Count} part(s) unbound)"));
	}

	private static (Key Forward, Key Reverse) ChannelKeys(int channel) => WiringHelper.GetKeys(channel);

	private bool _rightRequested;

	private void WorkshopPhysics()
	{
		if (ToolCommon.LocalHandle is { } localHandle) localHandle.BindControlGroups(_controlGroups);
		_liveFieldEditor?.FlushTickBoundary();
		if (_rightRequested)
		{
			_rightRequested = false;
			if (_workshopMode == "lift") RightSelectedVehicle();
		}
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
		var asset = _workshopMode == "lift" ? AimAtInteractivePart() :
			ToolCommon.FindInHierarchy<AssetHandle>(ToolCommon.CastCursorRay(GetViewport())?.Collider);
		if (_workshopMode == "lift")
		{
			_liftIds = [];
			if (asset is { IsLive: true } && ToolCommon.IsHandleLocal(asset) && handle.IsRetainedFieldInstance(asset.InstanceId))
			{
				PrepareBuild(() => { SetWorkshopMode("lift"); _selectWorkshopRequested = true; });
				return;
			}
			if (asset == null || !ToolCommon.IsHandleLocal(asset) || asset.IsQueuedForDeletion() ||
			    handle.IsRetainedFieldInstance(asset.InstanceId))
			{
				WorkshopMessage(L("Düzenlenen yapıya nişan al", "Aim at the editable structure"));
				return;
			}
		}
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
			// Evertech-style toggle: tapping an already-connected target with the same source disconnects it.
			if (_wireSource == WiringHelper.DisconnectBus || (_wireSource > 0 && existingBus == _wireSource && !_wireInvert && _activeWireGroupId is null))
			{
				if (existingBus > 0 || existingBus == WiringHelper.RemoteBus)
					_controlGroups.UnassignTarget(existingBus, instance.Id);
				GToolManager.UndoRedo.SetProperties([(instance, new Dictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>
				{
					["controlBus"] = ((Variant)WiringHelper.DisconnectBus).FromGodot()
				})]);
				if (existingBus > 0) SyncSeatControlGroups(existingBus, out _);
				WorkshopMessage(L("Bağ kesildi", "Disconnected"));
				return;
			}
			var targetBus = _wireSource == 0 ? WiringHelper.RemoteBus : _wireSource;
			var profile = _controlGroups.GetOrCreateProfile(targetBus);
			var group = _activeWireGroupId is not null ? profile.FindGroup(_activeWireGroupId) : null;
			if (group is null)
			{
				var suggestedKind = WiringHelper.SuggestGroupKind(instance.Asset.Id, propKeys);
				if (suggestedKind is not (ControlGroupKind.Hydraulic or ControlGroupKind.Auxiliary))
					group = profile.Groups.FirstOrDefault(g => g.Kind == suggestedKind);
				if (group is null && !_controlGroups.TryCreateGroup(targetBus, _groupNameEdit?.Text?.Trim() ?? string.Empty, suggestedKind, out group, out var grpErr))
				{
					WorkshopMessage(grpErr ?? L("Kontrol kanalı kalmadı", "No control channels remaining"));
					return;
				}
				if (group is null) return;
				_activeWireGroupId = group.GroupId;
			}
			if (_wireInvert) group.Inverted = !group.Inverted;
			var (fwdKey, revKey) = group.GetEffectiveKeys();
			_controlGroups.AssignTarget(targetBus, group.GroupId, instance.Id);
			GToolManager.UndoRedo.SetProperties([(instance, new Dictionary<string, EnsembleCoreRoot.Api.Assets.CoreVariant>
			{
				["controlBus"] = ((Variant)_wireSource).FromGodot(),
				[pair.Value.ForwardKeyName] = ((Variant)(long)fwdKey).FromGodot(),
				[pair.Value.ReverseKeyName] = ((Variant)(long)revKey).FromGodot()
			})]);
			if (!SyncSeatControlGroups(targetBus, out var bindErr)) { if (LocalPlot is { } pBind) HydrateControlGroupsFromPlot(pBind); WorkshopMessage(bindErr ?? L("Bağlantı eşitlenemedi", "Binding sync failed")); return; }
			var dirTag = group.Inverted ? L(" [Ters]", " [Inv]") : "";
			WorkshopMessage($"{group.Name}{dirTag} ({fwdKey}/{revKey})");
			return;
		}
		if (_workshopMode == "region")
		{
			var gp = asset.Instance.Position;
			if (_regionAction == BatchRegionAction.Paint && _singleCoat)
			{
				_regionResult = BatchSelectionHelper.Select(gp, gp, new[] { new BatchRegionCandidate(asset.InstanceId,gp,true) });
				ApplyRegionSelection();
				return;
			}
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
		if (_liftIds.Length == 0 && plot.Instances.GetInstance(asset.InstanceId) != null)
			_liftIds = [asset.InstanceId];
		if (_liftIds.Length > MoveStructureAction.MaxCount)
		{
			_liftIds = [];
			WorkshopMessage(L("Yapı çok büyük (128 sınır)", "Structure too large (128 limit)"));
			return;
		}
		var zone = _worldZones.GetZoneForWorldPosition(asset.GlobalPosition);
		WorkshopMessage(L($"Seçilen: {_liftIds.Length} • Bölge {zone}", $"Selected: {_liftIds.Length} • Zone {zone}"));
	}

	private void MoveLift(Vector3 delta, int turns)
	{
		if (!CanEditWorkshop || LocalPlot is not { } plot || _liftIds.Length == 0) return;
		var list = _liftIds.Select(plot.Instances.GetInstance).OfType<GdInstance>().Select(InstanceReference.From).ToArray();
		if (list.Length != _liftIds.Length) { _liftIds = []; return; }
		var correction = Quaternion.Identity;
		if (turns == 4 && ToolCommon.LocalHandle is { } handle)
		{
			// Prefer the driver's seat over a wheel or shaft with a perpendicular local axis.
			var anchor = list.FirstOrDefault(x => x.AssetId is 14 or 340);
			if (anchor.AssetId is not (14 or 340)) anchor = list[0];
			correction = UprightCorrection(anchor.Rotation);
			var rise = float.NegativeInfinity;
			foreach (var item in list)
			{
				var (pos, rot) = MoveStructureAction.Destination(item, list[0].Position, Vector3.Zero, turns, correction);
				if (PlotPlacement.GetRestingHeight(handle, item.AssetId, rot, pos) is not float floor)
				{
					WorkshopMessage(L("Zemin yüklenmedi", "Terrain unavailable"));
					return;
				}
				rise = MathF.Max(rise, floor - pos.Y);
			}
			delta = Vector3.Up * MathF.Max(0, rise + .1f);
			if (delta.Y > 16) { WorkshopMessage(L("Önce yapıyı yükselt", "Lift the structure first")); return; }
		}
		var action = new MoveStructureAction(list, delta, turns, correction);
		// Undo uses the exact IDs and new transforms, not a new ray selection.
		var moved = list.Select(item =>
		{
			var (pos, rot) = MoveStructureAction.Destination(item, list[0].Position, delta, turns, correction);
			return item with { Position = pos, Rotation = rot };
		}).ToArray();
		GToolManager.UndoRedo.Do(() => action.Submit(), () => new MoveStructureAction(moved, -delta, turns == 4 ? 4 : -turns, correction.Inverse()).Submit());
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
				WorkshopMessage(PasteVehicle(specs, instances.Select(i => i.Id).ToArray(), null, out var rErr) ? L("Yerleştirme bekleniyor", "Placement pending") : (rErr ?? L("Alan yok", "No space")));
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

	private readonly List<(Vector3 A, Vector3 B, Color Color)> _wireSegments = new(128);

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
		var lines = _wireSegments;
		lines.Clear();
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
				Color color;
				if (_controlGroups.TryGetProfile(bus, out var grpProfile) && grpProfile?.FindGroupForTarget(inst.Id) is { } grpDef)
				{
					color = Color.FromHtml(grpDef.ColorHex);
				}
				else
				{
					var key = (Key)inst.Properties.GetValue(f).AsInt64();
					var channel = WiringHelper.FindChannelByForwardKey(key);
					if (channel < 0) continue;
					color = WiringHelper.GetWireColor(channel);
				}
				var end = handle.GridToWorld(inst.Position, inst.Rotation).Origin;
				lines.Add((anchor, end, color));
				if (++count >= 128) break;
			}
		}
		var validCount = 0;
		for (var i = 0; i < lines.Count; i++)
			if (lines[i].A.IsFinite() && lines[i].B.IsFinite())
				validCount++;
		if (validCount is 0)
		{
			_workshopLines!.Visible = false;
			return;
		}
		mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
		for (var i = 0; i < lines.Count; i++)
		{
			var (a, b, color) = lines[i];
			if (!a.IsFinite() || !b.IsFinite()) continue;
			mesh.SurfaceSetColor(color);
			mesh.SurfaceAddVertex(a);
			mesh.SurfaceAddVertex(b);
		}
		mesh.SurfaceEnd();
		_workshopLines!.Visible = true;
	}

	private void WorkshopTick(double delta)
	{
		if (!ReferenceEquals(_workshopPlot, LocalPlot))
		{
			_loadedWorldParts.Clear();
			_workshopPlot = LocalPlot;
			SetWorkshopMode("");
			TouchInput.RemoteActive = false;
			if (_workshopPlot is { } nextPlot) HydrateControlGroupsFromPlot(nextPlot);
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
		var showTarget = false;
		if (TouchInput.RemoteActive && ToolCommon.LocalHandle?.Creation is { } live &&
		    live.RemoteGroup >= 0 && live.RemoteGroup < live.Assemblies.Count && GetViewport().GetCamera3D() is { } camera)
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
				showTarget = true;
				if (_lastTargetTagGroup != live.RemoteGroup)
				{
					_lastTargetTagGroup = live.RemoteGroup;
					_targetTag.Text = $"◆ RC {live.RemoteGroup + 1}";
				}
				_targetTag.Position = camera.UnprojectPosition(body.GlobalPosition + Vector3.Up) / _root!.Scale - _root.Position / _root.Scale;
			}
		}
		if (_targetTag != null && _targetTag.Visible != showTarget) _targetTag.Visible = showTarget;
		_wireTimer += delta;
		if (_workshopMode.Length > 0 && _wireTimer >= .2) { _wireTimer = 0; UpdateWorkshopLines(); }
		_saveTimer += delta;
		if (_saveTimer >= 30) { _saveTimer = 0; if (IsPlotOwner is true && LocalPlot is { Instances.Count: > 0 }) _ = SaveWorkshopAsync(true); }
	}

	private static string WorkshopSavePath(int plotId, bool automatic) =>
		ProjectSettings.GlobalizePath($"user://workshop/{plotId}-{(automatic ? "auto" : "manual")}.ensb");

	private static string ControlGroupsSavePath(int plotId, bool automatic) =>
		ProjectSettings.GlobalizePath($"user://workshop/{plotId}-{(automatic ? "auto" : "manual")}.ctrl.json");

	private async Task SaveWorkshopAsync(bool automatic)
	{
		if (_saving || _loading || _worldLoadInFlight || !GSessionManager.IsActive || IsPlotOwner is not true || LocalPlot is not { } plot) return;
		if (automatic && (_awaitingField != null || _editRequested != null || _releaseRequested != null ||
		    _pendingBuild != null || _queuedVehicle != null || ToolCommon.LocalHandle?.HasRetainedField == true))
		{
			_saveTimer = 25;
			return;
		}
		_saving = true;
		try
		{
			var controlJson = _controlGroups.SaveToJson();
			await CreationSaves.SaveAsync(plot, WorkshopSavePath(plot.Id, automatic), SaveOptions.Optimal(plot.Instances.Count), null, CancellationToken.None, useLivePose: true).ConfigureAwait(true);
			if (!GSessionManager.IsActive || !ReferenceEquals(LocalPlot, plot) || IsPlotOwner is not true) return;
			var ctrlPath = ControlGroupsSavePath(plot.Id, automatic);
			Directory.CreateDirectory(Path.GetDirectoryName(ctrlPath)!);
			var temp = ctrlPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
			try
			{
				await File.WriteAllTextAsync(temp, controlJson).ConfigureAwait(true);
				File.Move(temp, ctrlPath, true);
			}
			finally { File.Delete(temp); }
			if (!automatic) WorkshopMessage(L("Yapı ve kontrol grupları kaydedildi", "Build & control groups saved"));
		}
		catch (Exception ex) { Log.Warning(ex, "Workshop save failed"); WorkshopMessage(L("Kayıt başarısız", "Save failed")); }
		finally { _saving = false; }
	}

	private async Task<(bool Failed, List<int> Created, List<(int GlobalIndex, int CreatedId)> Mapped)>
		PlaceSaveBatchesAsync(GdPlot plot, List<InstanceSpec> specs)
	{
		// Load ALL parts in bounded batches (never truncate large vehicles with .Take(MaxCount)).
		var allCreatedIds = new List<int>(specs.Count);
		var allCreatedMapped = new List<(int GlobalIndex, int CreatedId)>(specs.Count);
		var structureFailed = false;

		for (var offset = 0; offset < specs.Count; offset += AddInstancesAction.MaxCount)
		{
			if (!CanEditWorkshop || !ReferenceEquals(LocalPlot, plot)) return (true, allCreatedIds, allCreatedMapped);
			var count = Math.Min(AddInstancesAction.MaxCount, specs.Count - offset);
			var batch = specs.GetRange(offset, count);
			var reqId = $"veh_load_{Guid.NewGuid():N}";
			var tcs = new TaskCompletionSource<(bool Accepted, IReadOnlyList<(int SourceIndex, InstanceSpec Spec, int CreatedId)> Created)>(TaskCreationOptions.RunContinuationsAsynchronously);

			void OnApplied(int pId, string playerId, string rId, IReadOnlyList<(int SourceIndex, InstanceSpec Spec, int CreatedId)> created)
			{
				if (pId == plot.Id && string.Equals(rId, reqId, StringComparison.Ordinal))
					tcs.TrySetResult((true, created));
			}
			void OnRejected(int pId, string playerId, string rId, string reason)
			{
				if (pId == plot.Id && string.Equals(rId, reqId, StringComparison.Ordinal))
					tcs.TrySetResult((false, []));
			}

			AddInstancesAction.BatchApplied += OnApplied;
			AddInstancesAction.BatchRejected += OnRejected;
			try
			{
				new AddInstancesAction(batch, reqId).Submit();
				var completed = await Task.WhenAny(tcs.Task, Task.Delay(5000)).ConfigureAwait(true);
				if (completed != tcs.Task)
				{
					TrackTimedOutWorldLoadRequest(reqId);
					structureFailed = true;
					break;
				}
				var batchResult = await tcs.Task.ConfigureAwait(true);
				if (!batchResult.Accepted || batchResult.Created.Count != count)
				{
					foreach (var (_, _, cid) in batchResult.Created) allCreatedIds.Add(cid);
					structureFailed = true;
					break;
				}
				foreach (var (srcIdx, _, cid) in batchResult.Created)
				{
					allCreatedIds.Add(cid);
					allCreatedMapped.Add((offset + srcIdx, cid));
				}
			}
			finally
			{
				AddInstancesAction.BatchApplied -= OnApplied;
				AddInstancesAction.BatchRejected -= OnRejected;
			}
		}
		return (structureFailed, allCreatedIds, allCreatedMapped);
	}

	private async Task LoadWorkshopAsync()
	{
		if (_loading || _worldLoadInFlight || _saving || !CanEditWorkshop || LocalPlot is not { Instances.Count: 0 } plot) return;
		var path = WorkshopSavePath(plot.Id, false);
		if (!File.Exists(path)) path = WorkshopSavePath(plot.Id, true);
		if (!File.Exists(path)) { WorkshopMessage(L("Kayıt bulunamadı", "No saved build")); return; }
		_loading = true;
		try
		{
			var save = await CreationSaves.LoadAsync(path, null, CancellationToken.None).ConfigureAwait(true);
			if (!CanEditWorkshop || !ReferenceEquals(plot, LocalPlot) || plot.Instances.Count != 0) return;
			if (save.Instances.Any(x => GAssets.GetAsset(x.AssetId) is null))
			{
				ShowFieldError(L("Kayıtta tanınmayan parça var.", "Save contains an unknown part."));
				return;
			}
			var specs = save.Instances
				.Select(x => new InstanceSpec(x.AssetId, x.Position.ToGodot(), x.Rotation.ToGodot(),
					x.Properties is null ? new Godot.Collections.Dictionary() : Converter.ToGodotProperties(x.Properties))).ToList();
			var (failed, ids, _) = await PlaceSaveBatchesAsync(plot, specs).ConfigureAwait(true);
			if (!CanEditWorkshop || !ReferenceEquals(LocalPlot, plot)) return;
			if (failed)
			{
				var clean = await RollbackCreatedInstancesAsync(plot, ids).ConfigureAwait(true);
				ShowFieldError(clean ? L("Yükleme iptal edildi.", "Load cancelled.") :
					L("Yükleme yarım kaldı. Parçaları kontrol et.", "Incomplete rollback. Check the parts."));
				return;
			}
			var ctrlPath = ControlGroupsSavePath(plot.Id, path.EndsWith("-auto.ensb", StringComparison.OrdinalIgnoreCase));
			if (File.Exists(ctrlPath))
			{
				var ctrlJson = await File.ReadAllTextAsync(ctrlPath).ConfigureAwait(true);
				if (!CanEditWorkshop || !ReferenceEquals(plot, LocalPlot)) return;
				_controlGroups.LoadFromJson(ctrlJson, out var loadErr);
				if (loadErr is not null) Log.Warning("Control group sidecar warning: {Error}", loadErr);
			}
			if (!CanEditWorkshop || !ReferenceEquals(plot, LocalPlot)) return;
			HydrateControlGroupsFromPlot(plot);
			if (!PlotHandle.IsStreaming && specs.Count > 0 && plot.Instances.Count == specs.Count)
				_releaseRequested = ToolCommon.LocalHandle;
		}
		catch (Exception ex) { Log.Warning(ex, "Workshop load failed"); }
		finally { _loading = false; }
	}

	private void SpawnTestVehicle()
	{
		if (!PasteVehicle(TestVehicleBlueprint.Create(Vector3.Zero).ToArray(), null, null, out var error, autoRelease: true))
			WorkshopMessage(error ?? L("Araç yerleştirilemedi.", "Could not place vehicle."));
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

	private IReadOnlyList<Assembly> GetSelectedLiveAssemblies(GdPlot plot)
	{
		if (ToolCommon.LocalHandle?.Creation is not { } creation || _liftIds.Length == 0)
			return [];
		var selectedSet = _liftIds.ToHashSet();
		var groups = new HashSet<int>();
		foreach (var body in creation.Assemblies)
		{
			if (body.IsKilled) continue;
			foreach (var child in body.GetChildren())
				if (child is AssetHandle ah && selectedSet.Contains(ah.InstanceId))
					groups.Add(body.ControlGroup);
		}
		if (groups.Count == 0) return [];
		return creation.Assemblies.Where(a => !a.IsKilled && groups.Contains(a.ControlGroup)).ToArray();
	}

	private void ToggleLivePin()
	{
		if (!CanEditWorkshop || LocalPlot is not { } plot || _liftIds.Length == 0)
		{
			WorkshopMessage(L("Önce Kaldırıcı ile araç seç", "Select a vehicle with Lift first"));
			return;
		}
		var first = plot.Instances.GetInstance(_liftIds[0]);
		if (first is null) return;
		var bus = Bus(first);
		if (_liveLift.IsPinned(bus))
		{
			_liveLift.Unpin(bus, out _, out _);
			WorkshopMessage(L("Araç serbest bırakıldı", "Vehicle released"));
		}
		else
		{
			var liveBodies = GetSelectedLiveAssemblies(plot);
			var worldPos = liveBodies.Count > 0
				? liveBodies[0].GlobalTransform
				: (ToolCommon.LocalHandle is { } h ? h.GridToWorld(first.Position, first.Rotation) : new Transform3D(new Basis(first.Rotation), first.Position));
			if (liveBodies.Count > 0)
				_liveLift.PinBodies(bus, liveBodies, worldPos);
			else
				_liveLift.Pin(bus, worldPos);
			WorkshopMessage(liveBodies.Count > 0
				? L($"Araç sabitlendi ({liveBodies.Count} gövde)", $"Vehicle pinned ({liveBodies.Count} bodies)")
				: L("Araç yerinde sabitlendi", "Vehicle pinned in place"));
		}
	}

	private void RightSelectedVehicle()
	{
		if (!CanEditWorkshop || LocalPlot is not { } plot || _liftIds.Length == 0)
		{
			WorkshopMessage(L("Önce Kaldırıcı ile araç seç", "Select a vehicle with Lift first"));
			return;
		}
		var liveBodies = GetSelectedLiveAssemblies(plot);
		if (liveBodies.Count > 0 && _liveLift.RightBodies(liveBodies, 0.65f))
		{
			WorkshopMessage(L("Araç düzeltildi (fizik gövdeleri)", "Vehicle righted (physics bodies)"));
			return;
		}
		MoveLift(Vector3.Zero, 4);
	}

	public static Quaternion UprightCorrection(Quaternion orientation)
	{
		var forward = orientation * Vector3.Forward;
		forward.Y = 0;
		if (forward.LengthSquared() < .00001f)
			forward = Vector3.Up.Cross(orientation * Vector3.Right);
		var level = Basis.LookingAt(forward.Normalized(), Vector3.Up).GetRotationQuaternion();
		return (level * orientation.Inverse()).Normalized();
	}

	private static string OpenWorldSavePath =>
		ProjectSettings.GlobalizePath("user://worlds/open_world" + OpenWorldSaveStore.Extension);

	private static OpenWorldPropertyValue? EncodeOpenWorldProperty(Variant value) => value.VariantType switch
	{
		Variant.Type.Bool => OpenWorldPropertyValue.FromBool(value.AsBool()),
		Variant.Type.Int => OpenWorldPropertyValue.FromLong(value.AsInt64()),
		Variant.Type.Float => OpenWorldPropertyValue.FromDouble(value.AsDouble()),
		Variant.Type.String => OpenWorldPropertyValue.FromString(value.AsString()),
		Variant.Type.StringName => OpenWorldPropertyValue.FromString(value.AsStringName().ToString()),
		Variant.Type.Color => OpenWorldPropertyValue.From("color", value.AsColor().ToHtml(includeAlpha: true)),
		Variant.Type.Vector2 => OpenWorldPropertyValue.From("vec2", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value.AsVector2().X:R},{value.AsVector2().Y:R}")),
		Variant.Type.Vector3 => OpenWorldPropertyValue.From("vec3", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value.AsVector3().X:R},{value.AsVector3().Y:R},{value.AsVector3().Z:R}")),
		Variant.Type.Vector4 => OpenWorldPropertyValue.From("vec4", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value.AsVector4().X:R},{value.AsVector4().Y:R},{value.AsVector4().Z:R},{value.AsVector4().W:R}")),
		Variant.Type.Quaternion => OpenWorldPropertyValue.From("quat", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value.AsQuaternion().X:R},{value.AsQuaternion().Y:R},{value.AsQuaternion().Z:R},{value.AsQuaternion().W:R}")),
		_ => null
	};

	private static bool TryDecodeOpenWorldProperty(OpenWorldPropertyValue entry, out Variant value)
	{
		value = default;
		var ci = System.Globalization.CultureInfo.InvariantCulture;
		try
		{
			switch (entry.Type)
			{
				case "bool": value = entry.Value is "true" or "1"; return true;
				case "int": value = int.Parse(entry.Value, ci); return true;
				case "long": value = long.Parse(entry.Value, ci); return true;
				case "float": value = float.Parse(entry.Value, ci); return true;
				case "double": value = double.Parse(entry.Value, ci); return true;
				case "string": value = entry.Value; return true;
				case "color": value = Color.FromHtml(entry.Value); return true;
				case "vec2":
				{
					var p = entry.Value.Split(',');
					if (p.Length != 2) return false;
					value = new Vector2(float.Parse(p[0], ci), float.Parse(p[1], ci));
					return true;
				}
				case "vec3":
				{
					var p = entry.Value.Split(',');
					if (p.Length != 3) return false;
					value = new Vector3(float.Parse(p[0], ci), float.Parse(p[1], ci), float.Parse(p[2], ci));
					return true;
				}
				case "vec4":
				{
					var p = entry.Value.Split(',');
					if (p.Length != 4) return false;
					value = new Vector4(float.Parse(p[0], ci), float.Parse(p[1], ci), float.Parse(p[2], ci), float.Parse(p[3], ci));
					return true;
				}
				case "quat":
				{
					var p = entry.Value.Split(',');
					if (p.Length != 4) return false;
					value = new Quaternion(float.Parse(p[0], ci), float.Parse(p[1], ci), float.Parse(p[2], ci), float.Parse(p[3], ci)).Normalized();
					return true;
				}
				default: return false;
			}
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	///     Partitions plot instances into physically independent structures by connectivity/topology,
	///     NEVER by controlBus alone (two separate vehicles sharing the same bus stay separate).
	/// </summary>
	private static List<List<GdInstance>> PartitionPhysicalStructures(GdPlot plot, PlotHandle? handle)
	{
		var all = plot.Instances.GetAll().ToList();
		var byId = all.ToDictionary(static i => i.Id);
		var visited = new HashSet<int>();
		var result = new List<List<GdInstance>>();

		if (handle?.Creation is { } creation)
		{
			// Live spawned path: group by connected Assembly ControlGroup (physical bodies/joints).
			var byAssemblyGroup = new Dictionary<int, List<GdInstance>>();
			foreach (var body in creation.Assemblies)
			{
				if (body.IsKilled) continue;
				if (!byAssemblyGroup.TryGetValue(body.ControlGroup, out var list))
				{
					list = [];
					byAssemblyGroup[body.ControlGroup] = list;
				}
				foreach (var child in body.GetChildren())
				{
					if (child is AssetHandle ah && byId.TryGetValue(ah.InstanceId, out var inst) && visited.Add(inst.Id))
						list.Add(inst);
				}
			}
			foreach (var list in byAssemblyGroup.Values)
				if (list.Count > 0) result.Add(list);
		}

		// Static/unassigned fallback: BFS over OBB spatial adjacency with small welding tolerance.
		var neighbors = new List<int>();
		foreach (var start in all)
		{
			if (!visited.Add(start.Id)) continue;
			var component = new List<GdInstance>();
			var queue = new Queue<GdInstance>();
			queue.Enqueue(start);
			while (queue.Count > 0)
			{
				var cur = queue.Dequeue();
				component.Add(cur);
				if (handle is null || !handle.InstanceBoxes.TryGet(cur.Id, out var box))
					continue;
				var expanded = Obb.From(
					new Aabb(-(box.Extents + Vector3.One * 0.08f), (box.Extents + Vector3.One * 0.08f) * 2f),
					new Transform3D(box.Basis, box.Center));
				neighbors.Clear();
				handle.InstanceBoxes.Query(expanded, neighbors);
				foreach (var nid in neighbors)
				{
					if (byId.TryGetValue(nid, out var next) && visited.Add(nid))
						queue.Enqueue(next);
				}
			}
			result.Add(component);
		}
		return result;
	}

	private async Task SaveOpenWorldAsync()
	{
		if (_saving || _loading || _worldLoadInFlight) return;
		_saving = true;
		try { await WriteOpenWorldAsync().ConfigureAwait(true); }
		catch (Exception ex) { WorkshopMessage(ex.Message); }
		finally { _saving = false; }
	}

	private async Task WriteOpenWorldAsync()
	{
		if (!GSessionManager.IsActive || IsPlotOwner is not true || LocalPlot is not { } plot) return;
		var ownerId = GPlayers.Local?.Id ?? "local";
		var handle = ToolCommon.LocalHandle;
		var creation = handle?.Creation;
		var data = new OpenWorldSaveData();

		var physicalStructures = PartitionPhysicalStructures(plot, handle);
		var structIndex = 0;
		foreach (var items in physicalStructures)
		{
			if (items.Count == 0) continue;
			var refInst = items[0];
			var bus = Bus(refInst);

			// Use the EXACT reference transform of Parts[0] so save and load share the identical frame.
			Transform3D refWorldTransform;
			AssetHandle? liveRefHandle = null;
			if (creation is not null)
			{
				foreach (var body in creation.Assemblies)
				{
					if (body.IsKilled) continue;
					foreach (var child in body.GetChildren())
					{
						if (child is AssetHandle ah && ah.InstanceId == refInst.Id)
						{
							liveRefHandle = ah;
							break;
						}
					}
					if (liveRefHandle is not null) break;
				}
			}
			refWorldTransform = liveRefHandle is not null
				? liveRefHandle.GlobalTransform
				: (handle is not null
					? handle.OriginTransform * new Transform3D(new Basis(refInst.Rotation), refInst.Position * GridToWorldScale)
					: new Transform3D(new Basis(refInst.Rotation), refInst.Position * GridToWorldScale));

			var worldPos = refWorldTransform.Origin;
			var worldRot = refWorldTransform.Basis.GetRotationQuaternion().Normalized();
			var zone = _worldZones.GetZoneForWorldPosition(worldPos);
			_controlGroups.TrySerializeProfile(bus, out var cgJson, out _);

			var parts = new List<OpenWorldPartRecord>(items.Count);
			foreach (var inst in items)
			{
				var encodedProps = new Dictionary<string, OpenWorldPropertyValue>(StringComparer.Ordinal);
				var allProps = inst.Properties.GetAll();
				foreach (var key in allProps.Keys)
				{
					var k = key.AsString();
					if (EncodeOpenWorldProperty(allProps[key]) is { } encoded)
						encodedProps[k] = encoded;
				}
				if (inst.Properties.Source.All.ContainsKey(VehicleControlGroupStore.SeatPropertyName) &&
				    !string.IsNullOrWhiteSpace(cgJson))
				{
					encodedProps[VehicleControlGroupStore.SeatPropertyName] = OpenWorldPropertyValue.FromString(cgJson);
				}

				parts.Add(new OpenWorldPartRecord
				{
					AssetId = inst.Asset.Id,
					SourceInstanceId = inst.Id,
					LocalPosition = [inst.Position.X, inst.Position.Y, inst.Position.Z],
					LocalRotation = [inst.Rotation.X, inst.Rotation.Y, inst.Rotation.Z, inst.Rotation.W],
					Properties = encodedProps,
					PropertiesJson = inst.Properties.Source.All.ContainsKey(VehicleControlGroupStore.SeatPropertyName) && !string.IsNullOrWhiteSpace(cgJson)
						? cgJson
						: string.Empty
				});
			}

			data.Structures.Add(new OpenWorldStructureRecord
			{
				StructureId = $"struct_{structIndex++}_bus_{bus}_{refInst.Id}",
				OwnerPlayerId = ownerId,
				ControlBus = bus,
				ZoneX = zone.X,
				ZoneZ = zone.Z,
				WorldPosition = [worldPos.X, worldPos.Y, worldPos.Z],
				WorldRotation = [worldRot.X, worldRot.Y, worldRot.Z, worldRot.W],
				ControlGroupsJson = cgJson,
				Parts = parts
			});
		}

		string? err = null;
		var path = OpenWorldSavePath;
		var ok = await Task.Run(() => OpenWorldSaveStore.SaveAtomic(path, data, out err)).ConfigureAwait(true);
		WorkshopMessage(ok
			? L($"Açık dünya kaydedildi ({data.Structures.Count} yapı)", $"Open world saved ({data.Structures.Count} structures)")
			: (err ?? L("Dünya kaydı başarısız", "World save failed")));
	}

	private void TrackTimedOutWorldLoadRequest(string reqId)
	{
		if (string.IsNullOrEmpty(reqId)) return;
		if (_timedOutWorldLoadIds.Add(reqId))
		{
			_timedOutWorldLoadOrder.Enqueue(reqId);
			while (_timedOutWorldLoadOrder.Count > MaxTrackedTimedOutRequests)
				_timedOutWorldLoadIds.Remove(_timedOutWorldLoadOrder.Dequeue());
		}
		if (!_lateWorldLoadHooked)
		{
			_lateWorldLoadHooked = true;
			AddInstancesAction.BatchApplied += OnLateWorldLoadBatchApplied;
		}
	}

	private void OnLateWorldLoadBatchApplied(
		int plotId, string playerId, string reqId, IReadOnlyList<(int SourceIndex, InstanceSpec Spec, int CreatedId)> created)
	{
		if (!_timedOutWorldLoadIds.Remove(reqId))
			return;
		if (LocalPlot is not { } plot || plot.Id != plotId || created.Count == 0)
			return;
		var lateIds = created.Select(static x => x.CreatedId).ToList();
		_ = RollbackCreatedInstancesAsync(plot, lateIds);
	}

	/// <summary>
	///     Submits removals for rolled-back instances in bounded chunks and AWAITS authoritative
	///     RemoveInstancesAction.BatchRemoved / RemoveRejected confirmation per chunk.
	/// </summary>
	private static async Task<bool> RollbackCreatedInstancesAsync(GdPlot plot, IReadOnlyList<int> createdIds)
	{
		if (!GSessionManager.IsActive || !ReferenceEquals(LocalPlot, plot)) return false;
		var refs = new List<InstanceReference>(createdIds.Count);
		foreach (var cid in createdIds)
		{
			if (plot.Instances.GetInstance(cid) is { } inst)
				refs.Add(InstanceReference.From(inst));
		}
		if (refs.Count == 0) return true;

		var allRemoved = true;
		for (var offset = 0; offset < refs.Count; offset += RemoveInstancesAction.MaxCount)
		{
			var chunk = refs.Skip(offset).Take(RemoveInstancesAction.MaxCount).ToList();
			var removeReqId = $"owrb_{Guid.NewGuid():N}";
			var rmTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

			void OnRemoved(int pId, string playerId, string rId, IReadOnlyList<int> removedIds)
			{
				if (pId == plot.Id && string.Equals(rId, removeReqId, StringComparison.Ordinal))
					rmTcs.TrySetResult(chunk.All(reference => removedIds.Contains(reference.Id) || plot.Instances.GetInstance(reference.Id) is null));
			}
			void OnRemoveRejected(int pId, string playerId, string rId, string reason)
			{
				if (pId == plot.Id && string.Equals(rId, removeReqId, StringComparison.Ordinal))
					rmTcs.TrySetResult(false);
			}

			RemoveInstancesAction.BatchRemoved += OnRemoved;
			RemoveInstancesAction.RemoveRejected += OnRemoveRejected;
			try
			{
				new RemoveInstancesAction(chunk, removeReqId).Submit();
				var done = await Task.WhenAny(rmTcs.Task, Task.Delay(5000)).ConfigureAwait(true);
				if (done != rmTcs.Task || !(await rmTcs.Task.ConfigureAwait(true)))
					allRemoved = false;
			}
			finally
			{
				RemoveInstancesAction.BatchRemoved -= OnRemoved;
				RemoveInstancesAction.RemoveRejected -= OnRemoveRejected;
			}
		}
		return allRemoved;
	}

	private async Task LoadOpenWorldAsync()
	{
		if (_worldLoadInFlight || _loading || _saving)
		{
			WorkshopMessage(L("Dünya yükleme zaten sürüyor", "World load already in progress"));
			return;
		}
		if (!GSessionManager.IsActive || IsPlotOwner is not true || LocalPlot is not { } plot || ToolCommon.LocalHandle is not { } handle)
		{
			WorkshopMessage(L("Yalnızca kendi alanına yükleyebilirsin", "You can only load into your own plot"));
			return;
		}

		_worldLoadInFlight = true;
		try
		{
			OpenWorldSaveData? data = null;
			var usedBackup = false;
			string? err = null;
			var path = OpenWorldSavePath;
			var ok = await Task.Run(() => OpenWorldSaveStore.TryLoadWithBackupFallback(path, out data, out usedBackup, out err)).ConfigureAwait(true);
			if (!ok || data is null)
			{
				WorkshopMessage(err ?? L("Dünya yüklenemedi", "World load failed"));
				return;
			}

			if (!CanEditWorkshop || !ReferenceEquals(LocalPlot, plot) || IsPlotOwner is not true) return;
			var localPlayerId = GPlayers.Local?.Id ?? "local";
			var nextBus = plot.Instances.GetAll()
				.Select(i => i.Properties.Source.All.ContainsKey("controlBus") ? i.Properties.GetValue("controlBus").AsInt64() : 0L)
				.DefaultIfEmpty(0L)
				.Max() + 1L;

			var loadedStructures = 0;
			var skippedDuplicates = 0;
			var rejectedStructures = 0;

			foreach (var structure in data.Structures)
			{
				if (!string.IsNullOrWhiteSpace(structure.StructureId) &&
				    _loadedWorldParts.TryGetValue(structure.StructureId, out var previousIds) &&
				    previousIds.Any(id => plot.Instances.GetInstance(id) != null))
				{
					skippedDuplicates++;
					continue;
				}

				if (!GSessionManager.IsServer &&
				    !string.IsNullOrWhiteSpace(structure.OwnerPlayerId) &&
				    !string.Equals(structure.OwnerPlayerId, localPlayerId, StringComparison.Ordinal))
				{
					rejectedStructures++;
					continue;
				}

				var allocatedBus = nextBus++;
				var validParts = structure.Parts.Where(p => p.LocalPosition.Length >= 3 && p.LocalRotation.Length >= 4).ToList();
				if (validParts.Count == 0) continue;

				// Reference frame is ALWAYS Parts[0], matching SaveOpenWorldAsync 1:1.
				var refPos = new Vector3(validParts[0].LocalPosition[0], validParts[0].LocalPosition[1], validParts[0].LocalPosition[2]);
				var refRot = new Quaternion(validParts[0].LocalRotation[0], validParts[0].LocalRotation[1], validParts[0].LocalRotation[2], validParts[0].LocalRotation[3]).Normalized();
				var refInv = new Transform3D(new Basis(refRot), refPos * GridToWorldScale).AffineInverse();

				var hasWorldFrame = structure.WorldPosition.Length >= 3 && structure.WorldRotation.Length >= 4;
				var worldOrigin = hasWorldFrame
					? new Transform3D(
						new Basis(new Quaternion(structure.WorldRotation[0], structure.WorldRotation[1], structure.WorldRotation[2], structure.WorldRotation[3]).Normalized()),
						new Vector3(structure.WorldPosition[0], structure.WorldPosition[1], structure.WorldPosition[2]))
					: handle.OriginTransform;
				var toPlotLocal = handle.OriginTransform.AffineInverse();

				var specs = new List<InstanceSpec>(validParts.Count);
				var sourceIdsByIndex = new List<int>(validParts.Count);
				var seatJsonsByIndex = new Dictionary<int, string>();

				foreach (var part in validParts)
				{
					if (GAssets.GetAsset(part.AssetId) is not { } asset)
						continue;
					var localPos = new Vector3(part.LocalPosition[0], part.LocalPosition[1], part.LocalPosition[2]);
					var localRot = new Quaternion(part.LocalRotation[0], part.LocalRotation[1], part.LocalRotation[2], part.LocalRotation[3]).Normalized();
					if (!localPos.IsFinite() || !localRot.IsFinite()) continue;

					var partWorld = worldOrigin * (refInv * new Transform3D(new Basis(localRot), localPos * GridToWorldScale));
					var plotLocalTransform = toPlotLocal * partWorld;
					var placedGridPos = plotLocalTransform.Origin / GridToWorldScale;
					var placedRot = plotLocalTransform.Basis.GetRotationQuaternion().Normalized();

					var props = new Godot.Collections.Dictionary();
					foreach (var (key, encoded) in part.Properties)
					{
						if (!asset.Source.Properties.ContainsKey(key)) continue;
						if (TryDecodeOpenWorldProperty(encoded, out var decoded))
							props[key] = decoded;
					}
					if (asset.Source.Properties.ContainsKey("controlBus"))
						props["controlBus"] = allocatedBus;

					var seatJson = part.Properties.TryGetValue(VehicleControlGroupStore.SeatPropertyName, out var sj) && !string.IsNullOrWhiteSpace(sj.Value)
						? sj.Value
						: (!string.IsNullOrWhiteSpace(part.PropertiesJson) ? part.PropertiesJson : structure.ControlGroupsJson);
					if (asset.Source.Properties.ContainsKey(VehicleControlGroupStore.SeatPropertyName) && !string.IsNullOrWhiteSpace(seatJson))
					{
						seatJsonsByIndex[specs.Count] = seatJson;
						props[VehicleControlGroupStore.SeatPropertyName] = string.Empty;
					}

					sourceIdsByIndex.Add(part.SourceInstanceId);
					specs.Add(new InstanceSpec(part.AssetId, placedGridPos, placedRot, props));
				}

				if (specs.Count == 0 || specs.Count != structure.Parts.Count)
				{
						rejectedStructures++;
					continue;
				}
				if (!CanEditWorkshop || IsPlotOwner is not true || !ReferenceEquals(LocalPlot, plot)) return;

				var (structureFailed, allCreatedIds, allCreatedMapped) = await PlaceSaveBatchesAsync(plot, specs).ConfigureAwait(true);
				if (!CanEditWorkshop || !ReferenceEquals(LocalPlot, plot)) return;
				if (structureFailed)
				{
					var rolledBack = await RollbackCreatedInstancesAsync(plot, allCreatedIds).ConfigureAwait(true);
					if (!rolledBack)
						WorkshopMessage(L("Geri alma kısmen başarısız oldu", "Rollback partially failed"));
					rejectedStructures++;
					continue;
				}

				// Build unified oldSourceInstanceId -> newCreatedId map across ALL batches.
				var remap = new Dictionary<int, int>();
				foreach (var (globalIdx, createdId) in allCreatedMapped)
				{
					if (globalIdx >= 0 && globalIdx < sourceIdsByIndex.Count && sourceIdsByIndex[globalIdx] > 0)
						remap[sourceIdsByIndex[globalIdx]] = createdId;
				}

				// Commit remapped control groups and AWAIT authoritative SetPropertiesAction confirmation.
				var propEdits = new List<PropertyEdit>();
				var expectedSeatIds = new HashSet<int>();
				foreach (var (globalIdx, createdId) in allCreatedMapped)
				{
					if (!seatJsonsByIndex.TryGetValue(globalIdx, out var rawSeatJson)) continue;
					if (!VehicleControlGroupStore.TryDeserializeProfile(rawSeatJson, out var parsedProfile, out _) || parsedProfile is null)
						continue;
					var remappedProfile = new VehicleControlProfile
					{
						ControlBus = allocatedBus,
						Groups = parsedProfile.Groups.Select(g => g.DeepCloneWithRemap(remap)).ToList()
					};
					_controlGroups.SetProfile(remappedProfile);
					if (_controlGroups.TrySerializeProfile(allocatedBus, out var remappedJson, out _) &&
					    plot.Instances.GetInstance(createdId) is { } createdInst)
					{
						propEdits.Add(new PropertyEdit(
							InstanceReference.From(createdInst),
							new Godot.Collections.Dictionary
							{
								[VehicleControlGroupStore.SeatPropertyName] = remappedJson
							}));
						expectedSeatIds.Add(createdId);
					}
				}

				if (propEdits.Count > 0)
				{
					var propReqId = $"owprop_{Guid.NewGuid():N}";
					var propTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
					void OnPropsApplied(int pId, string playerId, string rId, IReadOnlyList<int> updatedIds)
					{
						if (pId == plot.Id && string.Equals(rId, propReqId, StringComparison.Ordinal) &&
						    expectedSeatIds.All(id => updatedIds.Contains(id)))
							propTcs.TrySetResult(true);
					}
					void OnPropsRejected(int pId, string playerId, string rId, string reason)
					{
						if (pId == plot.Id && string.Equals(rId, propReqId, StringComparison.Ordinal))
							propTcs.TrySetResult(false);
					}
					SetPropertiesAction.PropertiesApplied += OnPropsApplied;
					SetPropertiesAction.PropertiesRejected += OnPropsRejected;
					try
					{
						new SetPropertiesAction(propEdits, propReqId).Submit();
						var done = await Task.WhenAny(propTcs.Task, Task.Delay(5000)).ConfigureAwait(true);
						if (done != propTcs.Task || !(await propTcs.Task.ConfigureAwait(true)))
						{
							_controlGroups.RemoveProfile(allocatedBus);
							if (!await RollbackCreatedInstancesAsync(plot, allCreatedIds).ConfigureAwait(true))
						{
							WorkshopMessage(L("Geri alma eksik. Alanı kontrol et.", "Rollback incomplete. Check your plot."));
							return;
						}
							rejectedStructures++;
							continue;
						}
					}
					finally
					{
						SetPropertiesAction.PropertiesApplied -= OnPropsApplied;
						SetPropertiesAction.PropertiesRejected -= OnPropsRejected;
					}
				}

				if (!ReferenceEquals(LocalPlot, plot)) return;
				if (!string.IsNullOrWhiteSpace(structure.StructureId))
					_loadedWorldParts[structure.StructureId] = allCreatedIds.ToArray();
				loadedStructures++;
			}

			var prefix = usedBackup ? L("Yedekten kurtarıldı: ", "Recovered from backup: ") : "";
			if (loadedStructures == 0 && rejectedStructures > 0)
			{
				WorkshopMessage(L($"Yükleme başarısız / geri alındı ({rejectedStructures} yapı)", $"Load failed / rolled back ({rejectedStructures} structures)"));
				return;
			}
			WorkshopMessage(prefix + L(
				$"{loadedStructures} yapı yüklendi (yinelenen: {skippedDuplicates}, reddedilen: {rejectedStructures})",
				$"Loaded {loadedStructures} structures (skipped: {skippedDuplicates}, rejected: {rejectedStructures})"));
		}
		catch (Exception ex) { WorkshopMessage(ex.Message); }
		finally
		{
			_worldLoadInFlight = false;
		}
	}
}
