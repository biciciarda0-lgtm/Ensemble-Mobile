using Godot;

namespace EnsembleRoot.Scripts.Plots.Placement;

public enum PlacementState : byte
{
	Valid,
	OutOfBounds,
	Overlapping,
	AssetQuotaMet,
	PlotQuotaMet
}

/// <summary>Placement rules shared by previews and authoritative validation, in a plot's local space.</summary>
public static class PlotPlacement
{
	public static PlacementState Evaluate(PlotHandle plot, int assetId, Vector3 gridPosition, Quaternion rotation)
	{
		var box = GetBox(assetId, gridPosition, rotation);

		if (!IsWithin(box, GetBounds(plot)))
			return PlacementState.OutOfBounds;

		// The enclosing local AABB alone over-accepts corners of rotated plots.
		if (OpenWorldFreeBuildEnabled && !PlotHandle.IsStreaming)
		{
			var world = plot.GridToWorld(gridPosition, rotation);
			var worldBox = Obb.From(GAssetManager.GetBoundary(assetId), world);
			if (!OpenWorldZoneManager.IsWithinOpenWorld(world.Origin) ||
			    !IsWithin(worldBox, OpenWorldZoneManager.GetOpenWorldBounds()))
				return PlacementState.OutOfBounds;
		}

		if (plot.InstanceBoxes.Overlaps(box) || !plot.CanBuildAgainstRetained(box))
			return PlacementState.Overlapping;

		var instances = GPlots.GetPlot(plot.Id)!.Instances.Source;
		var (count, maxCount) = instances.GetQuota(assetId);

		if (IsLimitReached(count, maxCount))
			return PlacementState.AssetQuotaMet;

		return IsLimitReached(instances.Count, instances.MaxCount) ? PlacementState.PlotQuotaMet : PlacementState.Valid;
	}

	public static Obb GetBox(int assetId, Vector3 gridPosition, Quaternion rotation) =>
		Obb.From(
			GAssetManager.GetBoundary(assetId),
			new Transform3D(new Basis(rotation), gridPosition * GridToWorldScale));

	/// <summary>When enabled, field plots allow free building across the full 3000 x 3000 m open world.</summary>
	public static bool OpenWorldFreeBuildEnabled { get; set; } = true;

	/// <summary>Returns the authoritative bounds in the plot's local coordinate space.</summary>
	public static Aabb GetBounds(PlotHandle plot)
	{
		// Transform world-space open-world limits into the plot's local space so rotated or offset
		// field frames validate accurately against terrain and world boundaries.
		if (OpenWorldFreeBuildEnabled && !PlotHandle.IsStreaming)
			return TransformAabb(OpenWorldZoneManager.GetOpenWorldBounds(), plot.OriginTransform.AffineInverse());

		var min = plot.OriginTransform.AffineInverse() * plot.BoundaryTransform.Origin - plot.BoundarySize / 2;
		min.Y = MathF.Max(min.Y, 0);

		return new Aabb(min, plot.BoundarySize);
	}

	public static Aabb TransformAabb(Aabb aabb, Transform3D transform)
	{
		var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
		var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
		var start = aabb.Position;
		var end = aabb.End;
		for (var i = 0; i < 8; i++)
		{
			var corner = new Vector3(
				(i & 1) == 0 ? start.X : end.X,
				(i & 2) == 0 ? start.Y : end.Y,
				(i & 4) == 0 ? start.Z : end.Z);
			var mapped = transform * corner;
			min = min.Min(mapped);
			max = max.Max(mapped);
		}
		return new Aabb(min, max - min);
	}

