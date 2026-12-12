using PingPilot.MobileCore;

namespace PingPilot.Mobile.Services;

/// <summary>Android Keystore through MAUI SecureStorage. The Riot key never goes to a plain file.</summary>
public sealed class SecureStorageSecrets : ISecretStore
{
    public async Task<string?> GetAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            return await SecureStorage.Default.GetAsync(name).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A restored backup can make the Keystore entry unreadable. Treat it as no key.
            return null;
        }
    }

    public Task SetAsync(string name, string value, CancellationToken cancellationToken) =>
        SecureStorage.Default.SetAsync(name, value);

    public Task RemoveAsync(string name, CancellationToken cancellationToken)
    {
        SecureStorage.Default.Remove(name);
        return Task.CompletedTask;
    }
}
