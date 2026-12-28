using System.Runtime.CompilerServices;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Sessions.Actions;
using Godot;
using Godot.Collections;
using static EnsembleRoot.Sessions.Actions.ActionValidation;
using Pose = EnsembleRoot.Scripts.Plots.PlotHandle.ParkedPose;

namespace EnsembleRoot.Replication.Actions;

// Requests carry only identity and epoch. Only the server supplies the snapshot.
// Every peer switches from the same live creation to the same static transforms.
public sealed class ParkPlotAction(int plotId, int epoch) : INetworkAction<ParkPlotAction>
{
	private Pose[]? _poses;

	public static int GetTokenCost(Array<Variant> payload, ActionSource source) =>
		25 + (source.Plot?.Instances.Count ?? 0) / 32;

	public static ParkPlotAction FromPayload(Array<Variant> payload)
	{
		if (payload.Count != (GSessionManager.IsServer ? 2 : 4) ||
		    payload[0].VariantType != Variant.Type.Int || payload[1].VariantType != Variant.Type.Int)
			throw new ArgumentException("Invalid park request.");
		var action = new ParkPlotAction(payload[0].AsInt32(), payload[1].AsInt32());
		if (payload.Count == 2) return action;
		var ids = payload[2].AsInt32Array();
		var data = payload[3].AsFloat32Array();
		if (data.Length != 7L * ids.Length) throw new ArgumentException("Invalid park snapshot.");
		action._poses = new Pose[ids.Length];
		for (var i = 0; i < ids.Length; ++i)
		{
			var j = 7 * i;
			action._poses[i] = new(ids[i], new(data[j], data[j+1], data[j+2]),
				new(data[j+3], data[j+4], data[j+5], data[j+6]));
		}
		return action;
	}

	public Array<Variant> ToPayload()
	{
		if (_poses is not { } poses) return [plotId, epoch];
		var ids = new int[poses.Length];
		var data = new float[7 * poses.Length];
		for (var i = 0; i < poses.Length; ++i)
		{
			var (id, p, q) = poses[i];
			ids[i] = id;
			var j = i * 7;
			data[j] = p.X; data[j+1] = p.Y; data[j+2] = p.Z;
			data[j+3] = q.X; data[j+4] = q.Y; data[j+5] = q.Z; data[j+6] = q.W;
		}
		return [plotId, epoch, Variant.From(ids), Variant.From(data)];
	}

	public ActionValidation Validate(ActionSource source)
	{
		if (source.Plot is not { IsSpawned: true } plot || plot.Id != plotId ||
		    (!source.IsHost && !source.CanModify(plot)) ||
		    GPlotManager.GetHandleOrNull(plotId) is not { Creation: not null } handle)
			return Reject("Plot unavailable or not owned.");
		if (!GSessionManager.IsServer)
			return _poses != null && handle.CanApplyParkedPoses(_poses) ? Accept : Reject("Invalid park snapshot.");
		if (_poses != null || epoch != handle.SimulationEpoch)
			return Reject("Simulation changed.");
		if (!handle.TryGetParkedPoses(out var snapshot))
			return Reject("Stop and leave all vehicles. Check plot bounds and clearance.");
		_poses = snapshot;
		return Accept;
	}

	public void Apply(ActionSource source)
	{
		GPlotManager.GetHandle(plotId).ApplyParkedPoses(_poses!);
	}

	[ModuleInitializer]
	internal static void Register() => NetworkActionRegistry.Register<ParkPlotAction>();
}
