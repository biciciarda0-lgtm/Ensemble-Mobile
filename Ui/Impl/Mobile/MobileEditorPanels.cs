namespace EnsembleRoot.Ui.Mobile;

/// <summary>Optional access to the original desktop tools on mobile, off by default.</summary>
internal static class MobileEditorPanels
{
	public static bool IsVisible { get; private set; }
	public static event Action? Changed;

	public static void Toggle()
	{
		IsVisible = !IsVisible;
		Changed?.Invoke();
	}
}
