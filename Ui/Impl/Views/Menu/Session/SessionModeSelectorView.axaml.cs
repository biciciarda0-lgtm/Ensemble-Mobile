using Avalonia.Controls;
using EnsembleRoot.Ui.Mobile;
using EnsembleRoot.Ui.Abstractions;
using EnsembleRoot.Ui.ViewModels;

namespace EnsembleRoot.Ui.Views;

public sealed partial class SessionModeSelectorView : UserControl, IViewFor<SessionModeSelectorViewModel>
{
	public SessionModeSelectorView()
	{
		InitializeComponent();
		RefreshLanguage();
	}

	private void RefreshLanguage()
	{
		SessionModeLabel.Text = MobileLanguage.T("Session Mode:");
		SingleButton.Content = MobileLanguage.T("Single-Player (Offline)");
		MultiButton.Content = MobileLanguage.T("Multi-Player (Online)");
		BackButton.Content = MobileLanguage.T("<- Back");
	}
}
