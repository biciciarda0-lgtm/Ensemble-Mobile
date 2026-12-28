using System.Runtime.CompilerServices;
using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Scripts.Plots.Placement;
using EnsembleRoot.Sessions.Actions;
using Godot;
using Godot.Collections;
using static EnsembleRoot.Sessions.Actions.ActionValidation;

namespace EnsembleRoot.Replication.Actions;

/// <summary>Moves one bounded selection as an atomic edit, preserving properties and IDs.</summary>
public readonly record struct MoveStructureAction(IReadOnlyList<InstanceReference> Instances, Vector3 Delta, int Turns, Quaternion Correction = default)
	: INetworkAction<MoveStructureAction>
{
	public const int MaxCount = 128;
	public static int GetTokenCost(Array<Variant> payload, ActionSource source) => 8 + payload.Count / 8;
	public static MoveStructureAction FromPayload(Array<Variant> payload) =>
		new([.. payload.Skip(payload[1].AsInt32() == 4 ? 3 : 2).Select(static x => InstanceReference.FromPayload(x.AsGodotArray<Variant>()))],
			payload[0].AsVector3(), payload[1].AsInt32(), payload[1].AsInt32() == 4 ? payload[2].AsQuaternion() : default);
	public Array<Variant> ToPayload() => Turns == 4
		? [Delta, Turns, Correction, .. Instances.Select(static x => (Variant)x.ToPayload())]
		: [Delta, Turns, .. Instances.Select(static x => (Variant)x.ToPayload())];

	public static (Vector3 Position, Quaternion Rotation) Destination(InstanceReference reference, Vector3 pivot, Vector3 delta, int turns, Quaternion correction = default)
	{
		var axis = turns switch { 2 or -2 => Vector3.Right, 3 or -3 => Vector3.Back, _ => Vector3.Up };
		var rotation = turns == 4 ? correction.Normalized() : new Quaternion(axis, Math.Sign(turns) * Mathf.Pi / 2);
		return (pivot + rotation * (reference.Position - pivot) + delta, (rotation * reference.Rotation).Normalized());
	}

	public ActionValidation Validate(ActionSource source)
	{
		if (source.Plot is not { IsSpawned: false } plot || (!source.IsHost && !source.CanModify(plot)))
			return Reject("Only the owner can move an editable structure.");
		if (Instances.Count is 0 or > MaxCount || !Delta.IsFinite() || Delta.LengthSquared() > 256 || Turns is < -3 or > 4 ||
		    (Turns == 4 && (!Correction.IsFinite() || !Correction.IsNormalized())))
			return Reject("Invalid move.");
		if (GPlotManager.GetHandleOrNull(plot.Id) is not { } handle)
			return Reject("Plot not found.");
		if (Instances.Any(i => handle.IsRetainedFieldInstance(i.Id))) return Reject("Structure is live.");
		var ids = Instances.Select(static x => x.Id).ToHashSet();
		if (ids.Count != Instances.Count || Instances.Any(x => x.Resolve(plot) is null))
			return Reject("Structure changed.");
		var candidates = new List<int>();
		var pivot = Instances[0].Position;
		foreach (var item in Instances)
		{
			var (position, rotation) = Destination(item, pivot, Delta, Turns, Correction);
			var box = PlotPlacement.GetBox(item.AssetId, position, rotation);
			if (!PlotPlacement.IsWithin(box, PlotPlacement.GetBounds(handle)) || !handle.CanBuildAgainstRetained(box))
				return Reject("Move outside plot.");
			candidates.Clear();
			handle.InstanceBoxes.Query(box, candidates);
			foreach (var id in candidates)
				if (!ids.Contains(id) && handle.InstanceBoxes.TryGet(id, out var obstacle) && box.Overlaps(obstacle))
					return Reject("Move overlaps another structure.");
		}
		return Accept;
	}

	public void Apply(ActionSource source)
	{
		var plot = source.Plot!;
		var originals = Instances.Select(x => x.Resolve(plot)).OfType<GdInstance>().ToArray();
		if (originals.Length != Instances.Count) return;
		var specs = originals.Select(x => (Reference: InstanceReference.From(x), Properties: x.Properties.GetAll())).ToArray();
		foreach (var spec in specs) plot.Instances.Remove(spec.Reference.Id);
		foreach (var (reference, properties) in specs)
		{
			var (position, rotation) = Destination(reference, Instances[0].Position, Delta, Turns, Correction);
			plot.Instances.AddAt(reference.AssetId, position, rotation, reference.Id).Properties.UpdateAll(properties);
			if (GPlotManager.GetHandleOrNull(plot.Id) is { } handle)
				OpenWorldZoneManager.Shared.MoveStructure(
					PlotHandle.GetZoneStructureId(plot.Id, reference.Id),
					handle.OriginTransform * (position * GridToWorldScale));
		}
	}

	[ModuleInitializer]
	internal static void Register() => NetworkActionRegistry.Register<MoveStructureAction>();
}
