using Godot;

namespace EnsembleRoot.Scripts.Plots;

/// <summary>Deterministic logical zone coordinate inside the 3000 x 3000 m open world.</summary>
public readonly record struct OpenWorldZoneKey(int X, int Z)
{
	public Vector3 CenterWorld(float zoneSizeMeters = OpenWorldZoneManager.DefaultZoneSizeMeters) =>
		new((X + 0.5f) * zoneSizeMeters, 0f, (Z + 0.5f) * zoneSizeMeters);

	public override string ToString() => $"({X}, {Z})";
}

/// <summary>
///     Manages logical open-world construction zones over the 3000 x 3000 m map without merging
///     the world into a single physics object or breaking per-vehicle ownership/isolation.
///     Preserves existing terrain chunk streaming and Jolt sleeping for distant idle structures.
/// </summary>
public sealed class OpenWorldZoneManager
{
	// scenes/map.tscn OpenWorld origin. Altitude limits remain absolute.
	public static bool NeedsRecovery(Vector3 p) =>
		p.IsFinite() && (p.Y < MinBuildAltitudeMeters || MathF.Abs(p.X - CenterX) > WorldHalfExtentMeters + 8 ||
			MathF.Abs(p.Z - CenterZ) > WorldHalfExtentMeters + 8);

	public const float CenterX = 460f, CenterZ = -736f;
	public const float WorldHalfExtentMeters = 1500f;
	public const float DefaultZoneSizeMeters = 128f;
	public const float MaxBuildAltitudeMeters = 512f;
	public const float MinBuildAltitudeMeters = -64f;
	public const float ActiveSimulationRadiusMeters = 256f;

	/// <summary>Process-wide authoritative zone registry shared by plots, replication actions, and HUD.</summary>
	public static OpenWorldZoneManager Shared { get; } = new();

	private readonly Dictionary<OpenWorldZoneKey, HashSet<string>> _zoneStructures = [];
	private readonly Dictionary<string, OpenWorldZoneKey> _structureZones = new(StringComparer.Ordinal);
	private readonly Dictionary<string, string> _structureOwners = new(StringComparer.Ordinal);

	public float ZoneSizeMeters { get; }

	public OpenWorldZoneManager(float zoneSizeMeters = DefaultZoneSizeMeters)
	{
		ZoneSizeMeters = MathF.Max(32f, zoneSizeMeters);
	}

	/// <summary>Checks whether a world position sits inside the playable 3000 x 3000 m open world.</summary>
	public static bool IsWithinOpenWorld(Vector3 worldPosition) =>
		worldPosition.IsFinite() &&
		MathF.Abs(worldPosition.X - CenterX) <= WorldHalfExtentMeters &&
		MathF.Abs(worldPosition.Z - CenterZ) <= WorldHalfExtentMeters &&
		worldPosition.Y >= MinBuildAltitudeMeters &&
		worldPosition.Y <= MaxBuildAltitudeMeters;

	/// <summary>Builds the authoritative AABB covering the full 3000 x 3000 m open-world field.</summary>
	public static Aabb GetOpenWorldBounds() =>
		new(
			new Vector3(CenterX - WorldHalfExtentMeters, MinBuildAltitudeMeters, CenterZ - WorldHalfExtentMeters),
			new Vector3(WorldHalfExtentMeters * 2f, MaxBuildAltitudeMeters - MinBuildAltitudeMeters, WorldHalfExtentMeters * 2f));

	public OpenWorldZoneKey GetZoneForWorldPosition(Vector3 worldPosition) =>
		new(
			Mathf.FloorToInt(worldPosition.X / ZoneSizeMeters),
			Mathf.FloorToInt(worldPosition.Z / ZoneSizeMeters));

	public bool RegisterStructure(string structureId, string ownerPlayerId, Vector3 worldPosition, out string? error)
	{
		error = null;
		if (string.IsNullOrWhiteSpace(structureId))
		{
			error = "Structure ID cannot be empty.";
			return false;
		}
		if (string.IsNullOrWhiteSpace(ownerPlayerId))
		{
			error = "Owner player ID cannot be empty.";
			return false;
		}
		if (!IsWithinOpenWorld(worldPosition))
		{
			error = $"Position {worldPosition} is outside the 3000 x 3000 m open world.";
			return false;
		}

		MoveStructure(structureId, worldPosition);
		_structureOwners[structureId] = ownerPlayerId;
		return true;
	}

