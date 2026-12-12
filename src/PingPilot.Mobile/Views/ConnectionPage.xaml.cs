using PingPilot.Mobile.ViewModels;

namespace PingPilot.Mobile.Views;

public partial class ConnectionPage : ContentPage
{
    public ConnectionPage(ConnectionViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
