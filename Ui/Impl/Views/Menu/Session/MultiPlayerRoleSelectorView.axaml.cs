using Avalonia.Controls;
using EnsembleRoot.Ui.Mobile;
using EnsembleRoot.Ui.Abstractions;
using EnsembleRoot.Ui.ViewModels;

namespace EnsembleRoot.Ui.Views;

public sealed partial class MultiPlayerRoleSelectorView : UserControl, IViewFor<MultiPlayerRoleSelectorViewModel>
{
	public MultiPlayerRoleSelectorView()
	{
		InitializeComponent();
		LocalizedControl1.Text = MobileLanguage.T("Multi-Player Role:");
		LocalizedControl2.Content = MobileLanguage.T("Join (Client)");
		LocalizedControl3.Content = MobileLanguage.T("Host (Server)");
		LocalizedControl4.Content = MobileLanguage.T("<- Back");
	}
}
