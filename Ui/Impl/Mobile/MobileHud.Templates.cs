using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Plots.Placement;
using EnsembleRoot.Tooling.Tools;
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

	private bool PasteVehicle(InstanceSpec[] parts)
	{
		if (parts.Length is 0 or > 128 || !CanEditWorkshop || ToolCommon.LocalHandle is not { } handle ||
		    LocalPlot is not { } plot || plot.Instances.MaxCount >= 0 &&
		    plot.Instances.Count + parts.Length > plot.Instances.MaxCount) return false;
		foreach (var same in parts.GroupBy(p => p.AssetId))
		{
			if (GAssets.GetAsset(same.Key) == null) return false;
			var (used,limit) = plot.Instances.Source.GetQuota(same.Key);
			if (IsLimitReached(used + same.Count() - 1,limit)) return false;
		}
		var remap = new Dictionary<long,long>();
		var occupied = plot.Instances.GetAll().Select(Bus).ToHashSet();
		foreach (var part in parts)
		{
			if (GAssets.GetAsset(part.AssetId) == null || !part.Position.IsFinite() ||
			    !part.Rotation.IsFinite() || !part.Rotation.IsNormalized()) return false;
			if (!part.Properties.TryGetValue("controlBus",out var value) || value.AsInt64() <= 0) continue;
			if (!remap.TryGetValue(value.AsInt64(),out var next))
			{
				do next = Random.Shared.Next(1,int.MaxValue); while (!occupied.Add(next));
				remap[value.AsInt64()] = next;
			}
			part.Properties["controlBus"] = next;
		}
		var bounds = PlotPlacement.GetBounds(handle);
		var origin = handle.WorldToGrid(handle.BoundaryTransform.Origin);
		var rawBoxes = parts.Select(part => PlotPlacement.GetBox(part.AssetId,part.Position,part.Rotation)).ToArray();
		var minWorldY = rawBoxes.Min(box => box.Center.Y - box.Envelope.Y);
		var liftY = MathF.Max(0f, (bounds.Position.Y - minWorldY) / GridToWorldScale);
		foreach (var i in Enumerable.Range(-1,82).OrderBy(i => i < 0 ? -1 : Math.Abs(i%9-4)+Math.Abs(i/9-4)))
		{
			var shift = i < 0
				? new Vector3(0, liftY, 0)
				: new Vector3(MathF.Round(origin.X-parts[0].Position.X)+(i%9-4)*10,
					liftY, MathF.Round(origin.Z-parts[0].Position.Z)+(i/9-4)*10);
			var placed = parts.Select(part => part with { Position = part.Position + shift }).ToArray();
			if (placed.Any(part => PlotPlacement.Evaluate(handle,part.AssetId,part.Position,part.Rotation) != PlacementState.Valid)) continue;
			var boxes = placed.Select(part => PlotPlacement.GetBox(part.AssetId,part.Position,part.Rotation)).ToArray();
			if (boxes.SelectMany((a,index) => boxes.Skip(index+1).Select(a.Overlaps)).Any(x => x)) return false;
			GToolManager.UndoRedo.Paste(placed);
			return true;
		}
		return false;
	}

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
		var name = new LineEdit { PlaceholderText=L("Araç adı","Vehicle name"), MaxLength=32, SizeFlagsHorizontal=Control.SizeFlags.ExpandFill };
		header.AddChild(name);
		var save = MakeButton(L("Kaydet","Save"),140,64,AccentBg);
		header.AddChild(save);
		var close = MakeButton(L("Kapat","Close"),120,64,ButtonBg);
		close.Pressed += CloseGarage;
		header.AddChild(close);
		var info = new Label { Text=L("Kaldırıcı ile yapıyı seç • Sonra kaydet","Select a structure with Lift, then save") };
		col.AddChild(info);
		var preview = new Control { CustomMinimumSize = new Vector2(420,138), Visible=false };
		col.AddChild(preview);
		InstanceSpec[] chosen = [];
		preview.Draw += () =>
		{
			if (chosen.Length == 0) return;
			// Orthographic diagram of the actual transformed part boundaries.
			Vector2 Map(Vector3 a) => new(a.X-a.Z,(a.X+a.Z)*.44f-a.Y);
			var shapes = chosen.Select(a => (a.AssetId, Box:PlotPlacement.GetBox(a.AssetId,a.Position,a.Rotation))).ToArray();
			var region = new Rect2(Map(shapes[0].Box.Center), Vector2.Zero);
			var tiles = shapes.OrderBy(t=>t.Box.Center.Dot(new Vector3(1,1,1))).Select(t =>
			{
				var vertices = new Vector2[8];
				for (int i=0;i<8;i++)
				{
					var e=t.Box.Envelope;
					vertices[i]=Map(t.Box.Center+new Vector3((i&1)==0?-e.X:e.X,(i&2)==0?-e.Y:e.Y,(i&4)==0?-e.Z:e.Z));
					region=region.Expand(vertices[i]);
				}
				return (t.AssetId,vertices);
			}).ToArray();
			var scale=MathF.Min(600/MathF.Max(.01f,region.Size.X),130/MathF.Max(.01f,region.Size.Y));
			foreach (var (id,v) in tiles)
			{
				Vector2 At(int n) => preview.Size*.5f+(v[n]-region.GetCenter())*scale;
				var tint=id switch { >=120 and <=126=>new Color(.29f,.39f,.5f),13 or 15=>Colors.Gold,_=>Colors.Aquamarine };
				preview.DrawColoredPolygon([At(1),At(3),At(7),At(5)],tint.Darkened(.42f));
				preview.DrawColoredPolygon([At(4),At(5),At(7),At(6)],tint.Darkened(.22f));
				preview.DrawColoredPolygon([At(2),At(3),At(7),At(6)],tint);
			}
		};
		var insert = MakeButton(L("Yerleştir","Place"),220,64,AccentBg);
		insert.Visible=false;
		insert.Pressed += () =>
		{
			if (PasteVehicle(chosen)) CloseGarage();
			else info.Text = L("Boş alan veya uygun parça yok","No room or incompatible parts");
		};
		col.AddChild(insert);
		var scroll = new ScrollContainer { SizeFlagsVertical=Control.SizeFlags.ExpandFill };
		col.AddChild(scroll);
		var list = new VBoxContainer { SizeFlagsHorizontal=Control.SizeFlags.ExpandFill };
		scroll.AddChild(list);
		void ErrorMessage(Exception ex)
		{
			Log.Warning(ex,"Vehicle template failed");
			info.Text = L("Dosya okunamadı veya yazılamadı","Unable to read or write file");
		}
		void Row(string path)
		{
			var row = MakeButton(Path.GetFileNameWithoutExtension(path),420,72,ButtonBg);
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
						return new InstanceSpec(v[0].AsInt32(),v[1].AsVector3(),v[2].AsQuaternion(),v[3].AsGodotDictionary());
					}).ToArray();
					if (parts.Any(a => GAssets.GetAsset(a.AssetId)==null || !a.Position.IsFinite() ||
					    !a.Rotation.IsFinite() || !a.Rotation.IsNormalized())) throw new InvalidDataException();
					chosen=parts;
					info.Text = row.Text+"   ·   "+parts.Length;
					insert.Visible=preview.Visible=true;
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
				info.Text = $"{title}  ·  {chosen.Length}  —  {desc}";
				insert.Visible = preview.Visible = true;
				preview.QueueRedraw();
			};
		}
		try
		{
			Directory.CreateDirectory(LibraryPath);
			foreach (var path in Directory.EnumerateFiles(LibraryPath,"*.veh").Order()) Row(path);
		}
		catch (IOException ex) { ErrorMessage(ex); }
		save.Pressed += () =>
		{
			var safe = new string(name.Text.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ').ToArray()).Trim();
			var parts = SelectedParts();
			if (safe.Length == 0 || parts.Length == 0) { info.Text=L("Yapı seç ve isim gir","Select a build and enter a name"); return; }
			var path = Path.Combine(LibraryPath,safe+".veh");
			if (File.Exists(path)) { info.Text=L("Bu ad kullanılıyor","Name already used"); return; }
			try
			{
				var raw = new Godot.Collections.Array();
				foreach (var part in parts) raw.Add(part.ToPayload());
				File.WriteAllBytes(path+".tmp",GD.VarToBytes(raw));
				File.Move(path+".tmp",path);
				Row(path);
				info.Text = L("Kaydedildi","Saved");
			}
			catch (Exception ex) { ErrorMessage(ex); }
		};
	}
}