	public void MoveStructure(string structureId, Vector3 newWorldPosition)
	{
		if (string.IsNullOrWhiteSpace(structureId) || !IsWithinOpenWorld(newWorldPosition))
			return;

		var nextZone = GetZoneForWorldPosition(newWorldPosition);
		if (_structureZones.TryGetValue(structureId, out var prevZone))
		{
			if (prevZone == nextZone) return;
			if (_zoneStructures.TryGetValue(prevZone, out var prevSet))
			{
				prevSet.Remove(structureId);
				if (prevSet.Count == 0) _zoneStructures.Remove(prevZone);
			}
		}

		_structureZones[structureId] = nextZone;
		if (!_zoneStructures.TryGetValue(nextZone, out var set))
		{
			set = new HashSet<string>(StringComparer.Ordinal);
			_zoneStructures[nextZone] = set;
		}
		set.Add(structureId);
	}

	public bool RemoveStructure(string structureId, string requestingPlayerId, bool callerIsHost, out string? error)
	{
		error = null;
		if (!CanPlayerEdit(structureId, requestingPlayerId, callerIsHost))
		{
			error = "Unauthorized: you do not own this structure.";
			return false;
		}
		if (_structureZones.Remove(structureId, out var zone) && _zoneStructures.TryGetValue(zone, out var set))
		{
			set.Remove(structureId);
			if (set.Count == 0) _zoneStructures.Remove(zone);
		}
		_structureOwners.Remove(structureId);
		return true;
	}

	/// <summary>Authoritative ownership guard preserving multiplayer isolation.</summary>
	public bool CanPlayerEdit(string structureId, string requestingPlayerId, bool callerIsHost)
	{
		if (string.IsNullOrWhiteSpace(structureId) || string.IsNullOrWhiteSpace(requestingPlayerId))
			return false;
		if (!_structureOwners.TryGetValue(structureId, out var owner))
			return false;
		return callerIsHost || string.Equals(owner, requestingPlayerId, StringComparison.Ordinal);
	}

	/// <summary>Returns whether a zone should keep its physics active or allow Jolt sleeping.</summary>
	public bool ShouldZoneBeAwake(OpenWorldZoneKey zone, IReadOnlyList<Vector3> activePlayerPositions)
	{
		var center = zone.CenterWorld(ZoneSizeMeters);
		var radiusSq = (ActiveSimulationRadiusMeters + ZoneSizeMeters * 0.75f) *
		               (ActiveSimulationRadiusMeters + ZoneSizeMeters * 0.75f);
		for (var i = 0; i < activePlayerPositions.Count; i++)
		{
			var p = activePlayerPositions[i];
			var dx = p.X - center.X;
			var dz = p.Z - center.Z;
			if (dx * dx + dz * dz <= radiusSq)
				return true;
		}
		return false;
	}

	/// <summary>Removes a structure after authoritative server-side deletion or despawn.</summary>
	public bool UnregisterStructure(string structureId)
	{
		if (string.IsNullOrWhiteSpace(structureId))
			return false;
		var removed = _structureOwners.Remove(structureId);
		if (_structureZones.Remove(structureId, out var zone) && _zoneStructures.TryGetValue(zone, out var set))
		{
			set.Remove(structureId);
			if (set.Count == 0) _zoneStructures.Remove(zone);
			removed = true;
		}
		return removed;
	}

	/// <summary>Removes all registered structures belonging to a plot prefix (e.g. "p1:").</summary>
	public int RemoveByPrefix(string prefix)
	{
		if (string.IsNullOrEmpty(prefix))
			return 0;
		var matches = _structureZones.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
		foreach (var key in matches)
			UnregisterStructure(key);
		return matches.Count;
	}

	public bool TryGetOwner(string structureId, out string? ownerPlayerId) =>
		_structureOwners.TryGetValue(structureId, out ownerPlayerId);

	public IReadOnlyCollection<string> GetStructuresInZone(OpenWorldZoneKey zone) =>
		_zoneStructures.TryGetValue(zone, out var set) ? set : [];

	public int TotalStructures => _structureZones.Count;
	public int OccupiedZoneCount => _zoneStructures.Count;

	public void Clear()
	{
		_zoneStructures.Clear();
		_structureZones.Clear();
		_structureOwners.Clear();
	}
}
