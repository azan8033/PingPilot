using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Optimization;

public interface IChangeApplier
{
    Task<ChangeRecord> ApplyAsync(Guid runId, OptimizationRecommendation recommendation, CancellationToken cancellationToken);

    Task<ChangeResult> RollbackAsync(ChangeRecord record, CancellationToken cancellationToken);
}

/// <summary>
/// Applies only auto-applicable, low risk changes: adapter power management and DNS servers.
/// Every other recommendation is guidance. Rollback restores the captured original value and
/// verifies it by reading the setting back.
/// </summary>
public sealed class WindowsChangeApplier : IChangeApplier
{
    private readonly IAdapterSettingsService _adapterSettings;
    private readonly IDnsConfigurator _dnsConfigurator;
    private readonly ILogger<WindowsChangeApplier> _logger;

    public WindowsChangeApplier(
        IAdapterSettingsService adapterSettings,
        IDnsConfigurator dnsConfigurator,
        ILogger<WindowsChangeApplier>? logger = null)
    {
        _adapterSettings = adapterSettings;
        _dnsConfigurator = dnsConfigurator;
        _logger = logger ?? NullLogger<WindowsChangeApplier>.Instance;
    }

    public async Task<ChangeRecord> ApplyAsync(Guid runId, OptimizationRecommendation recommendation, CancellationToken cancellationToken)
    {
        var change = recommendation.Change;
        if (change is null)
        {
            return Skipped(runId, recommendation, "No automatic change is defined for this recommendation.");
        }

        if (!change.AutoApplicable)
        {
            return Skipped(runId, recommendation, "This change needs a manual decision.");
        }

        if (change.Risk is RiskLevel.High)
        {
            return Skipped(runId, recommendation, "High risk changes are never applied automatically.");
        }

        var record = new ChangeRecord
        {
            RunId = runId,
            Timestamp = DateTimeOffset.Now,
            Kind = change.Kind,
            Target = change.Target,
            SettingName = change.SettingName,
            OriginalValue = change.CurrentValue,
            NewValue = change.ProposedValue,
            Reason = recommendation.Title,
            RollbackMethod = recommendation.RollbackPlan
        };

        try
        {
            var result = change.Kind switch
            {
                OptimizationKind.AdapterPowerManagement => await ApplyPowerAsync(change, cancellationToken).ConfigureAwait(false),
                OptimizationKind.DnsServers => await _dnsConfigurator.ApplyAsync(
                    change.Target,
                    change.ProposedValue.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                    cancellationToken).ConfigureAwait(false),
                _ => ChangeResult.Fail($"The change kind {change.Kind} is not auto-applicable.")
            };

            return record with
            {
                Outcome = result.Success ? ChangeOutcome.Applied : ChangeOutcome.Failed,
                Verified = result.Verified,
                Message = result.Message,
                VerificationDetail = result.VerificationDetail
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Change {Kind} failed", change.Kind);
            return record with { Outcome = ChangeOutcome.Failed, Message = ex.Message };
        }
    }

    public async Task<ChangeResult> RollbackAsync(ChangeRecord record, CancellationToken cancellationToken)
    {
        try
        {
            switch (record.Kind)
            {
                case OptimizationKind.AdapterPowerManagement:
                    if (!int.TryParse(record.OriginalValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var original))
                    {
                        return ChangeResult.Fail("The original value is not a number, so a verified rollback is not possible.");
                    }

                    return await ApplyPowerValueAsync(record.Target, original, cancellationToken).ConfigureAwait(false);

                case OptimizationKind.DnsServers:
                    var servers = record.OriginalValue.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    return await _dnsConfigurator.RestoreAsync(record.Target, servers, cancellationToken).ConfigureAwait(false);

                default:
                    return ChangeResult.Fail("This change kind has no automatic rollback.");
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ChangeResult.Fail($"Rollback failed: {ex.Message}");
        }
    }

    private async Task<ChangeResult> ApplyPowerAsync(OptimizationChange change, CancellationToken cancellationToken)
    {
        var result = await _adapterSettings.SetPowerSavingAllowedAsync(change.Target, allowPowerSaving: false, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<ChangeResult> ApplyPowerValueAsync(string adapterId, int value, CancellationToken cancellationToken)
    {
        var allowPowerSaving = (value & 0x18) == 0;
        var current = await _adapterSettings.SetPowerSavingAllowedAsync(adapterId, allowPowerSaving, cancellationToken).ConfigureAwait(false);
        return current;
    }

    private static ChangeRecord Skipped(Guid runId, OptimizationRecommendation recommendation, string message) => new()
    {
        RunId = runId,
        Timestamp = DateTimeOffset.Now,
        Kind = recommendation.Change?.Kind ?? OptimizationKind.Informational,
        Target = recommendation.Change?.Target ?? string.Empty,
        SettingName = recommendation.Change?.SettingName ?? string.Empty,
        OriginalValue = recommendation.Change?.CurrentValue ?? string.Empty,
        NewValue = recommendation.Change?.ProposedValue ?? string.Empty,
        Reason = recommendation.Title,
        RollbackMethod = recommendation.RollbackPlan,
        Outcome = ChangeOutcome.Skipped,
        Message = message
    };
}
