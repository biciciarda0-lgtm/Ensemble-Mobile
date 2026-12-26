namespace EnsembleRoot.Ui.Mobile;

/// <summary>Optional access to the original desktop tools and classic menu on mobile, off by default.</summary>
internal static class MobileEditorPanels
{
	public static bool IsVisible { get; private set; }
	public static bool IsClassicMenuVisible { get; private set; }
	public static event Action? Changed;
	public static event Action? ClassicMenuChanged;

	public static void Toggle()
	{
		IsVisible = !IsVisible;
		Changed?.Invoke();
	}

	public static void SetClassicMenuVisible(bool visible)
	{
		if (IsClassicMenuVisible == visible)
			return;

		IsClassicMenuVisible = visible;
		ClassicMenuChanged?.Invoke();
	}
}
