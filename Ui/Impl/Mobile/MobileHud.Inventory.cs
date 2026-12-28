using System.Globalization;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.Scripts.Assets;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private const string FavoritesKey = "inventory_favorites";
	private const string RecentKey = "inventory_recent";

	private readonly InventoryCatalog _inventoryCatalog = new();
	private readonly Dictionary<int, TextureRect> _visibleThumbRects = [];
	private PartThumbnailCache? _thumbnailCache;
	private LineEdit? _searchInput;
	private TextureRect? _previewImage;
	private Label? _previewNameLabel;
	private Label? _previewCategoryLabel;
	private Label? _previewInfoLabel;
	private Button? _previewFavButton;
	private Button? _previewEquipButton;
	private int _previewAssetId = -1;

	private void InitializeInventorySystem()
	{
		LoadInventoryPrefs();
		_thumbnailCache = new PartThumbnailCache(this);
		_thumbnailCache.ThumbnailReady += OnThumbnailReady;
	}

	private void DisposeInventorySystem()
	{
		if (_thumbnailCache is not null)
		{
			_thumbnailCache.ThumbnailReady -= OnThumbnailReady;
			_thumbnailCache.Dispose();
			_thumbnailCache = null;
		}
		_visibleThumbRects.Clear();
	}

	private void LoadInventoryPrefs()
	{
		var favRaw = UserData.GetValue(Section, FavoritesKey, "").AsString();
		if (!string.IsNullOrWhiteSpace(favRaw))
		{
			var ids = favRaw.Split(',', StringSplitOptions.RemoveEmptyEntries)
				.Select(static s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : -1)
				.Where(static id => id >= 0);
			_inventoryCatalog.SetFavorites(ids);
		}

		var recRaw = UserData.GetValue(Section, RecentKey, "").AsString();
		if (!string.IsNullOrWhiteSpace(recRaw))
		{
			var ids = recRaw.Split(',', StringSplitOptions.RemoveEmptyEntries)
				.Select(static s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : -1)
				.Where(static id => id >= 0);
			_inventoryCatalog.SetRecent(ids);
		}
	}

	private void SaveInventoryPrefs()
	{
		var favStr = string.Join(',', _inventoryCatalog.Favorites.OrderBy(static id => id));
		var recStr = string.Join(',', _inventoryCatalog.Recent);
		UserData.SetValue(Section, FavoritesKey, favStr);
		UserData.SetValue(Section, RecentKey, recStr);
	}

	private void OnThumbnailReady(int assetId, Texture2D texture)
	{
		for (int i=0;i<_hotbarButtons.Length;i++)
			if (_hotbarAssetIds[i]==assetId) { _hotbarButtons[i].Icon=texture; _hotbarButtons[i].Text=""; }
		if (_visibleThumbRects.TryGetValue(assetId, out var rect) && IsInstanceValid(rect))
			rect.Texture = texture;

		if (_previewAssetId == assetId && _previewImage is not null && IsInstanceValid(_previewImage))
			_previewImage.Texture = texture;
	}

	private void BuildInventoryOverlay(Control parent)
	{
		_inventoryOverlay = new PanelContainer
		{
			Name = "InventoryOverlay",
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_inventoryOverlay.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.06f, 0.08f, 0.12f, 0.96f), 14));
		_inventoryOverlay.AnchorLeft = 0.05f;
		_inventoryOverlay.AnchorRight = 0.95f;
		_inventoryOverlay.AnchorTop = 0.07f;
		_inventoryOverlay.AnchorBottom = 0.93f;
		parent.AddChild(_inventoryOverlay);

		var rootVBox = new VBoxContainer();
		rootVBox.AddThemeConstantOverride("separation", 10);
		_inventoryOverlay.AddChild(rootVBox);

		// Header: Title + Search box + Close button
		var header = new HBoxContainer();
		header.AddThemeConstantOverride("separation", 12);
		var title = new Label
		{
			Text = MobileLanguage.T("INVENTORY"),
			CustomMinimumSize = new Vector2(160, 48),
			VerticalAlignment = VerticalAlignment.Center
		};
		title.SetMeta("mobile_text", "INVENTORY");
		title.AddThemeFontSizeOverride("font_size", 22);
		header.AddChild(title);

		_searchInput = new LineEdit
		{
			PlaceholderText = MobileLanguage.T("Search parts..."),
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(180, 48),
			ClearButtonEnabled = true
		};
		_searchInput.TextChanged += _ => RebuildInventoryGrid();
		header.AddChild(_searchInput);

		var closeBtn = MakeButton("X", 56, 48, DangerBg);
		closeBtn.Pressed += () => SetInventoryVisible(false);
		header.AddChild(closeBtn);
		rootVBox.AddChild(header);

		// Horizontal scrollable category strip
		var catScroll = new ScrollContainer
		{
			CustomMinimumSize = new Vector2(0, 50),
			VerticalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		_categoryBar = new HBoxContainer();
		_categoryBar.AddThemeConstantOverride("separation", 8);
		catScroll.AddChild(_categoryBar);
		rootVBox.AddChild(catScroll);

		// Main body: scrollable visual part grid (left) + large preview pane (right)
		var body = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		body.AddThemeConstantOverride("separation", 14);
		rootVBox.AddChild(body);

		var partScroll = new ScrollContainer
		{
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		_partGrid = new GridContainer { Columns = 4, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_partGrid.AddThemeConstantOverride("h_separation", 10);
		_partGrid.AddThemeConstantOverride("v_separation", 10);
		partScroll.AddChild(_partGrid);
		body.AddChild(partScroll);

		// Right-side enlarged preview panel with scrollable info so buttons never clip off-screen
		var previewPanel = new PanelContainer
		{
			CustomMinimumSize = new Vector2(280, 0),
			ClipContents = true
		};
		previewPanel.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.09f, 0.12f, 0.17f, 0.94f), 12));
		var previewVBox = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		previewVBox.AddThemeConstantOverride("separation", 8);
		previewPanel.AddChild(previewVBox);

		_previewImage = new TextureRect
		{
			CustomMinimumSize = new Vector2(210, 150),
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		previewVBox.AddChild(_previewImage);

		_previewNameLabel = new Label
		{
			Text = MobileLanguage.T("Select a part"),
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		_previewNameLabel.AddThemeFontSizeOverride("font_size", 18);
		previewVBox.AddChild(_previewNameLabel);

		_previewCategoryLabel = new Label
		{
			Text = "",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_previewCategoryLabel.AddThemeFontSizeOverride("font_size", 13);
		_previewCategoryLabel.AddThemeColorOverride("font_color", new Color(0.62f, 0.74f, 0.90f));
		previewVBox.AddChild(_previewCategoryLabel);

		var infoScroll = new ScrollContainer
		{
			SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		_previewInfoLabel = new Label
		{
			Text = "",
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		_previewInfoLabel.AddThemeFontSizeOverride("font_size", 13);
		_previewInfoLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.84f));
		infoScroll.AddChild(_previewInfoLabel);
		previewVBox.AddChild(infoScroll);

		var tapHint = new Label
		{
			Text = L("Almak için parçaya tekrar dokun", "Tap part again to equip"),
			HorizontalAlignment = HorizontalAlignment.Center,
			Modulate = new Color(0.55f, 0.85f, 0.72f)
		};
		tapHint.AddThemeFontSizeOverride("font_size", 12);
		previewVBox.AddChild(tapHint);

		_previewFavButton = MakeButton("Favorite", 0, 44, ButtonBg);
		_previewFavButton.Disabled = true;
		_previewFavButton.Pressed += OnTogglePreviewFavorite;
		previewVBox.AddChild(_previewFavButton);

		_previewEquipButton = MakeButton(L("AL — Slota Ata", "EQUIP — Assign Slot"), 0, 54, AccentBg);
		_previewEquipButton.Disabled = true;
		_previewEquipButton.Pressed += OnEquipPreviewPart;
		previewVBox.AddChild(_previewEquipButton);

		body.AddChild(previewPanel);
	}

	private void RebuildInventory()
	{
		if (_searchInput is not null)
			_searchInput.PlaceholderText = MobileLanguage.T("Search parts...");

		RebuildInventoryCategories();
		RebuildInventoryGrid();
	}

	private void RebuildInventoryCategories()
	{
		if (_categoryBar is null)
			return;

		foreach (var child in _categoryBar.GetChildren())
			child.QueueFree();

		foreach (var cat in InventoryCategories.Ordered)
		{
			var currentCat = cat;
			var isSelected = string.Equals(cat, _selectedCategory, StringComparison.OrdinalIgnoreCase);
			var btn = MakeButton(cat, 96, 42, isSelected ? ActiveBg : ButtonBg);
			btn.Pressed += () =>
			{
				_selectedCategory = currentCat;
				RebuildInventoryCategories();
				RebuildInventoryGrid();
			};
			_categoryBar.AddChild(btn);
		}
	}

	private void RebuildInventoryGrid()
	{
		if (_partGrid is null)
			return;

		_visibleThumbRects.Clear();
		foreach (var child in _partGrid.GetChildren())
			child.QueueFree();

		var entries = GAssets.GetAll().Where(static a => a.Id != 200)
			.Select(static asset =>
			{
				var rawCat = GAssetManager.GetCategory(asset.Id);
				var mappedCat = InventoryCatalog.Classify(asset.Id, asset.Name, rawCat);
				return new InventoryEntry(asset.Id, asset.Name, MobileLanguage.T(asset.Name), rawCat, mappedCat);
			})
			.OrderBy(static e => e.LocalizedName, StringComparer.OrdinalIgnoreCase)
			.ToArray();

		var filtered = _inventoryCatalog.Filter(entries, _selectedCategory, _searchInput?.Text);

		foreach (var entry in filtered)
		{
			var captured = entry;
			var isSelected = _previewAssetId == entry.AssetId;
			var isFav = _inventoryCatalog.IsFavorite(entry.AssetId);

			var card = new PanelContainer
			{
				CustomMinimumSize = new Vector2(138, 128),
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			card.AddThemeStyleboxOverride("panel",
				MakeStyle(isSelected ? new Color(0.18f, 0.42f, 0.72f, 0.96f) : new Color(0.11f, 0.14f, 0.20f, 0.90f), 10));

			var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			vbox.AddThemeConstantOverride("separation", 4);
			card.AddChild(vbox);

			var thumb = new TextureRect
			{
				CustomMinimumSize = new Vector2(88, 76),
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			if (_thumbnailCache?.GetCached(entry.AssetId) is { } cachedTex)
				thumb.Texture = cachedTex;
			else
				_thumbnailCache?.Request(entry.AssetId);

			_visibleThumbRects[entry.AssetId] = thumb;
			vbox.AddChild(thumb);

			var label = new Label
			{
				Text = isFav ? $"★ {entry.LocalizedName}" : entry.LocalizedName,
				HorizontalAlignment = HorizontalAlignment.Center,
				ClipText = true,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			label.AddThemeFontSizeOverride("font_size", 13);
			vbox.AddChild(label);

			// Transparent overlay button for crisp touch tap & double-tap support
			var hitBtn = new Button
			{
				Flat = true,
				FocusMode = Control.FocusModeEnum.None,
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			hitBtn.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			hitBtn.Pressed += () =>
			{
				if (_previewAssetId == captured.AssetId)
				{
					AssignAndEquipAsset(captured.AssetId);
				}
				else
				{
					SelectInventoryPreview(captured);
					RebuildInventoryGrid();
				}
			};
			card.AddChild(hitBtn);
			_partGrid.AddChild(card);
		}
	}

	private void SelectInventoryPreview(InventoryEntry entry)
	{
		_previewAssetId = entry.AssetId;
		if (_previewImage is not null)
		{
			_previewImage.Texture = _thumbnailCache?.GetCached(entry.AssetId);
			_thumbnailCache?.Request(entry.AssetId);
		}
		if (_previewNameLabel is not null)
			_previewNameLabel.Text = entry.LocalizedName;
		if (_previewCategoryLabel is not null)
			_previewCategoryLabel.Text = MobileLanguage.T(entry.Category);
		if (_previewInfoLabel is not null)
		{
			var rawDesc = GAssetManager.GetDescription(entry.AssetId);
			var desc = MobileLanguage.DescribePart(entry.AssetId, rawDesc);
			var bounds = GAssetManager.GetBoundary(entry.AssetId).Size;
			_previewInfoLabel.Text = string.Create(CultureInfo.InvariantCulture,
				$"{bounds.X:0.0} × {bounds.Y:0.0} × {bounds.Z:0.0} m") +
				(string.IsNullOrWhiteSpace(desc) ? "" : $"\n\n{desc}");
		}
		if (_previewFavButton is not null)
		{
			_previewFavButton.Disabled = false;
			_previewFavButton.Text = MobileLanguage.T(_inventoryCatalog.IsFavorite(entry.AssetId) ? "Unfavorite" : "Favorite");
		}
		if (_previewEquipButton is not null)
			_previewEquipButton.Disabled = false;
	}

	private void OnTogglePreviewFavorite()
	{
		if (_previewAssetId < 0)
			return;

		var isFav = _inventoryCatalog.ToggleFavorite(_previewAssetId);
		SaveInventoryPrefs();
		if (_previewFavButton is not null)
			_previewFavButton.Text = MobileLanguage.T(isFav ? "Unfavorite" : "Favorite");
		RebuildInventoryGrid();
	}

	private void OnEquipPreviewPart()
	{
		if (_previewAssetId < 0)
			return;

		AssignAndEquipAsset(_previewAssetId);
	}

	private void AssignAndEquipAsset(int assetId)
	{
		_hotbarAssetIds[_selectedHotbarSlot] = assetId;
		_inventoryCatalog.RecordUsed(assetId);
		SaveInventoryPrefs();
		EquipAsset(assetId);
		RefreshHotbarVisuals();
		SetInventoryVisible(false);
	}
}
