using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views;

public sealed partial class AccountPage : Page
{
    private const double TwoColumnBreakpoint = 720;

    public AccountViewModel ViewModel { get; }

    public AccountPage()
    {
        ViewModel = App.GetService<AccountViewModel>();
        InitializeComponent();
    }

    private void AccountsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool singleColumn = e.NewSize.Width < TwoColumnBreakpoint;
        if (singleColumn)
        {
            Grid.SetRow(VndbCard, 1);
            Grid.SetColumn(VndbCard, 0);
            Grid.SetColumnSpan(BgmCard, 2);
            Grid.SetColumnSpan(VndbCard, 2);
        }
        else
        {
            Grid.SetRow(VndbCard, 0);
            Grid.SetColumn(VndbCard, 1);
            Grid.SetColumnSpan(BgmCard, 1);
            Grid.SetColumnSpan(VndbCard, 1);
        }
    }
}
