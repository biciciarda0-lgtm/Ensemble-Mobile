using EnsembleRoot.Tooling.Tools;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Action performed on a two-corner 3D box selection region.</summary>
public enum BatchRegionAction : byte
{
	Delete = 0,
	Paint = 1,
	Copy = 2
}

/// <summary>Candidate part descriptor for pure C# region selection tests and runtime execution.</summary>
public sealed record BatchRegionCandidate(int InstanceId, Vector3 GridPosition, bool IsLocalOwned);

/// <summary>Result of filtering candidates against a two-corner 3D selection box with mobile safety limits.</summary>
public sealed record BatchRegionResult(
	Vector3 MinCorner,
	Vector3 MaxCorner,
	Vector3 VolumeSize,
	IReadOnlyList<int> SelectedIds,
	int TotalMatchedBeforeCap,
	bool WasClamped,
	int SkippedForeignCount);

/// <summary>
///     Shared two-corner 3D box selection logic for bulk delete, paint, and copy operations.
///     Enforces ownership isolation and the existing <see cref="BatchPlacementHelper.MaxBatchCount" /> cap.
/// </summary>
public static class BatchSelectionHelper
{
	public const int MaxRegionCount = BatchPlacementHelper.MaxBatchCount;

	public static (Vector3 Min, Vector3 Max) NormalizeBounds(Vector3 cornerA, Vector3 cornerB)
	{
		var min = new Vector3(
			MathF.Min(MathF.Floor(cornerA.X), MathF.Floor(cornerB.X)),
			MathF.Min(MathF.Floor(cornerA.Y), MathF.Floor(cornerB.Y)),
			MathF.Min(MathF.Floor(cornerA.Z), MathF.Floor(cornerB.Z)));
		var max = new Vector3(
			MathF.Max(MathF.Ceiling(cornerA.X), MathF.Ceiling(cornerB.X)),
			MathF.Max(MathF.Ceiling(cornerA.Y), MathF.Ceiling(cornerB.Y)),
			MathF.Max(MathF.Ceiling(cornerA.Z), MathF.Ceiling(cornerB.Z)));
		return (min, max);
	}

	public static bool Contains(Vector3 minCorner, Vector3 maxCorner, Vector3 point, float margin = 0.01f) =>
		point.X >= minCorner.X - margin && point.X <= maxCorner.X + margin &&
		point.Y >= minCorner.Y - margin && point.Y <= maxCorner.Y + margin &&
		point.Z >= minCorner.Z - margin && point.Z <= maxCorner.Z + margin;

	public static BatchRegionResult Select(
		Vector3 cornerA,
		Vector3 cornerB,
		IEnumerable<BatchRegionCandidate> candidates,
		int maxCount = MaxRegionCount)
	{
		var limit = Math.Max(1, maxCount);
		var (min, max) = NormalizeBounds(cornerA, cornerB);
		var volume = new Vector3(
			MathF.Max(1f, max.X - min.X),
			MathF.Max(1f, max.Y - min.Y),
			MathF.Max(1f, max.Z - min.Z));

		var selected = new List<int>(Math.Min(32, limit));
		var totalMatched = 0;
		var skippedForeign = 0;

		foreach (var candidate in candidates)
		{
			if (!Contains(min, max, candidate.GridPosition))
				continue;

			if (!candidate.IsLocalOwned)
			{
				skippedForeign++;
				continue;
			}

			totalMatched++;
			if (selected.Count < limit)
				selected.Add(candidate.InstanceId);
		}

		return new BatchRegionResult(
			min,
			max,
			volume,
			selected,
			totalMatched,
			totalMatched > selected.Count,
			skippedForeign);
	}
}
