using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using EnsembleRoot.Ui.Mobile;
using EnsembleRoot.Ui.Abstractions;
using EnsembleRoot.Ui.ViewModels;

namespace EnsembleRoot.Ui.Views;

public sealed partial class GameView : UserControl, IViewFor<GameViewModel>
{
	public GameView()
	{
		InitializeComponent();
		if (MobileHud.IsMobilePlatform)
			IsVisible = MobileEditorPanels.IsVisible;
	}

	protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		if (MobileHud.IsMobilePlatform)
		{
			MobileEditorPanels.Changed += OnPanelsChanged;
			OnPanelsChanged();
		}
	}

	protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
	{
		MobileEditorPanels.Changed -= OnPanelsChanged;
		base.OnDetachedFromVisualTree(e);
	}

	private void OnPanelsChanged() =>
		Dispatcher.UIThread.Post(() => IsVisible = MobileEditorPanels.IsVisible);

	private static async Task QuitSessionAsync()
	{
		if (await Main.ConfirmEndingSessionAsync("End Session?", "Quitting the session").ConfigureAwait(true))
			GSessionManager.StopSession();
	}

	private void OnMenuButtonDoubleTapped(object? sender, TappedEventArgs e) => _ = QuitSessionAsync();
}
