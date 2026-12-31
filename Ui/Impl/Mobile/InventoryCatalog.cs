using EnsembleRoot.Scripts.Assets.Wheels;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Structured inventory categories for Ensemble-Mobile Alpha 0.4.0.</summary>
public static class InventoryCategories
{
	public const string All = "All";
	public const string Favorites = "Favorites";
	public const string Recent = "Recent";
	public const string Blocks = "Blocks";
	public const string Wheels = "Wheels";
	public const string Motors = "Motors";
	public const string Servos = "Servos";
	public const string Suspensions = "Suspensions";
	public const string Pistons = "Pistons";
	public const string Joints = "Joints";
	public const string Seats = "Seats";
	public const string Decorative = "Decorative";

	public static readonly string[] Ordered =
	[
		All,
		Favorites,
		Recent,
		Blocks,
		Wheels,
		Motors,
		Servos,
		Suspensions,
		Pistons,
		Joints,
		Seats,
		Decorative
	];
}

/// <summary>Lightweight asset descriptor used by <see cref="InventoryCatalog" /> and unit tests.</summary>
public sealed record InventoryEntry(
	int AssetId,
	string Name,
	string LocalizedName,
	string RawFolderCategory,
	string Category);

/// <summary>
///     Pure C# inventory catalog with automatic classification of newly added assets,
///     bilingual search, favorites set, and LRU recently-used tracking.
/// </summary>
public sealed class InventoryCatalog
{
	public const int MaxRecentCount = 16;

	private readonly HashSet<int> _favorites = [];
	private readonly List<int> _recent = [];

	public IReadOnlyCollection<int> Favorites => _favorites;
	public IReadOnlyList<int> Recent => _recent;

	/// <summary>Automatically classifies any asset (including future assets) into an inventory category.</summary>
	public static string Classify(int assetId, string assetName, string rawFolderCategory)
	{
		if (assetId is >= 220 and <= 225 or >= 230 and <= 235 or >= 240 and <= 242) return InventoryCategories.Motors;
		if (assetId is >= 200 and <= 210) return InventoryCategories.Joints;
		if (assetId is >= 328 and <= 330 or 337 or 338 or 339 or 321) return InventoryCategories.Decorative;
		if (assetId is >= 300 and <= 336) return InventoryCategories.Blocks;
		if (WheelCatalog.IsTireAsset(assetId))
			return InventoryCategories.Wheels;

		var name = assetName.ToLowerInvariant();
		var folder = rawFolderCategory.ToLowerInvariant();

		if (name.Contains("tire") || name.Contains("wheel") || name.Contains("lastik") || name.Contains("teker"))
			return InventoryCategories.Wheels;
		if (name.Contains("servo"))
			return InventoryCategories.Servos;
		if (name.Contains("motor") && !name.Contains("motor2"))
			return InventoryCategories.Motors;
		if (name.Contains("suspension") || name.Contains("spring") || name.Contains("süspansiyon"))
			return InventoryCategories.Suspensions;
		if (name.Contains("piston"))
			return InventoryCategories.Pistons;
		if (name.Contains("seat") || name.Contains("koltuk"))
			return InventoryCategories.Seats;
		if (assetId == 130 || name.Contains("lift") || name.Contains("kaldırıcı") || name.Contains("hinge") || name.Contains("anchor") || name.Contains("thruster") ||
		    folder.Contains("hinges") || folder.Contains("thrusters"))
			return InventoryCategories.Joints;
		if (name.Contains("glass") || name.Contains("windshield") || name.Contains("bumper") ||
		    name.Contains("wing") || name.Contains("ghost") || name.Contains("cone") ||
		    name.Contains("sphere") || name.Contains("hemisphere") || name.Contains("capsule") ||
		    folder.Contains("airfoils") || folder.Contains("roundshapes"))
			return InventoryCategories.Decorative;

		return InventoryCategories.Blocks;
	}

	public bool IsFavorite(int assetId) => _favorites.Contains(assetId);

	public bool ToggleFavorite(int assetId)
	{
		if (!_favorites.Add(assetId))
		{
			_favorites.Remove(assetId);
			return false;
		}
		return true;
	}

	public void SetFavorites(IEnumerable<int> ids)
	{
		_favorites.Clear();
		foreach (var id in ids)
			_favorites.Add(id);
	}

	public void RecordUsed(int assetId)
	{
		_recent.Remove(assetId);
		_recent.Insert(0, assetId);
		if (_recent.Count > MaxRecentCount)
			_recent.RemoveRange(MaxRecentCount, _recent.Count - MaxRecentCount);
	}

	public void SetRecent(IEnumerable<int> ids)
	{
		_recent.Clear();
		foreach (var id in ids.Take(MaxRecentCount))
		{
			if (!_recent.Contains(id))
				_recent.Add(id);
		}
	}

	/// <summary>Filters and orders entries for a selected category and live search query.</summary>
	public List<InventoryEntry> Filter(
		IReadOnlyList<InventoryEntry> allEntries,
		string selectedCategory,
		string? searchQuery)
	{
		var query = (searchQuery ?? string.Empty).Trim();
		IEnumerable<InventoryEntry> seq = allEntries;

		if (string.Equals(selectedCategory, InventoryCategories.Favorites, StringComparison.OrdinalIgnoreCase))
		{
			seq = seq.Where(e => _favorites.Contains(e.AssetId));
		}
		else if (string.Equals(selectedCategory, InventoryCategories.Recent, StringComparison.OrdinalIgnoreCase))
		{
			var byId = allEntries.ToDictionary(static e => e.AssetId);
			var ordered = new List<InventoryEntry>(_recent.Count);
			foreach (var id in _recent)
				if (byId.TryGetValue(id, out var entry))
					ordered.Add(entry);
			seq = ordered;
		}
		else if (!string.Equals(selectedCategory, InventoryCategories.All, StringComparison.OrdinalIgnoreCase))
		{
			seq = seq.Where(e => string.Equals(e.Category, selectedCategory, StringComparison.OrdinalIgnoreCase));
		}

		if (query.Length > 0)
		{
			seq = seq.Where(e =>
				e.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
				e.LocalizedName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
				e.Category.Contains(query, StringComparison.OrdinalIgnoreCase) ||
				e.AssetId.ToString().Contains(query, StringComparison.Ordinal));
		}

		return seq.ToList();
	}
}
