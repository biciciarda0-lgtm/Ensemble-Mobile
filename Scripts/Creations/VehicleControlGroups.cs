using System.Text.Json;
using System.Text.Json.Serialization;
using EnsembleRoot.Common.Input;
using Godot;

namespace EnsembleRoot.Scripts.Creations;

/// <summary>Functional kind of an independent per-vehicle control group.</summary>
public enum ControlGroupKind
{
	Throttle,
	Steering,
	Brake,
	GearShift,
	Clutch,
	DiffLock,
	Hydraulic,
	Auxiliary
}

/// <summary>
///     A single named control group belonging to one vehicle (<see cref="VehicleControlProfile" />).
///     Every group owns a unique, non-overlapping key pair strictly inside <see cref="InputState" />'s
///     replicated 64-bit mask so multiplayer replication, server validation, and vehicle isolation
///     work deterministically without a second input dispatcher.
/// </summary>
public sealed class ControlGroupDefinition
{
	public string GroupId { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public ControlGroupKind Kind { get; set; }
	public int ForwardKeyCode { get; set; }
	public int ReverseKeyCode { get; set; }
	public bool Inverted { get; set; }
	public string ColorHex { get; set; } = "#38BDF8";
	public List<int> TargetInstanceIds { get; set; } = [];

	[JsonIgnore]
	public Key ForwardKey
	{
		get => (Key)ForwardKeyCode;
		set => ForwardKeyCode = (int)value;
	}

	[JsonIgnore]
	public Key ReverseKey
	{
		get => (Key)ReverseKeyCode;
		set => ReverseKeyCode = (int)value;
	}

	public (Key Forward, Key Reverse) GetEffectiveKeys() =>
		Inverted ? (ReverseKey, ForwardKey) : (ForwardKey, ReverseKey);

	public ControlGroupDefinition DeepCloneWithRemap(IReadOnlyDictionary<int, int> instanceIdMap)
	{
		ArgumentNullException.ThrowIfNull(instanceIdMap);
		var mapped = new List<int>(TargetInstanceIds.Count);
		foreach (var id in TargetInstanceIds)
		{
			if (instanceIdMap.TryGetValue(id, out var nextId) && nextId >= 0 && !mapped.Contains(nextId))
				mapped.Add(nextId);
		}

		return new ControlGroupDefinition
		{
			GroupId = GroupId,
			Name = Name,
			Kind = Kind,
			ForwardKeyCode = ForwardKeyCode,
			ReverseKeyCode = ReverseKeyCode,
			Inverted = Inverted,
			ColorHex = ColorHex,
			TargetInstanceIds = mapped
		};
	}

	public ControlGroupDefinition DeepCloneTemplate() => new()
	{
		GroupId = GroupId,
		Name = Name,
		Kind = Kind,
		ForwardKeyCode = ForwardKeyCode,
		ReverseKeyCode = ReverseKeyCode,
		Inverted = Inverted,
		ColorHex = ColorHex,
		TargetInstanceIds = []
	};
}

/// <summary>Independent control profile owned by a single vehicle (keyed by controlBus ID).</summary>
public sealed class VehicleControlProfile
{
	public long ControlBus { get; set; }
	public List<ControlGroupDefinition> Groups { get; set; } = [];

	public ControlGroupDefinition? FindGroup(string groupId) =>
		Groups.FirstOrDefault(g => string.Equals(g.GroupId, groupId, StringComparison.Ordinal));

	public ControlGroupDefinition? FindGroupForTarget(int instanceId) =>
		Groups.FirstOrDefault(g => g.TargetInstanceIds.Contains(instanceId));

	public bool HasKeyConflict(Key forward, Key reverse, string? ignoreGroupId = null)
	{
		if (forward == reverse) return true;
		var f = (int)forward;
		var r = (int)reverse;
		foreach (var g in Groups)
		{
			if (ignoreGroupId is not null && string.Equals(g.GroupId, ignoreGroupId, StringComparison.Ordinal))
				continue;
			if (g.ForwardKeyCode == f || g.ReverseKeyCode == f || g.ForwardKeyCode == r || g.ReverseKeyCode == r)
				return true;
		}
		return false;
	}
}

/// <summary>
///     Per-vehicle control group store supporting creation, renaming, deletion (with unbound target return),
///     inversion, target assignment, strict ID-remapped deep cloning, missing-target pruning,
///     and defensively validated JSON serialization for Seat property replication and persistence.
/// </summary>
public sealed class VehicleControlGroupStore
{
	/// <summary>Property name on Seat.tscn that carries serialized per-vehicle control groups with the vehicle.</summary>
	public const string SeatPropertyName = "controlGroupsJson";

