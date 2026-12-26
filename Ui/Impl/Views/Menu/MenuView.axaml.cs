using Avalonia.Controls;
using Avalonia.Threading;
using EnsembleRoot.Ui.Abstractions;
using EnsembleRoot.Ui.Mobile;
using EnsembleRoot.Ui.ViewModels;

namespace EnsembleRoot.Ui.Views;

public sealed partial class MenuView : UserControl, IViewFor<MenuViewModel>
{
	public MenuView()
	{
		InitializeComponent();
		ApplyMobileVisibility();
	}

	protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		if (MobileHud.IsMobilePlatform)
		{
			MobileEditorPanels.ClassicMenuChanged += OnClassicMenuChanged;
			ApplyMobileVisibility();
		}
	}

	protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
	{
		MobileEditorPanels.ClassicMenuChanged -= OnClassicMenuChanged;
		base.OnDetachedFromVisualTree(e);
	}

	private void OnClassicMenuChanged() =>
		Dispatcher.UIThread.Post(ApplyMobileVisibility);

	private void ApplyMobileVisibility()
	{
		if (!MobileHud.IsMobilePlatform)
			return;

		var show = MobileEditorPanels.IsClassicMenuVisible;
		IsVisible = show;
		IsEnabled = show;
		IsHitTestVisible = show;
	}
}
