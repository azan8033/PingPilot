using System.Collections.ObjectModel;
using System.Windows.Input;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Gaming.Riot;

namespace PingPilot.Mobile.ViewModels;

/// <summary>
/// Reads Riot's official VALORANT content and platform status with the user's own key.
/// The same public API that tracker sites use. No account data is requested.
/// </summary>
public sealed class RiotViewModel : BaseViewModel
{
    private readonly IRiotApiService _riot;
    private readonly ISettingsStore _settings;

    private RiotApiRegion _selectedRegion;
    private string _keyInput = string.Empty;
    private bool _isBusy;
    private string _statusText;
    private string _patchText = "—";
    private string _actText = "—";
    private string _agentText = "—";
    private string _mapText = "—";

    public RiotViewModel(IRiotApiService riot, ISettingsStore settings)
    {
        _riot = riot;
        _settings = settings;

        foreach (var region in _riot.Regions)
        {
            Regions.Add(region);
        }

        _selectedRegion = Regions.FirstOrDefault(region => region.Code == _settings.Current.RiotRegionCode)
            ?? Regions.FirstOrDefault()
            ?? new RiotApiRegion();

        SaveKeyCommand = new Command(async () => await SaveKeyAsync(), () => !IsBusy);
        ClearKeyCommand = new Command(async () => await ClearKeyAsync(), () => !IsBusy);
        LoadCommand = new Command(async () => await LoadAsync(), () => !IsBusy);

        _statusText = _riot.HasKey
            ? $"Key {_riot.KeyHint}. Tap Load Riot data."
            : "No Riot API key saved. Make a free key on developer.riotgames.com, then paste it here.";
    }

    public ObservableCollection<RiotApiRegion> Regions { get; } = new();

    public ObservableCollection<string> Incidents { get; } = new();

    public ObservableCollection<string> Notes { get; } = new();

    public RiotApiRegion SelectedRegion
    {
        get => _selectedRegion;
        set => SetProperty(ref _selectedRegion, value ?? Regions.FirstOrDefault() ?? new RiotApiRegion());
    }

    public string KeyInput
    {
        get => _keyInput;
        set => SetProperty(ref _keyInput, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                ((Command)SaveKeyCommand).ChangeCanExecute();
                ((Command)ClearKeyCommand).ChangeCanExecute();
                ((Command)LoadCommand).ChangeCanExecute();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string PatchText
    {
        get => _patchText;
        private set => SetProperty(ref _patchText, value);
    }

    public string ActText
    {
        get => _actText;
        private set => SetProperty(ref _actText, value);
    }

    public string AgentText
    {
        get => _agentText;
        private set => SetProperty(ref _agentText, value);
    }

    public string MapText
    {
        get => _mapText;
        private set => SetProperty(ref _mapText, value);
    }

    public ICommand SaveKeyCommand { get; }

    public ICommand ClearKeyCommand { get; }

    public ICommand LoadCommand { get; }

    public string KeyStateText => _riot.HasKey
        ? $"Key {_riot.KeyHint}. Stored in the Android Keystore, not in a plain file."
        : "No key saved. Nothing is sent anywhere without a key.";

    private async Task SaveKeyAsync()
    {
        IsBusy = true;
        try
        {
            await _riot.SetKeyAsync(KeyInput, CancellationToken.None);
            KeyInput = string.Empty;
            OnPropertyChanged(nameof(KeyStateText));
            StatusText = "Riot API key saved on this phone.";
        }
        catch (ArgumentException ex)
        {
            StatusText = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearKeyAsync()
    {
        IsBusy = true;
        try
        {
            await _riot.ClearKeyAsync(CancellationToken.None);
            OnPropertyChanged(nameof(KeyStateText));
            StatusText = "Riot API key removed from this phone.";
            Incidents.Clear();
            Notes.Clear();
        }
        catch (Exception ex)
        {
            StatusText = "The key could not be removed: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadAsync()
    {
        IsBusy = true;
        Incidents.Clear();
        Notes.Clear();
        StatusText = "Asking Riot's API…";
        try
        {
            var snapshot = await _riot.LoadAsync(SelectedRegion, CancellationToken.None);

            PatchText = snapshot.PatchVersion ?? "unavailable";
            ActText = snapshot.ActiveAct ?? "unavailable";
            AgentText = snapshot.AgentCount > 0 ? snapshot.AgentCount.ToString() : "unavailable";
            MapText = snapshot.MapCount > 0 ? snapshot.MapCount.ToString() : "unavailable";

            StatusText = snapshot.Success
                ? $"Riot {snapshot.Region.DisplayName}: {snapshot.Summary}"
                : $"Riot {snapshot.Region.DisplayName}: unavailable. {snapshot.Notes.FirstOrDefault()}";

            foreach (var line in snapshot.Incidents)
            {
                Incidents.Add(line);
            }

            foreach (var line in snapshot.Notes)
            {
                Notes.Add(line);
            }

            OnPropertyChanged(nameof(KeyStateText));
        }
        catch (Exception ex)
        {
            StatusText = "Riot data failed: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