	/// <summary>Maximum serialized JSON length permitted specifically for <see cref="SeatPropertyName" />.</summary>
	public const int MaxSerializedLength = 8192;

	/// <summary>Maximum name length for a user-created control group.</summary>
	public const int MaxGroupNameLength = 28;

	// Dedicated semantic key pairs (6 pairs = 12 keys, all inside InputState.Mask).
	private static readonly (Key Forward, Key Reverse, string ColorHex) SlotThrottle = (Key.W, Key.S, "#F97316");
	private static readonly (Key Forward, Key Reverse, string ColorHex) SlotSteering = (Key.A, Key.D, "#3B82F6");
	private static readonly (Key Forward, Key Reverse, string ColorHex) SlotBrake = (Key.Space, Key.Shift, "#EF4444");
	private static readonly (Key Forward, Key Reverse, string ColorHex) SlotGearShift = (Key.T, Key.G, "#22C55E");
	private static readonly (Key Forward, Key Reverse, string ColorHex) SlotClutch = (Key.R, Key.F, "#10B981");
	private static readonly (Key Forward, Key Reverse, string ColorHex) SlotDiffLock = (Key.Q, Key.E, "#06B6D4");

	// Non-overlapping auxiliary/hydraulic key pool strictly inside Common.Input.InputState.BitsByKey.
	// Zero PageUp/PageDown fallback — pool exhaustion rejects creation cleanly instead of colliding.
	private static readonly (Key Forward, Key Reverse, string ColorHex)[] AuxiliaryPool =
	[
		(Key.U, Key.J, "#FACC15"),
		(Key.I, Key.K, "#FB923C"),
		(Key.O, Key.L, "#A78BFA"),
		(Key.Z, Key.X, "#2DD4BF"),
		(Key.C, Key.V, "#F472B6"),
		(Key.B, Key.N, "#4ADE80"),
		(Key.Key1, Key.Key2, "#60A5FA"),
		(Key.Key3, Key.Key4, "#F87171"),
		(Key.Key5, Key.Key6, "#FBBF24"),
		(Key.Key7, Key.Key8, "#34D399"),
		(Key.Key9, Key.Key0, "#818CF8"),
		(Key.Y, Key.H, "#E879F9"),
		(Key.P, Key.M, "#22D3EE"),
		(Key.Up, Key.Down, "#A3E635"),
		(Key.Left, Key.Right, "#FB7185"),
		(Key.Bracketleft, Key.Bracketright, "#38BDF8"),
		(Key.Minus, Key.Equal, "#FDBA74"),
		(Key.Comma, Key.Period, "#C084FC")
	];

	/// <summary>Hard architectural limit per vehicle: 6 semantic groups + 18 auxiliary/hydraulic groups = 24 non-conflicting pairs.</summary>
	public const int MaxGroupsPerVehicle = 6 + 18;

	public static int AuxiliaryPoolCount => AuxiliaryPool.Length;

	private readonly Dictionary<long, VehicleControlProfile> _profiles = [];

	public IReadOnlyDictionary<long, VehicleControlProfile> Profiles => _profiles;

	public VehicleControlProfile GetOrCreateProfile(long controlBus)
	{
		if (!_profiles.TryGetValue(controlBus, out var profile))
		{
			profile = new VehicleControlProfile { ControlBus = controlBus };
			_profiles[controlBus] = profile;
		}
		return profile;
	}

	public bool TryGetProfile(long controlBus, out VehicleControlProfile? profile) =>
		_profiles.TryGetValue(controlBus, out profile);

	public void SetProfile(VehicleControlProfile profile)
	{
		ArgumentNullException.ThrowIfNull(profile);
		if (!ValidateProfile(profile, out var error))
			throw new ArgumentException(error, nameof(profile));
		_profiles[profile.ControlBus] = profile;
	}

	public void RemoveProfile(long controlBus) => _profiles.Remove(controlBus);

	public void Clear() => _profiles.Clear();

