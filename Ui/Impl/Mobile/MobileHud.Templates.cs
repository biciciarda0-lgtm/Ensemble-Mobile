using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Plots.Placement;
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

	private bool PasteVehicle(InstanceSpec[] parts, int[]? sourceIds, Action<bool, string?>? onConfirmed, out string? errorReason)
	{
		errorReason = null;
		if (parts.Length == 0)
		{
			errorReason = L("Yerleştirilecek parça seçilmedi.", "No parts selected to place.");
			return false;
		}
		if (parts.Length > 128)
		{
			errorReason = L($"Parça sınırı aşıldı ({parts.Length}/128).", $"Part limit exceeded ({parts.Length}/128).");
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
			var oldBus = part.Properties.TryGetValue("controlBus", out var value) ? value.AsInt64() : 0L;
			if (oldBus < 0) continue;
			if (!remap.TryGetValue(oldBus, out var next))
			{
				do next = Random.Shared.Next(1, int.MaxValue); while (!occupied.Add(next));
				remap[oldBus] = next;
			}
			part.Properties["controlBus"] = next;
		}

		var bounds = PlotPlacement.GetBounds(handle);
		var origin = handle.WorldToGrid(handle.BoundaryTransform.Origin);
		var rawBoxes = parts.Select(part => PlotPlacement.GetBox(part.AssetId, part.Position, part.Rotation)).ToArray();
		var minWorldY = rawBoxes.Min(box => box.Center.Y - box.Envelope.Y);
		var liftY = MathF.Max(0f, (bounds.Position.Y - minWorldY) / GridToWorldScale);
		var sawOutOfBounds = false;
		var sawOverlap = false;
		var sawQuota = false;

		foreach (var i in Enumerable.Range(-1, 82).OrderBy(i => i < 0 ? -1 : Math.Abs(i % 9 - 4) + Math.Abs(i / 9 - 4)))
		{
			var shift = i < 0
				? new Vector3(0, liftY, 0)
				: new Vector3(
					MathF.Round(origin.X - parts[0].Position.X) + (i % 9 - 4) * 10,
					liftY,
					MathF.Round(origin.Z - parts[0].Position.Z) + (i / 9 - 4) * 10);
			var placed = parts.Select(part => part with { Position = part.Position + shift }).ToArray();
			PlacementState firstFailure = PlacementState.Valid;
			foreach (var part in placed)
			{
				var state = PlotPlacement.Evaluate(handle, part.AssetId, part.Position, part.Rotation);
				if (state != PlacementState.Valid)
				{
					firstFailure = state;
					break;
				}
			}
			if (firstFailure != PlacementState.Valid)
			{
				if (firstFailure == PlacementState.OutOfBounds) sawOutOfBounds = true;
				else if (firstFailure == PlacementState.Overlapping) sawOverlap = true;
				else sawQuota = true;
				continue;
			}

			var boxes = placed.Select(part => PlotPlacement.GetBox(part.AssetId, part.Position, part.Rotation)).ToArray();
			for (var a = 0; a < boxes.Length; a++)
			{
				for (var b = a + 1; b < boxes.Length; b++)
				{
					if (boxes[a].Overlaps(boxes[b]))
					{
						errorReason = L(
							$"Şablon içi çakışma: #{placed[a].AssetId} ve #{placed[b].AssetId}.",
							$"Self-overlap inside template: #{placed[a].AssetId} and #{placed[b].AssetId}.");
						Log.Warning("PasteVehicle self-overlap between index {A} (#{IdA}) and index {B} (#{IdB})",
							a, placed[a].AssetId, b, placed[b].AssetId);
						return false;
					}
				}
			}

			// Submit with unique RequestId; keep menu open until server confirms BatchApplied or rejects/times out.
			EnsureBatchAppliedHook();
			var requestId = Guid.NewGuid().ToString("N");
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

		errorReason = sawQuota
			? L("Parça veya saha kotası yetersiz.", "Asset or plot quota exceeded.")
			: sawOverlap
				? L("Sahada araç için çakışmayan boş alan bulunamadı.", "No non-overlapping free space found on the plot.")
				: sawOutOfBounds
					? L("Araç saha sınırları dışına taşıyor.", "Vehicle exceeds plot boundaries.")
					: L("Yerleştirme doğrulanamadı.", "Placement validation failed.");
		return false;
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
			}, out var reason))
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
					if (raw.Count is 0 or > 128) throw new InvalidDataException();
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
				var floorY = ToolCommon.LocalHandle is { } h ? PlotPlacement.GetBounds(h).Position.Y / GridToWorldScale : 0f;
				chosen = capturedPreset.Build(new Vector3(0, floorY, 0)).ToArray();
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
			if (safe.Length == 0 || parts.Length == 0) { info.Text = L("Yapı seç ve isim gir", "Select a build and enter a name"); return; }
			var path = Path.Combine(LibraryPath, safe + ".veh");
			if (File.Exists(path)) { info.Text = L("Bu ad kullanılıyor", "Name already used"); return; }
			try
			{
				var raw = new Godot.Collections.Array();
				foreach (var part in parts) raw.Add(part.ToPayload());
				File.WriteAllBytes(path + ".tmp", GD.VarToBytes(raw));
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
			if (_controlGroups.TryGetProfile(oldBus, out var profile) && profile is not null)
			{
				_controlGroups.CloneProfile(oldBus, newBus, exactIdMap);
				SyncSeatControlGroups(newBus);
			}
		}
		if (LocalPlot is { } plot) HydrateControlGroupsFromPlot(plot);
		matched.OnConfirmed?.Invoke(created.Count > 0, created.Count > 0 ? null : L("Parça yerleştirilemedi.", "No parts could be placed."));
	}
}
