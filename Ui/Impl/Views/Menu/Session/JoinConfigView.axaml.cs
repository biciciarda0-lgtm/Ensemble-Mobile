using Avalonia.Controls;
using EnsembleRoot.Ui.Mobile;
using EnsembleRoot.Ui.Abstractions;
using EnsembleRoot.Ui.ViewModels;

namespace EnsembleRoot.Ui.Views;

public sealed partial class JoinConfigView : UserControl, IViewFor<JoinConfigViewModel>
{
	public JoinConfigView()
	{
		InitializeComponent();
		LocalizedControl1.Text = MobileLanguage.T("Multi-Player Join Config:");
		LocalizedControl2.Text = MobileLanguage.T("Method:");
		ManualRadioButton.Content = MobileLanguage.T("Manual");
		CodeRadioButton.Content = MobileLanguage.T("Code");
		LocalizedControl5.Text = MobileLanguage.T("Address:");
		LocalizedControl6.PlaceholderText = MobileLanguage.T("<Address>");
		LocalizedControl7.Text = MobileLanguage.T("Port Number (1024–65,535):");
		LocalizedControl8.PlaceholderText = MobileLanguage.T("<Port>");
		LocalizedControl9.Text = MobileLanguage.T("Code:");
		LocalizedControl10.PlaceholderText = MobileLanguage.T("<Address>:<Port>");
		LocalizedControl11.Text = MobileLanguage.T("Password:");
		PasswordBox.PlaceholderText = MobileLanguage.T("<Not Enforced>");
		LocalizedControl13.Content = MobileLanguage.T("Show");
		LocalizedControl14.Text = MobileLanguage.T("Display Name (Alphanumeric, ≤24):");
		LocalizedControl15.PlaceholderText = MobileLanguage.T("<Short GUID>");
		LocalizedControl16.Content = MobileLanguage.T("<- Back");
		LocalizedControl17.Content = MobileLanguage.T("Join!");
	}
}