	public bool TryCreateGroup(
		long controlBus,
		string name,
		ControlGroupKind kind,
		out ControlGroupDefinition? group,
		out string? error,
		string? customId = null)
	{
		group = null;
		error = null;
		var profile = GetOrCreateProfile(controlBus);

		if (profile.Groups.Count >= MaxGroupsPerVehicle)
		{
			error = $"Maksimum grup sınırına ulaşıldı ({MaxGroupsPerVehicle}). Çakışmayı önlemek için yeni grup oluşturulmadı.";
			return false;
		}

		if (!TryAllocateNonConflictingKeys(profile, kind, out var fwd, out var rev, out var color))
		{
			error = $"Kullanılabilir çakışmasız kontrol kanalı kalmadı (limit: {MaxGroupsPerVehicle}).";
			return false;
		}

		if (!InputState.IsBindable(fwd) || !InputState.IsBindable(rev))
		{
			error = $"Ayrılan kontrol tuşu ({fwd}/{rev}) InputState maskesinde desteklenmiyor.";
			return false;
		}

		var cleanName = string.IsNullOrWhiteSpace(name) ? DefaultName(kind, profile.Groups.Count + 1) : name.Trim();
		if (cleanName.Length > MaxGroupNameLength) cleanName = cleanName[..MaxGroupNameLength];

		var rawId = string.IsNullOrWhiteSpace(customId)
			? $"{kind.ToString().ToLowerInvariant()}_{Guid.NewGuid():N}"[..Math.Min(20, $"{kind.ToString().ToLowerInvariant()}_".Length + 12)]
			: customId.Trim();
		var groupId = rawId.Length > 32 ? rawId[..32] : rawId;

		var baseId = groupId;
		var suffix = 2;
		while (profile.FindGroup(groupId) is not null)
			groupId = $"{baseId}_{suffix++}";

		group = new ControlGroupDefinition
		{
			GroupId = groupId,
			Name = cleanName,
			Kind = kind,
			ForwardKey = fwd,
			ReverseKey = rev,
			ColorHex = color
		};
		profile.Groups.Add(group);
		return true;
	}

	public ControlGroupDefinition CreateGroup(long controlBus, string name, ControlGroupKind kind, string? customId = null)
	{
		if (!TryCreateGroup(controlBus, name, kind, out var group, out var error, customId))
			throw new InvalidOperationException(error ?? "Failed to allocate non-conflicting control group.");
		return group!;
	}

	public bool RenameGroup(long controlBus, string groupId, string newName)
	{
		if (string.IsNullOrWhiteSpace(groupId) || !_profiles.TryGetValue(controlBus, out var profile)) return false;
		var group = profile.FindGroup(groupId);
		if (group is null) return false;
		var clean = (newName ?? string.Empty).Trim();
		if (clean.Length == 0) return false;
		group.Name = clean.Length > MaxGroupNameLength ? clean[..MaxGroupNameLength] : clean;
		return true;
	}

	/// <summary>Deletes a group and returns all target instance IDs that must be unbound on the plot/server.</summary>
	public IReadOnlyList<int> DeleteGroupAndUnbind(long controlBus, string groupId)
	{
		if (string.IsNullOrWhiteSpace(groupId) || !_profiles.TryGetValue(controlBus, out var profile))
			return [];
		var group = profile.FindGroup(groupId);
		if (group is null) return [];
		var unbound = group.TargetInstanceIds.ToArray();
		profile.Groups.Remove(group);
		return unbound;
	}

	public bool DeleteGroup(long controlBus, string groupId) =>
		DeleteGroupAndUnbind(controlBus, groupId).Count > 0 ||
		(_profiles.TryGetValue(controlBus, out var p) && p.FindGroup(groupId) is null);

	public bool SetGroupInverted(long controlBus, string groupId, bool inverted)
	{
		if (string.IsNullOrWhiteSpace(groupId) || !_profiles.TryGetValue(controlBus, out var profile)) return false;
		var group = profile.FindGroup(groupId);
		if (group is null) return false;
		group.Inverted = inverted;
		return true;
	}

	public bool AssignTarget(long controlBus, string groupId, int instanceId)
	{
		if (string.IsNullOrWhiteSpace(groupId) || instanceId < 0) return false;
		var profile = GetOrCreateProfile(controlBus);
		var targetGroup = profile.FindGroup(groupId);
		if (targetGroup is null) return false;

		foreach (var g in profile.Groups)
			g.TargetInstanceIds.Remove(instanceId);

		targetGroup.TargetInstanceIds.Add(instanceId);
		return true;
	}

	public bool UnassignTarget(long controlBus, int instanceId)
	{
		if (!_profiles.TryGetValue(controlBus, out var profile)) return false;
		var removed = false;
		foreach (var g in profile.Groups)
			if (g.TargetInstanceIds.Remove(instanceId))
				removed = true;
		return removed;
	}

