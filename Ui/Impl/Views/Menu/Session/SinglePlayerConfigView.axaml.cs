using Avalonia.Controls;
using EnsembleRoot.Ui.Mobile;
using EnsembleRoot.Ui.Abstractions;
using EnsembleRoot.Ui.ViewModels;

namespace EnsembleRoot.Ui.Views;

public sealed partial class SinglePlayerConfigView : UserControl, IViewFor<SinglePlayerConfigViewModel>
{
	public SinglePlayerConfigView()
	{
		InitializeComponent();
		LocalizedControl1.Text = MobileLanguage.T("Single-Player Config:");
		LocalizedControl2.Text = MobileLanguage.T("Display Name (Alphanumeric, ≤24):");
		LocalizedControl3.PlaceholderText = MobileLanguage.T("<Short GUID>");
		LocalizedControl4.Content = MobileLanguage.T("<- Back");
		LocalizedControl5.Content = MobileLanguage.T("Start!");
	}
}
