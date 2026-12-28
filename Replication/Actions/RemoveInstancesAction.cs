using System.Runtime.CompilerServices;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Sessions.Actions;
using Godot;
using Godot.Collections;
using static EnsembleRoot.Sessions.Actions.ActionValidation;

namespace EnsembleRoot.Replication.Actions;

public readonly record struct RemoveInstancesAction(IReadOnlyList<InstanceReference> Instances, string RequestId = "")
	: INetworkAction<RemoveInstancesAction>
{
	public const int MaxCount = 256;
	public static bool HasTrailingRequestId => true;

	internal static void NotifyRejected(int plotId, string playerId, string requestId, string reason) =>
		RemoveRejected?.Invoke(plotId, playerId, requestId, reason);

	/// <summary>Raised after Apply commits removals with correlation RequestId and the exact removed instance IDs.</summary>
	public static event Action<int, string, string, IReadOnlyList<int>>? BatchRemoved;

	/// <summary>Raised when server Validate rejects a removal batch so rollbacks never report false success.</summary>
	public static event Action<int, string, string, string>? RemoveRejected;

	// A full batch costs a sixth of a peer's token bucket, so one marquee can delete a few thousand instances
	private const int CountPerToken = 16;

	public static int GetTokenCost(Array<Variant> payload, ActionSource source) =>
		(payload.Count + CountPerToken - 1) / CountPerToken;

	public static RemoveInstancesAction FromPayload(Array<Variant> payload)
	{
		if (payload.Count > 0 && payload[^1].VariantType == Variant.Type.String)
		{
			var reqId = payload[^1].AsString();
			return new([.. payload.Take(payload.Count - 1).Select(static reference => InstanceReference.FromPayload(reference.AsGodotArray<Variant>()))], reqId);
		}
		return new([.. payload.Select(static reference => InstanceReference.FromPayload(reference.AsGodotArray<Variant>()))]);
	}

	public Array<Variant> ToPayload()
	{
		var arr = new Array<Variant>(Instances.Select(static reference => (Variant)reference.ToPayload()).ToArray());
		if (!string.IsNullOrEmpty(RequestId)) arr.Add(RequestId);
		return arr;
	}

	public ActionValidation Validate(ActionSource source)
	{
		if (source.Plot is not { IsSpawned: false } plot)
		{
			RemoveRejected?.Invoke(source.Plot?.Id ?? -1, source.PlayerId, RequestId, "Plot not editable.");
			return Reject("Plot not editable.");
		}

		if (!source.IsHost && !source.CanModify(plot))
		{
			RemoveRejected?.Invoke(plot.Id, source.PlayerId, RequestId, "Player not the owner.");
			return Reject("Player not the owner.");
		}

		if (Instances.Count is 0 or > MaxCount)
		{
			RemoveRejected?.Invoke(plot.Id, source.PlayerId, RequestId, "Instance count invalid.");
			return Reject("Instance count invalid.");
		}

		if (GPlotManager.GetHandleOrNull(plot.Id) is { } handle && Instances.Any(i => handle.IsRetainedFieldInstance(i.Id)))
			return Reject("Finish editing or select the live vehicle first.");

		// Others may remove some first; the rest still go
		if (Instances.Any(reference => reference.Resolve(plot) is not null))
			return Accept;

		RemoveRejected?.Invoke(plot.Id, source.PlayerId, RequestId, "Instances not found.");
		return Reject("Instances not found.");
	}

	public void Apply(ActionSource source)
	{
		var plot = source.Plot!;
		var removed = new List<int>(Instances.Count);

		// Resolving each one also skips duplicates
		foreach (var reference in Instances)
		{
			if (reference.Resolve(plot) is not null)
			{
				plot.Instances.Remove(reference.Id);
				OpenWorldZoneManager.Shared.UnregisterStructure(PlotHandle.GetZoneStructureId(plot.Id, reference.Id));
				removed.Add(reference.Id);
			}
		}

		if (removed.Count > 0)
			BatchRemoved?.Invoke(plot.Id, source.PlayerId, RequestId, removed);
	}

	[ModuleInitializer]
	internal static void Register() => NetworkActionRegistry.Register<RemoveInstancesAction>();
}
