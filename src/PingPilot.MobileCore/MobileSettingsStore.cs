using System.Text.Json;
using System.Text.Json.Serialization;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Gaming.Riot;

namespace PingPilot.MobileCore;

/// <summary>
/// Stores one string in the platform secret store. Android uses the Keystore through
/// SecureStorage, so the Riot key is not kept in the settings file.
/// </summary>
public interface ISecretStore
{
    Task<string?> GetAsync(string name, CancellationToken cancellationToken);

    Task SetAsync(string name, string value, CancellationToken cancellationToken);

    Task RemoveAsync(string name, CancellationToken cancellationToken);
}

/// <summary>
/// Settings for the mobile app. They live in one JSON file inside the app's private folder.
/// The Riot key is not written to that file: it goes to the platform secret store.
/// </summary>
public sealed class MobileSettingsStore : ISettingsStore
{
    public const string RiotKeySecretName = "riot_api_key";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;
    private readonly ISecretStore _secrets;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings _current = AppSettings.Default;

    public MobileSettingsStore(string path, ISecretStore secrets)
    {
        _path = path;
        _secrets = secrets;
    }

    public AppSettings Current => _current;

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = AppSettings.Default;
            if (File.Exists(_path))
            {
                try
                {
                    var text = await File.ReadAllTextAsync(_path, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        settings = JsonSerializer.Deserialize<AppSettings>(text, SerializerOptions) ?? AppSettings.Default;
                    }
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    settings = AppSettings.Default;
                }
            }

            var key = await _secrets.GetAsync(RiotKeySecretName, cancellationToken).ConfigureAwait(false);
            _current = Normalize(settings with { RiotApiKey = RiotApiService.LooksLikeRiotKey(key) ? key!.Trim() : string.Empty });
            return _current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var normalized = Normalize(settings);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (string.IsNullOrEmpty(normalized.RiotApiKey))
            {
                await _secrets.RemoveAsync(RiotKeySecretName, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await _secrets.SetAsync(RiotKeySecretName, normalized.RiotApiKey, cancellationToken).ConfigureAwait(false);
            }

            // The key stays out of this file on purpose.
            var onDisk = normalized with { RiotApiKey = string.Empty };
            var json = JsonSerializer.Serialize(onDisk, SerializerOptions);

            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = _path + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, _path, overwrite: true);

            _current = normalized;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Clamps values and drops anything that is not a well formed Riot key or region.</summary>
    public static AppSettings Normalize(AppSettings settings) => settings with
    {
        RiotApiKey = RiotApiService.LooksLikeRiotKey(settings.RiotApiKey) ? settings.RiotApiKey.Trim() : string.Empty,
        RiotRegionCode = RiotRegionCatalog.All.Any(r => r.Code == settings.RiotRegionCode) ? settings.RiotRegionCode : "na"
    };
}
