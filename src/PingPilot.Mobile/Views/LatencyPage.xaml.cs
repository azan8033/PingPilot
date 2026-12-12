using PingPilot.Mobile.ViewModels;

namespace PingPilot.Mobile.Views;

public partial class LatencyPage : ContentPage
{
    public LatencyPage(LatencyViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
