using Avalonia.Controls;
using EnsembleRoot.Ui.Mobile;
using EnsembleRoot.Ui.Abstractions;
using EnsembleRoot.Ui.ViewModels;

namespace EnsembleRoot.Ui.Views;

public sealed partial class HostConfigView : UserControl, IViewFor<HostConfigViewModel>
{
	public HostConfigView()
	{
		InitializeComponent();
		LocalizedControl1.Text = MobileLanguage.T("Multi-Player Host Config:");
		LocalizedControl2.Text = MobileLanguage.T("Port Number (1024–65,535):");
		LocalizedControl3.PlaceholderText = MobileLanguage.T("<Default>");
		LocalizedControl4.Content = MobileLanguage.T("Auto Forward Port (UPnP)");
		LocalizedControl5.Text = MobileLanguage.T("Password (Optional):");
		PasswordBox.PlaceholderText = MobileLanguage.T("<Not Enforced>");
		LocalizedControl7.Content = MobileLanguage.T("Show");
		LocalizedControl8.Text = MobileLanguage.T("Max Clients (1–4,095):");
		LocalizedControl9.PlaceholderText = MobileLanguage.T("<Unlimited>");
		LocalizedControl10.Content = MobileLanguage.T("Profanity Filter");
		LocalizedControl11.Text = MobileLanguage.T("Display Name (Alphanumeric, ≤24):");
		LocalizedControl12.PlaceholderText = MobileLanguage.T("<Short GUID>");
		LocalizedControl13.Content = MobileLanguage.T("<- Back");
		LocalizedControl14.Content = MobileLanguage.T("Host!");
	}
}