	/// <summary>Removes references to deleted part instances across a vehicle's control groups.</summary>
	public int PruneMissingTargets(long controlBus, IReadOnlySet<int> validInstanceIds)
	{
		if (!_profiles.TryGetValue(controlBus, out var profile)) return 0;
		var pruned = 0;
		foreach (var g in profile.Groups)
			pruned += g.TargetInstanceIds.RemoveAll(id => !validInstanceIds.Contains(id));
		return pruned;
	}

	/// <summary>
	///     Deep-clones a vehicle's control profile onto a newly spawned/copied vehicle bus ID.
	///     Requires an explicit old-to-new InstanceId map so stale IDs from the source vehicle are NEVER copied.
	/// </summary>
	public VehicleControlProfile CloneProfile(long sourceBus, long newBus, IReadOnlyDictionary<int, int> instanceIdMap)
	{
		ArgumentNullException.ThrowIfNull(instanceIdMap);
		var clone = new VehicleControlProfile { ControlBus = newBus };
		if (_profiles.TryGetValue(sourceBus, out var src))
		{
			foreach (var g in src.Groups)
				clone.Groups.Add(g.DeepCloneWithRemap(instanceIdMap));
		}
		_profiles[newBus] = clone;
		return clone;
	}

	/// <summary>Safely serializes a vehicle's control profile without throwing on capacity overflow.</summary>
	public bool TrySerializeProfile(long controlBus, out string json, out string? error)
	{
		json = string.Empty;
		error = null;
		if (!_profiles.TryGetValue(controlBus, out var profile) || profile.Groups.Count == 0)
			return true;
		if (!ValidateProfile(profile, out error))
			return false;
		var encoded = JsonSerializer.Serialize(profile, VehicleControlJsonContext.Default.VehicleControlProfile);
		if (encoded.Length > MaxSerializedLength)
		{
			error = $"Kontrol profili boyut sınırı aşıldı ({encoded.Length}/{MaxSerializedLength} karakter). Mevcut bağlantılar korundu.";
			return false;
		}
		json = encoded;
		return true;
	}

	/// <summary>Serializes a single vehicle's control profile for embedding on its Seat property.</summary>
	public string SerializeProfile(long controlBus) =>
		TrySerializeProfile(controlBus, out var json, out _) ? json : string.Empty;

	/// <summary>Defensively parses and validates a single vehicle control profile from JSON.</summary>
	public static bool TryDeserializeProfile(string? json, out VehicleControlProfile? profile, out string? error)
	{
		profile = null;
		error = null;
		if (string.IsNullOrWhiteSpace(json))
		{
			error = "Empty JSON.";
			return false;
		}
		if (json.Length > MaxSerializedLength)
		{
			error = $"Control profile JSON too long ({json.Length}/{MaxSerializedLength}).";
			return false;
		}
		try
		{
			var parsed = JsonSerializer.Deserialize(json, VehicleControlJsonContext.Default.VehicleControlProfile);
			if (parsed is null)
			{
				error = "Deserialized profile is null.";
				return false;
			}
			if (!ValidateProfile(parsed, out error))
				return false;
			profile = parsed;
			return true;
		}
		catch (JsonException ex)
		{
			error = $"Corrupted control profile JSON: {ex.Message}";
			return false;
		}
	}

	/// <summary>Validates structural integrity, group ID uniqueness, key bindability, and zero key conflicts.</summary>
	public static bool ValidateProfile(VehicleControlProfile profile, out string? error)
	{
		error = null;
		if (profile.Groups is null)
		{
			error = "Profile Groups list is null.";
			return false;
		}
		if (profile.ControlBus < -1)
		{
			error = $"Invalid ControlBus ID: {profile.ControlBus}.";
			return false;
		}
		if (profile.Groups.Count > MaxGroupsPerVehicle)
		{
			error = $"Group count {profile.Groups.Count} exceeds MaxGroupsPerVehicle ({MaxGroupsPerVehicle}).";
			return false;
		}

		var seenIds = new HashSet<string>(StringComparer.Ordinal);
		var seenKeys = new HashSet<int>();
		foreach (var g in profile.Groups)
		{
			if (g is null)
			{
				error = "Profile contains a null group.";
				return false;
			}
			if (string.IsNullOrWhiteSpace(g.GroupId) || g.GroupId.Length > 32)
			{
				error = $"Invalid GroupId: '{g.GroupId}'.";
				return false;
			}
			if (!seenIds.Add(g.GroupId))
			{
				error = $"Duplicate GroupId: '{g.GroupId}'.";
				return false;
			}
			if (string.IsNullOrWhiteSpace(g.Name) || g.Name.Length > MaxGroupNameLength)
			{
				error = $"Invalid Name for group '{g.GroupId}'.";
				return false;
			}
			if (!Enum.IsDefined(g.Kind))
			{
				error = $"Invalid ControlGroupKind value '{g.Kind}' in group '{g.GroupId}'.";
				return false;
			}
			if (!InputState.IsBindable(g.ForwardKey) || !InputState.IsBindable(g.ReverseKey))
			{
				error = $"Non-bindable key pair ({g.ForwardKey}/{g.ReverseKey}) in group '{g.GroupId}'.";
				return false;
			}
			if (g.ForwardKeyCode == g.ReverseKeyCode)
			{
				error = $"Forward and reverse keys are identical ({g.ForwardKey}) in group '{g.GroupId}'.";
				return false;
			}
			if (!seenKeys.Add(g.ForwardKeyCode) || !seenKeys.Add(g.ReverseKeyCode))
			{
				error = $"Duplicate key binding detected in group '{g.GroupId}' ({g.ForwardKey}/{g.ReverseKey}).";
				return false;
			}
			g.TargetInstanceIds ??= [];
			if (g.TargetInstanceIds.Any(id => id < 0))
			{
				error = $"Negative target InstanceId in group '{g.GroupId}'.";
				return false;
			}
		}
		return true;
	}

