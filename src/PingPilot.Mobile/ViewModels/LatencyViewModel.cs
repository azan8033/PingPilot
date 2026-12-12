using System.Collections.ObjectModel;
using System.Windows.Input;
using PingPilot.Core.Models;
using PingPilot.MobileCore;

namespace PingPilot.Mobile.ViewModels;

/// <summary>Measures real TCP connection time on this phone, several samples in a row.</summary>
public sealed class LatencyViewModel : BaseViewModel
{
    private readonly TcpProbeService _probe;

    private MobileProbeTarget _selectedTarget;
    private int _sampleCount = 10;
    private bool _isBusy;
    private string _statusText = "No measurement yet.";
    private string _averageText = "—";
    private string _minimumText = "—";
    private string _maximumText = "—";
    private string _jitterText = "—";
    private string _lossText = "—";
    private CancellationTokenSource? _cancellation;

    public LatencyViewModel(TcpProbeService probe)
    {
        _probe = probe;
        _selectedTarget = Targets[0];
        StartCommand = new Command(async () => await StartAsync(), () => !IsBusy);
        CancelCommand = new Command(Cancel, () => IsBusy);
    }

    public ObservableCollection<MobileProbeTarget> Targets { get; } = new(MobileProbeCatalog.All);

    public IReadOnlyList<int> SampleOptions { get; } = new[] { 5, 10, 20, 30 };

    public ObservableCollection<string> Samples { get; } = new();

    public MobileProbeTarget SelectedTarget
    {
        get => _selectedTarget;
        set => SetProperty(ref _selectedTarget, value ?? MobileProbeCatalog.All[0]);
    }

    public int SampleCount
    {
        get => _sampleCount;
        set => SetProperty(ref _sampleCount, value <= 0 ? 10 : value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                ((Command)StartCommand).ChangeCanExecute();
                ((Command)CancelCommand).ChangeCanExecute();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string AverageText
    {
        get => _averageText;
        private set => SetProperty(ref _averageText, value);
    }

    public string MinimumText
    {
        get => _minimumText;
        private set => SetProperty(ref _minimumText, value);
    }

    public string MaximumText
    {
        get => _maximumText;
        private set => SetProperty(ref _maximumText, value);
    }

    public string JitterText
    {
        get => _jitterText;
        private set => SetProperty(ref _jitterText, value);
    }

    public string LossText
    {
        get => _lossText;
        private set => SetProperty(ref _lossText, value);
    }

    public ICommand StartCommand { get; }

    public ICommand CancelCommand { get; }

    public string Note =>
        "The number is the time a TCP connection needs. It includes the phone's radio, so it is " +
        "higher than a ping on a PC. Android does not allow a normal app to send ICMP ping packets.";

    private async Task StartAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        Samples.Clear();
        AverageText = MinimumText = MaximumText = JitterText = LossText = "—";
        StatusText = "Measuring…";
        _cancellation = new CancellationTokenSource();

        try
        {
            var snapshot = await _probe
                .MeasureAsync(SelectedTarget, SampleCount, 2000, 250, _cancellation.Token)
                ;

            var stats = snapshot.Statistics;
            if (stats.HasData)
            {
                AverageText = $"{stats.AverageMs:0.0} ms";
                MinimumText = $"{stats.MinimumMs:0.0} ms";
                MaximumText = $"{stats.MaximumMs:0.0} ms";
                JitterText = $"{stats.JitterMs:0.0} ms";
            }

            LossText = $"{stats.LossPercent:0}%";

            foreach (var sample in snapshot.Samples)
            {
                Samples.Add(sample.Success
                    ? $"{sample.Timestamp:HH:mm:ss}  {sample.RoundTripMs:0.0} ms"
                    : $"{sample.Timestamp:HH:mm:ss}  no answer ({sample.Error})");
            }

            StatusText = stats.HasData
                ? $"{SelectedTarget.DisplayName}: {stats.Received} of {stats.Sent} samples answered."
                : $"{SelectedTarget.DisplayName}: no sample answered. The host or port may be blocked.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Measurement cancelled.";
        }
        catch (Exception ex)
        {
            StatusText = "Measurement failed: " + ex.Message;
        }
        finally
        {
            _cancellation.Dispose();
            _cancellation = null;
            IsBusy = false;
        }
    }

    private void Cancel()
    {
        _cancellation?.Cancel();
        StatusText = "Stopping…";
    }
}
