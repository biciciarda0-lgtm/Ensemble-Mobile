#if TOOLS
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Ui.Mobile;
using Godot;

namespace EnsembleRoot.Validation;

public partial class Presets610 : RefCounted
{
	public int Verify()
	{
		var valid = 0;
		foreach (var template in VehicleTemplateLibrary.All)
		{
			var parts = template.Build(Vector3.Zero);
			var seats = parts.Where(p => p.AssetId == 14).ToArray();
			if (seats.Length != 1 || parts.Any(p => p.AssetId == 13)) return -1;
			var json = seats[0].Properties[VehicleControlGroupStore.SeatPropertyName].AsString();
			if (!VehicleControlGroupStore.TryDeserializeProfile(json, out var profile, out var err) || !profile!.Groups.Any())
			{
				GD.PushError($"{template.Id} {err}");
				return -2;
			}
			foreach (var part in parts.Where(p => p.AssetId is 200 or 202))
			{
				var ratio = part.Properties["ratio"].AsDouble();
				if (!double.IsFinite(ratio) || ratio <= 0 || part.Properties["capacityNm"].AsDouble() <= 0) return -3;
			}
			GD.Print($"PRESET610 {template.Id} parts={parts.Count}");
			valid++;
		}
		return valid;
	}
}
#endif