	public string SaveToJson()
	{
		var list = _profiles.Values.OrderBy(p => p.ControlBus).ToList();
		return JsonSerializer.Serialize(list, VehicleControlJsonContext.Default.VehicleProfiles);
	}

	public bool LoadFromJson(string? json, out string? error)
	{
		error = null;
		_profiles.Clear();
		if (string.IsNullOrWhiteSpace(json)) return true;

		List<VehicleControlProfile>? list;
		try
		{
			list = JsonSerializer.Deserialize(json, VehicleControlJsonContext.Default.VehicleProfiles);
		}
		catch (JsonException ex)
		{
			error = $"Corrupted control groups JSON: {ex.Message}";
			return false;
		}
		if (list is null) return true;

		var skipped = 0;
		foreach (var profile in list)
		{
			if (profile is null || profile.ControlBus == 0 || !ValidateProfile(profile, out _))
			{
				skipped++;
				continue;
			}
			_profiles[profile.ControlBus] = profile;
		}
		if (skipped > 0)
			error = $"Skipped {skipped} invalid profile(s).";
		return skipped == 0;
	}

	public void LoadFromJson(string json) => LoadFromJson(json, out _);

	private static bool TryAllocateNonConflictingKeys(
		VehicleControlProfile profile,
		ControlGroupKind kind,
		out Key forward,
		out Key reverse,
		out string colorHex)
	{
		var preferred = kind switch
		{
			ControlGroupKind.Throttle => SlotThrottle,
			ControlGroupKind.Steering => SlotSteering,
			ControlGroupKind.Brake => SlotBrake,
			ControlGroupKind.GearShift => SlotGearShift,
			ControlGroupKind.Clutch => SlotClutch,
			ControlGroupKind.DiffLock => SlotDiffLock,
			_ => AuxiliaryPool[0]
		};

		if (kind is not (ControlGroupKind.Hydraulic or ControlGroupKind.Auxiliary) &&
		    !profile.HasKeyConflict(preferred.Forward, preferred.Reverse))
		{
			forward = preferred.Forward;
			reverse = preferred.Reverse;
			colorHex = preferred.ColorHex;
			return true;
		}

		foreach (var slot in AuxiliaryPool)
		{
			if (!profile.HasKeyConflict(slot.Forward, slot.Reverse))
			{
				forward = slot.Forward;
				reverse = slot.Reverse;
				colorHex = slot.ColorHex;
				return true;
			}
		}

		forward = Key.None;
		reverse = Key.None;
		colorHex = "#94A3B8";
		return false;
	}

	private static string DefaultName(ControlGroupKind kind, int index) => kind switch
	{
		ControlGroupKind.Throttle => "Gaz / Geri",
		ControlGroupKind.Steering => "Direksiyon",
		ControlGroupKind.Brake => "Fren",
		ControlGroupKind.GearShift => "Vites",
		ControlGroupKind.Clutch => "Debriyaj",
		ControlGroupKind.DiffLock => "Dif. Kilidi",
		ControlGroupKind.Hydraulic => $"Hidrolik {index}",
		_ => $"Yardımcı {index}"
	};

	
}

[JsonSerializable(typeof(VehicleControlProfile))]
[JsonSerializable(typeof(List<VehicleControlProfile>), TypeInfoPropertyName = "VehicleProfiles")]
internal sealed partial class VehicleControlJsonContext : JsonSerializerContext;