	/// <summary>
	///     Queries the actual terrain collision geometry directly beneath (worldXZ.X, worldXZ.Z).
	///     Returns null when outside the physics tree or if no terrain collider is hit.
	/// </summary>
	public static float? SampleTerrainHeight(
		Node3D? context,
		Vector3 worldXZ,
		float searchTopY = OpenWorldZoneManager.MaxBuildAltitudeMeters,
		float searchBottomY = OpenWorldZoneManager.MinBuildAltitudeMeters)
	{
		if (context is null || !GodotObject.IsInstanceValid(context) || !context.IsInsideTree() || !Engine.IsInPhysicsFrame())
			return null;
		var space = context.GetWorld3D()?.DirectSpaceState;
		if (space is null)
			return null;

		using var query = PhysicsRayQueryParameters3D.Create(
			new Vector3(worldXZ.X, searchTopY, worldXZ.Z),
			new Vector3(worldXZ.X, searchBottomY, worldXZ.Z),
			PhysicsLayers.World);
		var hit = space.IntersectRay(query);
		if (hit.Count == 0 || !hit.TryGetValue("position", out var posVariant))
			return null;
		var pos = posVariant.AsVector3();
		return pos.IsFinite() ? pos.Y : null;
	}

	/// <summary>Snaps a local grid placement position onto the real terrain collision surface in mountainous/sloped areas.</summary>
	public static bool TrySnapGridPositionToTerrain(
		PlotHandle plot, Vector3 gridPosition, int assetId, Quaternion rotation, out Vector3 snappedGridPosition)
	{
		snappedGridPosition = gridPosition;
		var worldPos = plot.OriginTransform * (gridPosition * GridToWorldScale);
		if (SampleTerrainHeight(plot, worldPos) is not { } terrainY)
			return false;

		var localFloor = (plot.OriginTransform.AffineInverse() * new Vector3(worldPos.X, terrainY, worldPos.Z)).Y;
		var box = GetBox(assetId, Vector3.Zero, rotation);
		var restingGridY = (localFloor - (box.Center.Y - box.Envelope.Y)) / GridToWorldScale;
		snappedGridPosition = new Vector3(gridPosition.X, restingGridY, gridPosition.Z);
		return true;
	}

	/// <summary>
	///     Samples the terrain collision height beneath the target part's ACTUAL world XZ coordinates.
	///     Returns false when the terrain tile collider is not loaded yet (never silently falls back to 0f).
	/// </summary>
	public static bool TryGetOpenWorldFloorLocalY(PlotHandle plot, Vector3 targetGridPosition, out float localFloorY)
	{
		localFloorY = 0f;
		var worldPos = plot.OriginTransform * (targetGridPosition * GridToWorldScale);
		if (SampleTerrainHeight(plot, worldPos) is not { } terrainY)
			return false;
		localFloorY = (plot.OriginTransform.AffineInverse() * new Vector3(worldPos.X, terrainY, worldPos.Z)).Y;
		return true;
	}

	/// <summary>
	///     Computes resting local grid Y for the target part. In open-world field mode, samples the
	///     target part's actual world XZ coordinates and returns null if terrain collision is not loaded yet.
	/// </summary>
	public static float GetRestingHeight(PlotHandle plot, int assetId, Quaternion rotation)
	{
		var box = GetBox(assetId, Vector3.Zero, rotation);
		return (GetBounds(plot).Position.Y - (box.Center.Y - box.Envelope.Y)) / GridToWorldScale;
	}

	public static float? GetRestingHeight(PlotHandle plot, int assetId, Quaternion rotation, Vector3 targetGridPosition)
	{
		var box = GetBox(assetId, Vector3.Zero, rotation);
		float floor;
		if (OpenWorldFreeBuildEnabled && !PlotHandle.IsStreaming)
		{
			var sampleGrid = targetGridPosition;
			if (!TryGetOpenWorldFloorLocalY(plot, sampleGrid, out floor))
				return null;
		}
		else
		{
			floor = GetBounds(plot).Position.Y;
		}

		return (floor - (box.Center.Y - box.Envelope.Y)) / GridToWorldScale;
	}

	internal static bool IsWithin(Obb box, Aabb bounds)
	{
		var envelope = box.Envelope;
		var min = box.Center - envelope;
		var max = box.Center + envelope;

		for (var axis = 0; axis < 3; axis++)
			if (!IsAtLeast(min[axis], bounds.Position[axis]) || !IsAtLeast(bounds.End[axis], max[axis]))
				return false;

		return true;
	}

	private static bool IsAtLeast(float value, float threshold) => value >= threshold - Epsilon;
}
