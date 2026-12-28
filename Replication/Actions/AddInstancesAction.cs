using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Scripts.Plots.Placement;
using EnsembleRoot.Sessions.Actions;
using Godot;
using Godot.Collections;
using Serilog;
using Serilog.Events;
using static EnsembleRoot.Sessions.Actions.ActionValidation;

namespace EnsembleRoot.Replication.Actions;

/// <summary>
///     Adds instances, with their properties, in one request (e.g., to place, paste, or load a build). They're placed
///     in order under the placement rules, so one that doesn't fit (anymore) is skipped and the rest still go.
/// </summary>
public readonly record struct AddInstancesAction(IReadOnlyList<InstanceSpec> Instances, string RequestId = "")
	: INetworkAction<AddInstancesAction>
{
	// Callers split larger builds into batches of this size
	public const int MaxCount = 256;
	public static bool HasTrailingRequestId => true;

	internal static void NotifyRejected(int plotId, string playerId, string requestId, string reason) =>
		BatchRejected?.Invoke(plotId, playerId, requestId, reason);

	/// <summary>Raised after Apply commits a batch on a plot with correlation RequestId and exact assigned instance IDs.</summary>
	public static event Action<int, string, string, IReadOnlyList<(int SourceIndex, InstanceSpec Spec, int CreatedId)>>? BatchApplied;

	/// <summary>Raised when server Validate rejects a placement batch so the requesting UI stays open and shows the real error.</summary>
	public static event Action<int, string, string, string>? BatchRejected;

	// Every peer builds each instance's scene, so a full batch costs about a third of a peer's token bucket
	private const int CountPerToken = 8;

	public static int GetTokenCost(Array<Variant> payload, ActionSource source) =>
		(payload.Count + CountPerToken - 1) / CountPerToken;

	public static AddInstancesAction FromPayload(Array<Variant> payload)
	{
		if (payload.Count > 0 && payload[^1].VariantType == Variant.Type.String)
		{
			var reqId = payload[^1].AsString();
			return new([.. payload.Take(payload.Count - 1).Select(static spec => InstanceSpec.FromPayload(spec.AsGodotArray<Variant>()))], reqId);
		}
		return new([.. payload.Select(static spec => InstanceSpec.FromPayload(spec.AsGodotArray<Variant>()))]);
	}

	public Array<Variant> ToPayload()
	{
		var arr = new Array<Variant>(Instances.Select(static spec => (Variant)spec.ToPayload()).ToArray());
		if (!string.IsNullOrEmpty(RequestId)) arr.Add(RequestId);
		return arr;
	}

	public ActionValidation Validate(ActionSource source)
	{
		if (source.Plot is not { IsSpawned: false } plot)
			return Reject("Plot not editable.");

		if (!source.IsHost && !source.CanModify(plot))
			return Reject("Player not the owner.");

		if (Instances.Count is 0 or > MaxCount)
			return Reject("Instance count invalid.");

		if (GPlotManager.GetHandleOrNull(plot.Id) is not { } handle)
			return Reject("Plot not found.");

		foreach (var spec in Instances)
		{
			if (GAssets.GetAsset(spec.AssetId) is not { } asset)
				return Reject("Asset not found.");

			if (!spec.Position.IsFinite() || !spec.Rotation.IsNormalized())
				return Reject("Transform invalid.");

			if (GdProperties.Check(asset.Source.Properties, spec.Properties) is { } reason)
				return Reject(reason);

			if (spec.Properties.ContainsKey(VehicleControlGroupStore.SeatPropertyName))
			{
				var rawJson = spec.Properties[VehicleControlGroupStore.SeatPropertyName].AsString();
				if (!string.IsNullOrWhiteSpace(rawJson) &&
				    !VehicleControlGroupStore.TryDeserializeProfile(rawJson, out _, out var cgErr))
					return Reject($"Invalid controlGroupsJson: {cgErr}");
			}
		}

		// Vehicle requests must fit as a whole before the first instance is added.
		if (RequestId.StartsWith("veh_", StringComparison.Ordinal))
		{
			if (IsLimitReached(plot.Instances.Count + Instances.Count - 1, plot.Instances.MaxCount))
				return Reject("Plot quota exceeded.");
			var batch = new ObbGrid();
			var counts = new System.Collections.Generic.Dictionary<int, int>();
			for (var i = 0; i < Instances.Count; i++)
			{
				var part = Instances[i];
				var (used, limit) = plot.Instances.Source.GetQuota(part.AssetId);
				counts.TryGetValue(part.AssetId, out var extra);
				if (IsLimitReached(used + extra, limit)) return Reject("Asset quota exceeded.");
				counts[part.AssetId] = extra + 1;
				var box = PlotPlacement.GetBox(part.AssetId, part.Position, part.Rotation);
				if (Evaluate(handle, part) != PlacementState.Valid || batch.Overlaps(box))
					return Reject("Vehicle placement obstructed or out of bounds.");
				batch.Add(i, box);
			}
			return Accept;
		}

		// Others may build first; whatever still fits goes
		if (!Instances.Any(spec => Evaluate(handle, spec) is PlacementState.Valid))
		{
			BatchRejected?.Invoke(plot.Id, source.PlayerId, RequestId, "No placement valid.");
			return Reject("No placement valid.");
		}
		return Accept;
	}

	public void Apply(ActionSource source)
	{
		var plot = source.Plot!;
		var handle = GPlotManager.GetHandle(plot.Id);

		var skipped = new List<PlacementState>();
		var created = new List<(int SourceIndex, InstanceSpec Spec, int CreatedId)>(Instances.Count);

		// Each one is placed against those before it, so overlaps and quotas within the batch hold too
		for (var idx = 0; idx < Instances.Count; idx++)
		{
			var spec = Instances[idx];
			if (Evaluate(handle, spec) is var state and not PlacementState.Valid)
			{
				skipped.Add(state);
				continue;
			}

			var added = plot.Instances.Add(spec.AssetId, spec.Position, spec.Rotation);
			var properties = added.Properties;

			foreach (var (key, value) in spec.Properties)
				properties.TryUpdate(key.AsString(), value);

			OpenWorldZoneManager.Shared.RegisterStructure(
				PlotHandle.GetZoneStructureId(plot.Id, added.Id),
				source.PlayerId,
				handle.OriginTransform * (spec.Position * GridToWorldScale),
				out _);
			created.Add((idx, spec, added.Id));
		}

		if (created.Count > 0)
			BatchApplied?.Invoke(plot.Id, source.PlayerId, RequestId, created);

		if (skipped is [])
			return;

		// Every peer skips the same ones, but it's news only to whoever placed them
		Log.Write(
			string.Equals(source.PlayerId, GPlayers.Local?.Id, StringComparison.Ordinal)
				? LogEventLevel.Warning
				: LogEventLevel.Debug,
			"Skipped {SkippedCount} of {Count} instance(s) that don't fit plot {PlotId}: {Reasons}",
			skipped.Count, Instances.Count, plot.Id,
			string.Join(
				", ",
				skipped.CountBy(Describe).Select(static pair =>
					string.Create(CultureInfo.InvariantCulture, $"{pair.Value} {pair.Key}"))));
	}

	private static PlacementState Evaluate(PlotHandle handle, InstanceSpec spec) =>
		PlotPlacement.Evaluate(handle, spec.AssetId, spec.Position, spec.Rotation);

	private static string Describe(PlacementState state) =>
		// ReSharper disable once SwitchExpressionHandlesSomeKnownEnumValuesWithExceptionInDefault
		state switch
		{
			PlacementState.OutOfBounds => "out of bounds",
			PlacementState.Overlapping => "overlapping",
			PlacementState.AssetQuotaMet => "over their asset's limit",
			PlacementState.PlotQuotaMet => "over the plot's limit",
			_ => throw new UnreachableException()
		};

	[ModuleInitializer]
	internal static void Register() => NetworkActionRegistry.Register<AddInstancesAction>();
}
