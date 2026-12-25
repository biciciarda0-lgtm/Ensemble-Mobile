using Godot;

namespace EnsembleRoot.Tooling.Tools;

/// <summary>Bulk/batch construction modes for fast mobile building.</summary>
public enum BatchBuildMode : byte
{
	Single = 0,
	Line = 1,
	Rectangle = 2,
	BulkDelete = 3
}

/// <summary>Result of computing a batch of grid cells with an explicit mobile safety cap.</summary>
public sealed record BatchCellResult(IReadOnlyList<Vector3> Cells, bool WasClamped);

/// <summary>
///     Pure C# batch placement math (line, rectangular surface fill, bulk delete region)
///     with safety limits to prevent accidentally spawning hundreds of blocks on mobile touchscreens.
/// </summary>
public static class BatchPlacementHelper
{
	public const int MaxBatchCount = 64;
	public const double HoldRepeatCooldownSeconds = 0.22;

	public static string GetDisplayKey(BatchBuildMode mode) => mode switch
	{
		BatchBuildMode.Line => "Batch: Line",
		BatchBuildMode.Rectangle => "Batch: Rect",
		BatchBuildMode.BulkDelete => "Batch: Del",
		_ => "Batch: 1x"
	};

	public static BatchBuildMode NextMode(BatchBuildMode current) => current switch
	{
		BatchBuildMode.Single => BatchBuildMode.Line,
		BatchBuildMode.Line => BatchBuildMode.Rectangle,
		BatchBuildMode.Rectangle => BatchBuildMode.BulkDelete,
		_ => BatchBuildMode.Single
	};

	/// <summary>Computes grid-stepped line cells from <paramref name="start" /> to <paramref name="end" />.</summary>
	public static BatchCellResult ComputeLine(Vector3 start, Vector3 end, int maxCount = MaxBatchCount)
	{
		var limit = Math.Max(1, maxCount);
		var s = RoundCell(start);
		var e = RoundCell(end);

		var dx = e.X - s.X;
		var dy = e.Y - s.Y;
		var dz = e.Z - s.Z;
		var steps = Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));

		var cells = new List<Vector3>(Math.Min(steps + 1, limit));
		var seen = new HashSet<Vector3I>();
		var clamped = false;

		if (steps == 0)
		{
			cells.Add(new Vector3(s.X, s.Y, s.Z));
			return new BatchCellResult(cells, false);
		}

		for (var i = 0; i <= steps; i++)
		{
			var t = (float)i / steps;
			var cell = new Vector3I(
				(int)MathF.Round(s.X + dx * t),
				(int)MathF.Round(s.Y + dy * t),
				(int)MathF.Round(s.Z + dz * t));

			if (!seen.Add(cell))
				continue;

			if (cells.Count >= limit)
			{
				clamped = true;
				break;
			}

			cells.Add(new Vector3(cell.X, cell.Y, cell.Z));
		}

		return new BatchCellResult(cells, clamped);
	}

	/// <summary>Computes a flat rectangular surface spanning <paramref name="start" /> to <paramref name="end" />.</summary>
	public static BatchCellResult ComputeRectangle(
		Vector3 start,
		Vector3 end,
		Vector3 planeNormal,
		int maxCount = MaxBatchCount)
	{
		var limit = Math.Max(1, maxCount);
		var s = RoundCell(start);
		var e = RoundCell(end);
		var absN = planeNormal.Abs();

		var cells = new List<Vector3>(Math.Min(16, limit));
		var clamped = false;

		if (absN.Y >= absN.X && absN.Y >= absN.Z)
		{
			// Horizontal XZ plane at Y = start.Y
			var xMin = Math.Min(s.X, e.X);
			var xMax = Math.Max(s.X, e.X);
			var zMin = Math.Min(s.Z, e.Z);
			var zMax = Math.Max(s.Z, e.Z);

			for (var x = xMin; x <= xMax && !clamped; x++)
			for (var z = zMin; z <= zMax; z++)
			{
				if (cells.Count >= limit)
				{
					clamped = true;
					break;
				}
				cells.Add(new Vector3(x, s.Y, z));
			}
		}
		else if (absN.X >= absN.Z)
		{
			// Vertical YZ plane at X = start.X
			var yMin = Math.Min(s.Y, e.Y);
			var yMax = Math.Max(s.Y, e.Y);
			var zMin = Math.Min(s.Z, e.Z);
			var zMax = Math.Max(s.Z, e.Z);

			for (var y = yMin; y <= yMax && !clamped; y++)
			for (var z = zMin; z <= zMax; z++)
			{
				if (cells.Count >= limit)
				{
					clamped = true;
					break;
				}
				cells.Add(new Vector3(s.X, y, z));
			}
		}
		else
		{
			// Vertical XY plane at Z = start.Z
			var xMin = Math.Min(s.X, e.X);
			var xMax = Math.Max(s.X, e.X);
			var yMin = Math.Min(s.Y, e.Y);
			var yMax = Math.Max(s.Y, e.Y);

			for (var x = xMin; x <= xMax && !clamped; x++)
			for (var y = yMin; y <= yMax; y++)
			{
				if (cells.Count >= limit)
				{
					clamped = true;
					break;
				}
				cells.Add(new Vector3(x, y, s.Z));
			}
		}

		return new BatchCellResult(cells, clamped);
	}

	private static Vector3I RoundCell(Vector3 p) =>
		new((int)MathF.Round(p.X), (int)MathF.Round(p.Y), (int)MathF.Round(p.Z));
}
