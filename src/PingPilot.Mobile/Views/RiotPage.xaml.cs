using PingPilot.Mobile.ViewModels;

namespace PingPilot.Mobile.Views;

public partial class RiotPage : ContentPage
{
    public RiotPage(RiotViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
