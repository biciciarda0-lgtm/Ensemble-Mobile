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
		var origin = handle.WorldToGrid(handle.BoundaryTransform.Origin);
		for (var i = -1; i < 81; i++)
		{
			var shift = i < 0 ? Vector3.Zero : new Vector3(MathF.Round(origin.X-parts[0].Position.X)+(i%9-4)*10,
				0, MathF.Round(origin.Z-parts[0].Position.Z)+(i/9-4)*10);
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
					if (PasteVehicle(parts)) CloseGarage();
					else info.Text = L("Boş alan veya uygun parça yok","No room or incompatible parts");
				}
				catch (Exception ex) { ErrorMessage(ex); }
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
