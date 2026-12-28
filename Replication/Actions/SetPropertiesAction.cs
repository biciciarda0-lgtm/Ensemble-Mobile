using System.Runtime.CompilerServices;
using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Sessions.Actions;
using Godot;
using Godot.Collections;
using static EnsembleRoot.Sessions.Actions.ActionValidation;

namespace EnsembleRoot.Replication.Actions;

/// <remarks>Only existing properties can be set, and only to values of the same type.</remarks>
public readonly record struct SetPropertiesAction(IReadOnlyList<PropertyEdit> Edits, string RequestId = "")
	: INetworkAction<SetPropertiesAction>
{
	public const int MaxCount = 256;
	public static bool HasTrailingRequestId => true;

	internal static void NotifyRejected(int plotId, string playerId, string requestId, string reason) =>
		PropertiesRejected?.Invoke(plotId, playerId, requestId, reason);

	/// <summary>Raised on validation failure with exact correlation RequestId so edits roll back cleanly.</summary>
	public static event Action<int, string, string, string>? PropertiesRejected;

	/// <summary>Raised after Apply commits property edits with correlation RequestId and updated instance IDs.</summary>
	public static event Action<int, string, string, IReadOnlyList<int>>? PropertiesApplied;

	// As cheap as removals, so a marquee selection can be edited at once
	private const int CountPerToken = 16;

	public static int GetTokenCost(Array<Variant> payload, ActionSource source) =>
		(payload.Count + CountPerToken - 1) / CountPerToken;

	public static SetPropertiesAction FromPayload(Array<Variant> payload)
	{
		if (payload.Count > 0 && payload[^1].VariantType == Variant.Type.String)
		{
			var reqId = payload[^1].AsString();
			return new([.. payload.Take(payload.Count - 1).Select(static edit => PropertyEdit.FromPayload(edit.AsGodotArray<Variant>()))], reqId);
		}
		return new([.. payload.Select(static edit => PropertyEdit.FromPayload(edit.AsGodotArray<Variant>()))]);
	}

	public Array<Variant> ToPayload()
	{
		var arr = new Array<Variant>(Edits.Select(static edit => (Variant)edit.ToPayload()).ToArray());
		if (!string.IsNullOrEmpty(RequestId)) arr.Add(RequestId);
		return arr;
	}

	public ActionValidation Validate(ActionSource source)
	{
		if (source.Plot is not { IsSpawned: false } plot)
		{
			PropertiesRejected?.Invoke(source.Plot?.Id ?? -1, source.PlayerId, RequestId, "Plot not editable.");
			return Reject("Plot not editable.");
		}

		if (!source.IsHost && !source.CanModify(plot))
		{
			PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, "Player not the owner.");
			return Reject("Player not the owner.");
		}

		if (Edits.Count is 0 or > MaxCount)
		{
			PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, "Edit count invalid.");
			return Reject("Edit count invalid.");
		}

		if (GPlotManager.GetHandleOrNull(plot.Id) is { } handle && Edits.Any(i => handle.IsRetainedFieldInstance(i.Instance.Id)))
			return Reject("Finish editing or select the live vehicle first.");

		var isAnyFound = false;

		foreach (var edit in Edits)
		{
			if (edit.Properties.Count is 0)
			{
				PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, "No properties.");
				return Reject("No properties.");
			}

			// Others may remove some first; the rest still change
			if (edit.Instance.Resolve(plot) is not { } instance)
				continue;

			if (GdProperties.Check(instance.Properties.Source.All, edit.Properties) is { } reason)
			{
				PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, reason);
				return Reject(reason);
			}

			if (edit.Properties.ContainsKey(VehicleControlGroupStore.SeatPropertyName))
			{
				if (!instance.Properties.Source.All.ContainsKey("hasControls"))
				{
					const string msg = "controlGroupsJson can only be edited on a control seat.";
					PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, msg);
					return Reject(msg);
				}

				var rawJson = edit.Properties[VehicleControlGroupStore.SeatPropertyName].AsString();
				if (!string.IsNullOrWhiteSpace(rawJson))
				{
					if (!VehicleControlGroupStore.TryDeserializeProfile(rawJson, out var profile, out var cgErr) || profile is null)
					{
						var msg = $"Invalid controlGroupsJson: {cgErr}";
						PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, msg);
						return Reject(msg);
					}

					var seatBus = instance.Properties.Source.All.ContainsKey("controlBus")
						? instance.Properties.GetValue("controlBus").AsInt64()
						: 0;
					if (seatBus < -1)
					{
						const string msg = "Invalid seat controlBus.";
						PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, msg);
						return Reject(msg);
					}

					foreach (var grp in profile.Groups)
					{
						foreach (var targetId in grp.TargetInstanceIds)
						{
							var targetInst = plot.Instances.GetInstance(targetId);
							if (targetInst is null)
							{
								var msg = $"Control target {targetId} does not exist on this plot.";
								PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, msg);
								return Reject(msg);
							}

							var targetBus = targetInst.Properties.Source.All.ContainsKey("controlBus")
								? targetInst.Properties.GetValue("controlBus").AsInt64()
								: 0;
							if (seatBus > 0 && targetBus > 0 && targetBus != seatBus)
							{
								var msg = $"Control target {targetId} belongs to a different vehicle.";
								PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, msg);
								return Reject(msg);
							}
						}
					}
				}
			}

			isAnyFound = true;
		}

		if (isAnyFound)
			return Accept;

		PropertiesRejected?.Invoke(plot.Id, source.PlayerId, RequestId, "Instances not found.");
		return Reject("Instances not found.");
	}

	public void Apply(ActionSource source)
	{
		var plot = source.Plot!;
		var updatedIds = new List<int>(Edits.Count);

		foreach (var edit in Edits)
		{
			if (edit.Instance.Resolve(plot) is not { } inst) continue;
			inst.Properties.UpdateAll(edit.Properties);
			if (GPlotManager.GetHandleOrNull(plot.Id) is { } edited) edited.LastBuildActivity = Godot.Time.GetTicksMsec();
			updatedIds.Add(inst.Id);
		}

		if (updatedIds.Count > 0)
			PropertiesApplied?.Invoke(plot.Id, source.PlayerId, RequestId, updatedIds);
	}

	[ModuleInitializer]
	internal static void Register() => NetworkActionRegistry.Register<SetPropertiesAction>();
}
