using EnsembleRoot.GdCore.Assets;
using EnsembleCoreRoot.Api.Assets;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Plots.Placement;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Tooling.Tools;
using EnsembleRoot.Sessions.Actions;
using Godot;
using Serilog;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private bool _pickPart;
	private static string LibraryPath => ProjectSettings.GlobalizePath("user://vehicles");

	private InstanceSpec[] SelectedParts()
	{
		if (!CanEditWorkshop || LocalPlot is not { } plot || _liftIds.Length == 0) return [];
		var parts = _liftIds.Select(plot.Instances.GetInstance).OfType<GdInstance>().Select(InstanceEdits.Capture).ToArray();
		return parts.Length == _liftIds.Length ? parts : [];
	}

	private bool PasteVehicle(InstanceSpec[] parts) => PasteVehicle(parts, null, null, out _);

	private bool PasteVehicle(InstanceSpec[] parts, out string? errorReason) =>
		PasteVehicle(parts, null, null, out errorReason);

	private sealed record VehiclePlacement(PlotHandle Plot, InstanceSpec[] Parts, int[]? SourceIds,
		Action<bool, string?>? Confirm, ulong QueuedAt, bool AutoRelease);

	private VehiclePlacement? _queuedVehicle;
	private ulong _nextVehicleTryMs;

	// UI callbacks cannot access Jolt space directly. Resolve the camera, player and
	// support at the next physics boundary and cancel on world/ownership changes.
	private bool PasteVehicle(InstanceSpec[] parts, int[]? sourceIds, Action<bool, string?>? onConfirmed,
		out string? errorReason, bool autoRelease = false)
	{
		errorReason = null;
		if (_queuedVehicle != null || _awaitingField != null || !CanEditWorkshop || ToolCommon.LocalHandle is not { } plot ||
		    parts.Length is 0 or > AddInstancesAction.MaxCount)
		{
			errorReason = L("Araç bekliyor veya seçim geçersiz.", "Vehicle pending or invalid selection.");
			return false;
		}
		_nextVehicleTryMs = 0;
		_queuedVehicle = new VehiclePlacement(plot, parts, sourceIds, onConfirmed, Time.GetTicksMsec(), autoRelease);
		return true;
	}

	private void PlaceQueuedVehicle()
	{
		if (_queuedVehicle is not { } job || Time.GetTicksMsec() < _nextVehicleTryMs) return;
		_nextVehicleTryMs = Time.GetTicksMsec() + 150;
		_queuedVehicle = null;
		void Finish(bool ok, string? reason)
		{
			if (job.Confirm is { } confirm) confirm(ok, reason);
			else if (ok) WorkshopMessage(L("Araç yerleştirildi", "Vehicle placed"));
			else ShowFieldError(reason ?? L("Alan yok", "No space"));
			if (ok && job.AutoRelease && ReferenceEquals(ToolCommon.LocalHandle, job.Plot) && !PlotHandle.IsStreaming)
				_releaseRequested = job.Plot;
		}
		if (!CanEditWorkshop || !ReferenceEquals(ToolCommon.LocalHandle, job.Plot))
		{
			Finish(false, L("Düzenleme alanı değişti.", "Build area changed."));
			return;
		}
		if (PlayerManager.Instance?.LocalHandle is null || GetViewport().GetCamera3D() is null)
		{
			if (Time.GetTicksMsec() - job.QueuedAt < 3000) _queuedVehicle = job;
			else Finish(false, L("Oyuncu veya kamera hazır değil.", "Player or camera unavailable."));
			return;
		}
		if (!SubmitVehicle(job.Parts, job.SourceIds, Finish, out var reason, out var waiting))
		{
			if (waiting && Time.GetTicksMsec() - job.QueuedAt < 2000)
				_queuedVehicle = job;
			else Finish(false, reason);
		}
	}

	private bool SubmitVehicle(InstanceSpec[] parts, int[]? sourceIds, Action<bool, string?> onConfirmed,
		out string? errorReason, out bool waiting)
	{
		waiting = false;
		errorReason = null;
		if (parts.Length == 0)
		{
			errorReason = L("Yerleştirilecek parça seçilmedi.", "No parts selected to place.");
			return false;
		}
		if (!CanEditWorkshop || ToolCommon.LocalHandle is not { } handle || LocalPlot is not { } plot)
		{
			errorReason = L("Saha düzenleme modunda değilsin veya sahiplik yok.", "Plot is not editable or you do not own it.");
			return false;
		}
		if (plot.Instances.MaxCount >= 0 && plot.Instances.Count + parts.Length > plot.Instances.MaxCount)
		{
			errorReason = L(
				$"Saha parça kotası yetersiz ({plot.Instances.Count + parts.Length}/{plot.Instances.MaxCount}).",
				$"Plot instance quota exceeded ({plot.Instances.Count + parts.Length}/{plot.Instances.MaxCount}).");
			return false;
		}

		// Validate assets, property schemas, and per-asset quotas matching AddInstancesAction.Validate().
		foreach (var same in parts.GroupBy(p => p.AssetId))
		{
			var asset = GAssets.GetAsset(same.Key);
			if (asset == null)
			{
				errorReason = L($"Bilinmeyen parça ID: {same.Key}.", $"Unknown asset ID: {same.Key}.");
				return false;
			}
			var (used, limit) = plot.Instances.Source.GetQuota(same.Key);
			if (IsLimitReached(used + same.Count() - 1, limit))
			{
				errorReason = L(
					$"Parça kotası doldu: {asset.Name} ({used + same.Count()}/{limit}).",
					$"Asset quota reached: {asset.Name} ({used + same.Count()}/{limit}).");
				return false;
			}
		}

		parts = parts.Select(part => part with { Properties = part.Properties.Duplicate(true) }).ToArray();
		var remap = new Dictionary<long, long>();
		var occupied = plot.Instances.GetAll().Select(Bus).ToHashSet();
		foreach (var part in parts)
		{
			var asset = GAssets.GetAsset(part.AssetId);
			if (asset == null)
			{
				errorReason = L($"Bilinmeyen parça ID: {part.AssetId}.", $"Unknown asset ID: {part.AssetId}.");
				return false;
			}
			if (!part.Position.IsFinite() || !part.Rotation.IsFinite() || !part.Rotation.IsNormalized())
			{
				errorReason = L(
					$"Geçersiz konum veya dönüş: {asset.Name} (#{part.AssetId}).",
					$"Invalid position or rotation: {asset.Name} (#{part.AssetId}).");
				return false;
			}

			// Accept only lossless numeric conversions from legacy blueprints.
			// Keep unknown keys and all other types subject to the normal validation.
			foreach (var key in part.Properties.Keys.ToArray())
			{
				if (key.VariantType is not (Variant.Type.String or Variant.Type.StringName) ||
				    !asset.Source.Properties.TryGetValue(key.AsString(), out var expected)) continue;
				var value = part.Properties[key];
				if (expected.Type == CoreVariantType.Double && value.VariantType == Variant.Type.Int &&
				    value.AsInt64() is >= -9007199254740992L and <= 9007199254740992L)
					part.Properties[key] = (double)value.AsInt64();
				else if (expected.Type == CoreVariantType.Int64 && value.VariantType == Variant.Type.Float &&
				         value.AsDouble() is >= -9007199254740992d and <= 9007199254740992d &&
				         Math.Truncate(value.AsDouble()) == value.AsDouble())
					part.Properties[key] = (long)value.AsDouble();
			}

			// Critical preflight check: AddInstancesAction.Validate rejects the entire batch on property mismatch.
			if (GdProperties.Check(asset.Source.Properties, part.Properties) is { } propError)
			{
				Log.Warning("PasteVehicle rejected by GdProperties.Check for asset {AssetId} ({Name}): {Reason}",
					part.AssetId, asset.Name, propError);
				errorReason = L(
					$"Özellik uyumsuzluğu ({asset.Name}): {propError}",
					$"Property mismatch ({asset.Name}): {propError}");
				return false;
			}

			if (!asset.Source.Properties.ContainsKey("controlBus")) continue;
			var oldBus = part.Properties.TryGetValue("controlBus", out var busValue) ? busValue.AsInt64() : 0L;
			if (oldBus < 0) continue;
			if (!remap.TryGetValue(oldBus, out var next))
			{
				do next = Random.Shared.Next(1, int.MaxValue); while (!occupied.Add(next));
				remap[oldBus] = next;
			}
			part.Properties["controlBus"] = next;
		}

		var actor = PlayerManager.Instance!.LocalHandle!.Body;
		var camera = GetViewport().GetCamera3D()!;
		var forward = -camera.GlobalBasis.Z;
		forward.Y = 0;
		if (forward.LengthSquared() < 0.001f) forward = -actor.GlobalBasis.Z;
		forward.Y = 0;
		forward = forward.LengthSquared() < 0.001f ? Vector3.Forward : forward.Normalized();
		var right = forward.Cross(Vector3.Up);
		var frame = handle.OriginTransform;
		var pivot = parts[0].Position;
		var localParts = parts.Select(p => p with { Position = p.Position - pivot }).ToArray();
		var region = default(Aabb);
		var occupiedParts = new ObbGrid();
		for (var i = 0; i < localParts.Length; i++)
		{
			var part = localParts[i];
			var box = PlotPlacement.GetBox(part.AssetId, part.Position, part.Rotation);
			if (!box.Center.IsFinite() || !box.Envelope.IsFinite() || occupiedParts.Overlaps(box))
			{
				errorReason = L($"Araç içinde geçersiz konum veya çakışma (#{part.AssetId}).",
					$"Invalid or overlapping vehicle part (#{part.AssetId}).");
				return false;
			}
			occupiedParts.Add(i, box);
			var world = Obb.From(GAssetManager.GetBoundary(part.AssetId),
				new Transform3D(frame.Basis * new Basis(part.Rotation), frame.Basis * (part.Position * GridToWorldScale)));
			var ext = world.Envelope;
			var aabb = new Aabb(world.Center - ext, ext * 2);
			region = i == 0 ? aabb : region.Merge(aabb);
		}
		var half = region.Size * .5f;
		var reach = half.Dot(forward.Abs()) + 1.65f;
		var stride = Math.Clamp(half.Dot(right.Abs()) + .65f, 1f, 5f);
		var target = actor.GlobalPosition + forward * reach;
		var sawGround = false;
		var placed = new InstanceSpec[parts.Length];
		// Never search back at a saved coordinate, plot centre or a remote garage.
		foreach (var offset in new[] { Vector2.Zero, new Vector2(0,1), new Vector2(1,0), new Vector2(-1,0),
			new Vector2(1,1), new Vector2(-1,1), new Vector2(0,2) })
		{
			var center = target + right * (offset.X * stride) + forward * (offset.Y * 1.6f);
			if (!TryVehicleSupport(handle, center, half, out var floor)) continue;
			sawGround = true;
			center.Y = floor + half.Y + .012f;
			var shift = handle.WorldToGrid(center - region.GetCenter());
			var valid = true;
			// Repeat internal overlap checks after conversion to the final float grid.
			var batch = new ObbGrid();
			for (var i = 0; i < localParts.Length; i++)
			{
				var part = localParts[i] with { Position = localParts[i].Position + shift };
				var box = PlotPlacement.GetBox(part.AssetId, part.Position, part.Rotation);
				if (PlotPlacement.Evaluate(handle, part.AssetId, part.Position, part.Rotation) != PlacementState.Valid ||
				    batch.Overlaps(box))
				{
					valid = false;
					break;
				}
				batch.Add(i, box);
				placed[i] = part;
			}
			if (!valid) continue;
			// Existing assemblies, other players and other plots may not be in this plot's grid.
			using var shape = new BoxShape3D { Size = region.Size };
			using var query = new PhysicsShapeQueryParameters3D
			{
				Shape = shape, Transform = new Transform3D(Basis.Identity, center),
				CollisionMask = PhysicsLayers.DynamicInstances | PhysicsLayers.Character | PhysicsLayers.StaticInstances
			};
			if (handle.GetWorld3D().DirectSpaceState.IntersectShape(query, 1).Count > 0) continue;

			// Submit with unique RequestId; keep menu open until server confirms BatchApplied or rejects/times out.
			EnsureBatchAppliedHook();
			var requestId = "veh_" + Guid.NewGuid().ToString("N");
			var capturedSourceIds = sourceIds is { Length: > 0 } && sourceIds.Length == placed.Length
				? sourceIds
				: Enumerable.Repeat(-1, placed.Length).ToArray();
			var correlation = new PendingVehiclePlacement(
				requestId,
				plot.Id,
				GPlayers.Local?.Id ?? string.Empty,
				capturedSourceIds,
				remap,
				onConfirmed,
				Time.GetTicksMsec());
			lock (PendingPlacementsLock) _pendingPlacements.Add(correlation);
			new AddInstancesAction(placed, requestId).Submit();
			return true;
		}

		waiting = !sawGround;
		errorReason = waiting ? L("Önündeki zemin hazır değil veya çok eğimli.", "Ground ahead unavailable or too steep.")
			: L("Önünde uygun boş alan yok. Açık bir alana bak.", "No free space ahead. Face an open area.");
		return false;
	}

	private static bool TryVehicleSupport(PlotHandle handle, Vector3 center, Vector3 half, out float floor)
	{
		floor = float.NegativeInfinity;
		var low = float.PositiveInfinity;
		for (var x = -1; x <= 1; x++)
		for (var z = -1; z <= 1; z++)
		{
			var point = center + new Vector3(x * half.X, 0f, z * half.Z);
			if (PlotPlacement.SampleTerrainHeight(handle, point, center.Y + 2.5f, center.Y - 6f) is not { } y)
				return false;
			floor = MathF.Max(y, floor);
			low = MathF.Min(y, low);
		}
		if (PlotHandle.IsStreaming || !PlotPlacement.OpenWorldFreeBuildEnabled)
			floor = MathF.Max(floor, (handle.OriginTransform * PlotPlacement.GetBounds(handle).Position).Y);
		return floor - low <= Math.Clamp(MathF.Max(half.X, half.Z) * .45f, .3f, 1.2f);
	}

	private static Color PreviewTintForAsset(int id) => id switch
	{
		>= 120 and <= 126 => new Color(0.24f, 0.30f, 0.38f),
		14 => new Color(0.86f, 0.34f, 0.24f),
		15 => new Color(0.95f, 0.78f, 0.16f),
		20 or 209 or 210 => new Color(0.92f, 0.62f, 0.12f),
		12 => new Color(0.32f, 0.80f, 0.96f),
		>= 200 and <= 207 => new Color(0.34f, 0.88f, 0.56f),
		_ when MotorProfiles.IsMotorAsset(id) =>
			MotorProfiles.Get(id) is { } mp ? Color.FromHtml(mp.AccentHex) : new Color(1.0f, 0.48f, 0.10f),
		_ => new Color(0.54f, 0.76f, 0.88f)
	};

	private void Templates()
	{
		if (!CanEditWorkshop || _garage == null) return;
		CloseGarage();
		_garage.Visible = true;
		UpdatePlayLayer();
		var col = new VBoxContainer();
		_garage.AddChild(col);
		var header = new HBoxContainer();
		col.AddChild(header);
		var name = new LineEdit { PlaceholderText = L("Araç adı", "Vehicle name"), MaxLength = 32, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		header.AddChild(name);
		var save = MakeButton(L("Kaydet", "Save"), 140, 64, AccentBg);
		header.AddChild(save);
		var close = MakeButton(L("Kapat", "Close"), 120, 64, ButtonBg);
		close.Pressed += CloseGarage;
		header.AddChild(close);
		var info = new Label { Text = L("Kaldırıcı ile yapıyı seç • Sonra kaydet", "Select a structure with Lift, then save"), AutowrapMode = TextServer.AutowrapMode.WordSmart };
		col.AddChild(info);
		var preview = new Control { CustomMinimumSize = new Vector2(420, 152), Visible = false };
		col.AddChild(preview);
		InstanceSpec[] chosen = [];
		preview.Draw += () =>
		{
			if (chosen.Length == 0) return;
			// Background panel for clearer silhouette contrast
			preview.DrawRect(new Rect2(Vector2.Zero, preview.Size), new Color(0.03f, 0.05f, 0.09f, 0.85f));
			// Orthographic diagram of the actual transformed part boundaries.
			Vector2 Map(Vector3 a) => new(a.X - a.Z, (a.X + a.Z) * 0.44f - a.Y);
			var shapes = chosen.Select(a => (a.AssetId, Box: PlotPlacement.GetBox(a.AssetId, a.Position, a.Rotation))).ToArray();
			var region = new Rect2(Map(shapes[0].Box.Center), Vector2.Zero);
			var tiles = shapes.OrderBy(t => t.Box.Center.Dot(new Vector3(1, 1, 1))).Select(t =>
			{
				var vertices = new Vector2[8];
				for (int i = 0; i < 8; i++)
				{
					var e = t.Box.Envelope;
					vertices[i] = Map(t.Box.Center + new Vector3((i & 1) == 0 ? -e.X : e.X, (i & 2) == 0 ? -e.Y : e.Y, (i & 4) == 0 ? -e.Z : e.Z));
					region = region.Expand(vertices[i]);
				}
				return (t.AssetId, vertices);
			}).ToArray();
			var scale = MathF.Min((preview.Size.X - 40f) / MathF.Max(0.01f, region.Size.X), (preview.Size.Y - 24f) / MathF.Max(0.01f, region.Size.Y));
			foreach (var (id, v) in tiles)
			{
				Vector2 At(int n) => preview.Size * 0.5f + (v[n] - region.GetCenter()) * scale;
				var tint = PreviewTintForAsset(id);
				preview.DrawColoredPolygon([At(1), At(3), At(7), At(5)], tint.Darkened(0.42f));
				preview.DrawColoredPolygon([At(4), At(5), At(7), At(6)], tint.Darkened(0.22f));
				preview.DrawColoredPolygon([At(2), At(3), At(7), At(6)], tint);
			}
		};
		var insert = MakeButton(L("Yerleştir", "Place"), 220, 64, AccentBg);
		insert.Visible = false;
		insert.Pressed += () =>
		{
			if (insert.Disabled) return;
			insert.Disabled = true;
			info.AddThemeColorOverride("font_color", Colors.Gold);
			info.Text = L("Sunucu onayı bekleniyor...", "Awaiting server confirmation...");
			if (!PasteVehicle(chosen, sourceIds: null, onConfirmed: (ok, err) =>
			{
				if (IsInstanceValid(insert)) insert.Disabled = false;
				if (ok)
				{
					CloseGarage();
				}
				else if (IsInstanceValid(info))
				{
					info.AddThemeColorOverride("font_color", Colors.OrangeRed);
					info.Text = err ?? L("Yerleştirme reddedildi.", "Placement rejected.");
				}
			}, out var reason, autoRelease: true))
			{
				insert.Disabled = false;
				info.AddThemeColorOverride("font_color", Colors.OrangeRed);
				info.Text = reason ?? L("Boş alan veya uygun parça yok", "No room or incompatible parts");
			}
		};
		col.AddChild(insert);
		var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		col.AddChild(scroll);
		var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		scroll.AddChild(list);
		void ErrorMessage(Exception ex)
		{
			Log.Warning(ex, "Vehicle template failed");
			info.AddThemeColorOverride("font_color", Colors.OrangeRed);
			info.Text = L("Dosya okunamadı veya yazılamadı", "Unable to read or write file");
		}
		void Row(string path)
		{
			var row = MakeButton(Path.GetFileNameWithoutExtension(path), 420, 72, ButtonBg);
			list.AddChild(row);
			row.Pressed += () =>
			{
				try
				{
					if (new FileInfo(path).Length > 1048576) throw new InvalidDataException();
					var raw = GD.BytesToVar(File.ReadAllBytes(path)).AsGodotArray();
					if (raw.Count is 0 or > AddInstancesAction.MaxCount) throw new InvalidDataException();
					var parts = raw.Select(v => v.AsGodotArray()).Select(v =>
					{
						if (v.Count != 4 || v[1].VariantType != Variant.Type.Vector3 || v[2].VariantType != Variant.Type.Quaternion ||
						    v[3].VariantType != Variant.Type.Dictionary) throw new InvalidDataException();
						return new InstanceSpec(v[0].AsInt32(), v[1].AsVector3(), v[2].AsQuaternion(), v[3].AsGodotDictionary());
					}).ToArray();
					if (parts.Any(a => GAssets.GetAsset(a.AssetId) == null || !a.Position.IsFinite() ||
					    !a.Rotation.IsFinite() || !a.Rotation.IsNormalized())) throw new InvalidDataException();
					chosen = parts;
					info.RemoveThemeColorOverride("font_color");
					info.Text = row.Text + "   ·   " + parts.Length + L(" parça", " parts");
					insert.Visible = preview.Visible = true;
					preview.QueueRedraw();
				}
				catch (Exception ex) { ErrorMessage(ex); }
			};
		}
		var presetCount = VehicleTemplateLibrary.All.Count;
		var presetHeader = new Label
		{
			Text = L($"── Hazır Araçlar ({presetCount} şablon, isteğe bağlı) ──", $"── Preset Vehicles ({presetCount} templates, on-demand) ──"),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		presetHeader.AddThemeColorOverride("font_color", Colors.Aquamarine);
		list.AddChild(presetHeader);
		foreach (var preset in VehicleTemplateLibrary.All)
		{
			var capturedPreset = preset;
			var title = (MobileLanguage.IsTurkish ? preset.NameTr : preset.NameEn) +
			            (preset.IsExperimental ? L("  [Deneysel]", "  [Experimental]") : "");
			var btn = MakeButton(title, 420, 68, preset.IsExperimental ? new Color(0.28f, 0.24f, 0.14f, 0.94f) : AccentBg);
			list.AddChild(btn);
			btn.Pressed += () =>
			{
				chosen = capturedPreset.Build(Vector3.Zero).ToArray();
				var desc = MobileLanguage.IsTurkish ? capturedPreset.SummaryTr : capturedPreset.SummaryEn;
				var motorCount = chosen.Count(p => MotorProfiles.IsMotorAsset(p.AssetId));
				var wheelCount = chosen.Count(p => p.AssetId is >= 120 and <= 126);
				info.RemoveThemeColorOverride("font_color");
				info.Text = $"{title}  ·  {chosen.Length} {L("parça", "parts")}  ·  {motorCount} {L("motor", "motor(s)")}  ·  {wheelCount} {L("teker", "wheel(s)")}\n{desc}";
				insert.Visible = preview.Visible = true;
				preview.QueueRedraw();
			};
		}
		try
		{
			Directory.CreateDirectory(LibraryPath);
			foreach (var path in Directory.EnumerateFiles(LibraryPath, "*.veh").Order()) Row(path);
		}
		catch (IOException ex) { ErrorMessage(ex); }
		save.Pressed += () =>
		{
			var safe = new string(name.Text.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ').ToArray()).Trim();
			var parts = SelectedParts();
			if (parts.Length > AddInstancesAction.MaxCount)
			{
				info.Text = L("Araç en fazla 256 parça içerebilir.", "Maximum vehicle size is 256 parts.");
				return;
			}
			if (safe.Length == 0 || parts.Length == 0) { info.Text = L("Yapı seç ve isim gir", "Select a build and enter a name"); return; }
			var path = Path.Combine(LibraryPath, safe + ".veh");
			if (File.Exists(path)) { info.Text = L("Bu ad kullanılıyor", "Name already used"); return; }
			try
			{
				var raw = new Godot.Collections.Array();
				foreach (var part in parts) raw.Add(part.ToPayload());
				var bytes = GD.VarToBytes(raw);
				if (bytes.Length > 1048576) throw new InvalidDataException();
				File.WriteAllBytes(path + ".tmp", bytes);
				File.Move(path + ".tmp", path);
				Row(path);
				info.RemoveThemeColorOverride("font_color");
				info.Text = L("Kaydedildi", "Saved");
			}
			catch (Exception ex) { ErrorMessage(ex); }
		};
	}

	private sealed record PendingVehiclePlacement(
		string RequestId,
		int PlotId,
		string PlayerId,
		int[] SourceInstanceIds,
		Dictionary<long, long> BusRemap,
		Action<bool, string?>? OnConfirmed,
		ulong SubmittedAtMs);

	private static readonly object PendingPlacementsLock = new();
	private readonly List<PendingVehiclePlacement> _pendingPlacements = [];
	private readonly HashSet<string> _finishedRequestIds = new(StringComparer.Ordinal);
	private readonly Queue<string> _finishedRequestOrder = new();
	private bool _batchAppliedHooked;

	private void OnCorrelatedActionRejected(string actionId, string reason)
	{
		if (actionId is nameof(ParkPlotAction) or nameof(SetPlotSpawnedAction))
		{
			CancelFieldRequest();
			ShowFieldError(actionId == nameof(ParkPlotAction)
				? L("Araçları durdur, tüm koltukları boşalt. Alan sınırlarını ve çakışmaları kontrol et.", reason)
				: L("Düzenleme bitirilemedi. Alanı kontrol et.", reason));
			return;
		}
		if (!reason.StartsWith("[request:", StringComparison.Ordinal) || LocalPlot is not { } plot) return;
		var end = reason.IndexOf(']');
		if (end < 10) return;
		var requestId = reason[9..end];
		var message = reason[(end + 1)..].TrimStart();
		var player = GPlayers.Local?.Id ?? string.Empty;
		switch (actionId)
		{
			case nameof(AddInstancesAction): AddInstancesAction.NotifyRejected(plot.Id, player, requestId, message); break;
			case nameof(RemoveInstancesAction): RemoveInstancesAction.NotifyRejected(plot.Id, player, requestId, message); break;
			case nameof(SetPropertiesAction): SetPropertiesAction.NotifyRejected(plot.Id, player, requestId, message); break;
		}
	}

	private void ClearPendingVehicleRequests()
	{
		_queuedVehicle = null;
		CancelFieldRequest();
		lock (PendingPlacementsLock)
		{
			_pendingPlacements.Clear();
			_finishedRequestIds.Clear();
			_finishedRequestOrder.Clear();
		}
		if (_lateWorldLoadHooked) AddInstancesAction.BatchApplied -= OnLateWorldLoadBatchApplied;
		_lateWorldLoadHooked = false;
		_timedOutWorldLoadIds.Clear();
		_timedOutWorldLoadOrder.Clear();
	}

	private void EnsureBatchAppliedHook()
	{
		if (_batchAppliedHooked) return;
		_batchAppliedHooked = true;
		AddInstancesAction.BatchApplied += OnVehicleBatchApplied;
		AddInstancesAction.BatchRejected += OnVehicleBatchRejected;
	}

	private void CleanupTemplateHooks()
	{
		if (!_batchAppliedHooked) return;
		_batchAppliedHooked = false;
		AddInstancesAction.BatchApplied -= OnVehicleBatchApplied;
		AddInstancesAction.BatchRejected -= OnVehicleBatchRejected;
	}

	private void MarkRequestFinishedLocked(string requestId)
	{
		if (string.IsNullOrEmpty(requestId) || !_finishedRequestIds.Add(requestId)) return;
		_finishedRequestOrder.Enqueue(requestId);
		while (_finishedRequestOrder.Count > 64)
			_finishedRequestIds.Remove(_finishedRequestOrder.Dequeue());
	}

	private void TemplatesTick()
	{
		List<PendingVehiclePlacement>? timedOut = null;
		lock (PendingPlacementsLock)
		{
			if (_pendingPlacements.Count == 0) return;
			var now = Time.GetTicksMsec();
			for (var i = _pendingPlacements.Count - 1; i >= 0; i--)
			{
				if (now - _pendingPlacements[i].SubmittedAtMs > 5_000)
				{
					var exp = _pendingPlacements[i];
					timedOut ??= [];
					timedOut.Add(exp);
					MarkRequestFinishedLocked(exp.RequestId);
					_pendingPlacements.RemoveAt(i);
				}
			}
		}
		if (timedOut is null) return;
		foreach (var p in timedOut)
			p.OnConfirmed?.Invoke(false, L("Sunucu yerleştirme onayı zaman aşımına uğradı.", "Placement confirmation timed out."));
	}

	private void OnVehicleBatchRejected(int plotId, string playerId, string requestId, string reason)
	{
		if (string.IsNullOrEmpty(requestId)) return;
		PendingVehiclePlacement? matched = null;
		lock (PendingPlacementsLock)
		{
			var idx = _pendingPlacements.FindIndex(p => p.PlotId == plotId && p.PlayerId == playerId && string.Equals(p.RequestId, requestId, StringComparison.Ordinal));
			if (idx >= 0)
			{
				matched = _pendingPlacements[idx];
				_pendingPlacements.RemoveAt(idx);
			}
		}
		matched?.OnConfirmed?.Invoke(false, reason);
	}

	private void OnVehicleBatchApplied(int plotId, string playerId, string requestId, IReadOnlyList<(int SourceIndex, InstanceSpec Spec, int CreatedId)> created)
	{
		if (string.IsNullOrEmpty(requestId)) return;
		PendingVehiclePlacement? matched = null;
		lock (PendingPlacementsLock)
		{
			if (_finishedRequestIds.Contains(requestId))
			{
				// Late server arrival after timeout: never duplicate profile or re-fire UI callback.
				return;
			}
			var idx = _pendingPlacements.FindIndex(p => p.PlotId == plotId && p.PlayerId == playerId && string.Equals(p.RequestId, requestId, StringComparison.Ordinal));
			if (idx >= 0)
			{
				matched = _pendingPlacements[idx];
				_pendingPlacements.RemoveAt(idx);
				MarkRequestFinishedLocked(requestId);
			}
		}
		if (matched is null) return;
		if (created.Count != matched.SourceInstanceIds.Length)
		{
			if (LocalPlot is { } partialPlot && partialPlot.Id == plotId)
				_ = RollbackCreatedInstancesAsync(partialPlot, created.Select(c => c.CreatedId).ToArray());
			matched.OnConfirmed?.Invoke(false, L("Araç eksik yerleştirildi; geri alınıyor.", "Incomplete vehicle placement; rolling back."));
			return;
		}

		// Build EXACT oldSourceInstanceId -> newCreatedInstanceId map using server-ordered SourceIndex.
		var exactIdMap = new Dictionary<int, int>(created.Count);
		foreach (var (sourceIndex, _, createdId) in created)
		{
			if (sourceIndex >= 0 && sourceIndex < matched.SourceInstanceIds.Length)
			{
				var oldId = matched.SourceInstanceIds[sourceIndex];
				if (oldId >= 0) exactIdMap[oldId] = createdId;
			}
		}

		foreach (var (oldBus, newBus) in matched.BusRemap)
		{
			if (exactIdMap.Count > 0 && _controlGroups.TryGetProfile(oldBus, out var profile) && profile is not null)
			{
				_controlGroups.CloneProfile(oldBus, newBus, exactIdMap);
				SyncSeatControlGroups(newBus);
			}
		}
		if (LocalPlot is { } plot) HydrateControlGroupsFromPlot(plot);
		matched.OnConfirmed?.Invoke(created.Count > 0, created.Count > 0 ? null : L("Parça yerleştirilemedi.", "No parts could be placed."));
	}
}
