using Avalonia.Controls;
using EnsembleRoot.Ui.Mobile;
using Avalonia.Input;
using EnsembleRoot.Ui.Abstractions;
using EnsembleRoot.Ui.ViewModels;

namespace EnsembleRoot.Ui.Views;

public sealed partial class MenuHomeView : UserControl, IViewFor<MenuHomeViewModel>
{
	public MenuHomeView()
	{
		InitializeComponent();
		LanguageButton.IsVisible = MobileHud.IsMobilePlatform;
		RefreshLanguage();
	}

	private void OnLanguageClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		MobileLanguage.IsTurkish = !MobileLanguage.IsTurkish;
		RefreshLanguage();
	}

	private void RefreshLanguage()
	{
		LanguageButton.Content = MobileLanguage.Choice;
		PlayButton.Content = MobileLanguage.T("Play (Esc)");
		DocsButton.Content = MobileLanguage.T("Doc-Files");
		SettingsButton.Content = MobileLanguage.T("Settings");
		BrowserButton.Content = MobileLanguage.T("Web Browser");
		QuitButton.Content = MobileLanguage.T("Quit (2x)");
	}

	private void OnQuitButtonDoubleTapped(object? sender, TappedEventArgs e) => GMain.Quit();
}
