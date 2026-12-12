using System.Collections.ObjectModel;
using System.Windows.Input;
using Microsoft.Maui.Networking;
using PingPilot.MobileCore;

namespace PingPilot.Mobile.ViewModels;

/// <summary>Shows what the phone reports about its own connection. No value is invented.</summary>
public sealed class ConnectionViewModel : BaseViewModel
{
    private readonly TcpProbeService _probe;

    private string _accessText = "Reading the connection…";
    private string _profilesText = "—";
    private string _adapterCountText = "—";
    private string _dnsText = "DNS lookup not run yet.";
    private bool _isBusy;

    public ConnectionViewModel(TcpProbeService probe)
    {
        _probe = probe;
        RefreshCommand = new Command(Refresh);
        CheckDnsCommand = new Command(async () => await CheckDnsAsync());
        Refresh();
    }

    public ObservableCollection<MobileAdapterInfo> Adapters { get; } = new();

    public string AccessText
    {
        get => _accessText;
        private set => SetProperty(ref _accessText, value);
    }

    public string ProfilesText
    {
        get => _profilesText;
        private set => SetProperty(ref _profilesText, value);
    }

    public string AdapterCountText
    {
        get => _adapterCountText;
        private set => SetProperty(ref _adapterCountText, value);
    }

    public string DnsText
    {
        get => _dnsText;
        private set => SetProperty(ref _dnsText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand CheckDnsCommand { get; }

    public string Note =>
        "A phone does not allow a normal app to change DNS servers or adapter settings. " +
        "PingPilot shows measurements only and changes nothing on Android.";

    private void Refresh()
    {
        var access = Connectivity.Current.NetworkAccess;
        AccessText = access switch
        {
            NetworkAccess.Internet => "Connected to the internet",
            NetworkAccess.ConstrainedInternet => "Limited internet access",
            NetworkAccess.Local => "Local network only",
            NetworkAccess.None => "No network",
            _ => "Network state unknown"
        };

        var profiles = Connectivity.Current.ConnectionProfiles.ToList();
        ProfilesText = profiles.Count == 0 ? "No profile reported" : "Profiles: " + string.Join(", ", profiles);

        Adapters.Clear();
        foreach (var adapter in MobileNetworkInfo.Read())
        {
            Adapters.Add(adapter);
        }

        AdapterCountText = Adapters.Count == 0
            ? "No interface reported by the device"
            : $"{Adapters.Count} interface(s) reported by the device";
    }

    private async Task CheckDnsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        DnsText = "Asking the device resolver…";
        try
        {
            var lines = new List<string>();
            foreach (var host in new[] { "www.riotgames.com", "www.google.com" })
            {
                var result = await TcpProbeService.ResolveAsync(host, 3000, CancellationToken.None);
                lines.Add(result.Summary);
            }

            DnsText = string.Join(Environment.NewLine, lines) +
                Environment.NewLine +
                "This is the time of the resolver the phone uses. Android does not let an app test other servers.";
        }
        catch (Exception ex)
        {
            DnsText = "DNS lookup failed: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
