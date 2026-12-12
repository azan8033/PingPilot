using System.Text.Json;
using System.Text.Json.Serialization;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Security;

namespace PingPilot.Storage;

/// <summary>
/// Settings live in one JSON file under the user's local app data. The payload is protected with
/// DPAPI for the current user when that is available. Writes are atomic: temp file, then replace.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings _current = AppSettings.Default;

    public JsonSettingsStore(AppPaths paths)
    {
        _path = paths.SettingsPath;
    }

    public AppSettings Current => _current;

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path))
            {
                _current = AppSettings.Default;
                return _current;
            }

            var text = await File.ReadAllTextAsync(_path, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                _current = AppSettings.Default;
                return _current;
            }

            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            AppSettings? settings = null;
            if (root.TryGetProperty("protected", out var protectedFlag) && protectedFlag.GetBoolean()
                && root.TryGetProperty("payload", out var payload))
            {
                var plain = DpapiProtector.TryUnprotect(payload.GetString());
                if (plain is not null)
                {
                    settings = JsonSerializer.Deserialize<AppSettings>(plain, SerializerOptions);
                }
            }
            else if (root.TryGetProperty("settings", out var plainSettings))
            {
                settings = plainSettings.Deserialize<AppSettings>(SerializerOptions);
            }

            _current = Sanitize(settings ?? AppSettings.Default);
            return _current;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _current = AppSettings.Default;
            return _current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var sanitized = Sanitize(settings);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var json = JsonSerializer.Serialize(sanitized, SerializerOptions);
            var protectedPayload = DpapiProtector.Protect(json);

            var envelope = new Dictionary<string, object?>
            {
                ["protected"] = protectedPayload is not null,
                ["savedAt"] = DateTimeOffset.Now
            };

            if (protectedPayload is not null)
            {
                envelope["payload"] = protectedPayload;
            }
            else
            {
                envelope["settings"] = sanitized;
            }

            var text = JsonSerializer.Serialize(envelope, SerializerOptions);
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = _path + ".tmp";
            await File.WriteAllTextAsync(tempPath, text, cancellationToken).ConfigureAwait(false);

            if (OperatingSystem.IsWindows())
            {
                File.Move(tempPath, _path, overwrite: true);
            }
            else
            {
                File.Move(tempPath, _path, overwrite: true);
            }

            _current = sanitized;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Clamps every value to a safe range so a hand-edited file cannot break the app.</summary>
    public static AppSettings Sanitize(AppSettings settings) => settings with
    {
        MonitoringIntervalMs = Math.Clamp(settings.MonitoringIntervalMs, 500, 60000),
        HistoryRetentionDays = Math.Clamp(settings.HistoryRetentionDays, 1, 3650),
        ExternalTargets = settings.ExternalTargets.Count > 0
            ? settings.ExternalTargets.Take(8).ToList()
            : AppSettings.DefaultTargets,
        CustomDnsServers = settings.CustomDnsServers
            .Where(InputValidator.IsValidIpv4)
            .Distinct()
            .Take(4)
            .ToList(),
        RiotApiKey = SanitizeRiotKey(settings.RiotApiKey),
        RiotRegionCode = settings.RiotRegionCode is "na" or "eu" or "ap" or "kr" ? settings.RiotRegionCode : "na",
        Bufferbloat = settings.Bufferbloat with
        {
            DownloadCapMbps = Math.Clamp(settings.Bufferbloat.DownloadCapMbps, 1, 100),
            UploadCapMbps = Math.Clamp(settings.Bufferbloat.UploadCapMbps, 1, 50),
            LoadSeconds = Math.Clamp(settings.Bufferbloat.LoadSeconds, 3, 60),
            IdleSamples = Math.Clamp(settings.Bufferbloat.IdleSamples, 3, 60),
            RecoverySamples = Math.Clamp(settings.Bufferbloat.RecoverySamples, 3, 60),
            ProbeIntervalMs = Math.Clamp(settings.Bufferbloat.ProbeIntervalMs, 100, 2000)
        }
    };

    /// <summary>Keeps only a well formed Riot key. Any other text is dropped, never used.</summary>
    private static string SanitizeRiotKey(string? key)
    {
        var trimmed = key?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        var valid = trimmed.Length <= 128
            && trimmed.StartsWith("RGAPI-", StringComparison.OrdinalIgnoreCase)
            && trimmed.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_');

        return valid ? trimmed : string.Empty;
    }
}
