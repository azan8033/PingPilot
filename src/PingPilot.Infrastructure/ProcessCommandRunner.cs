using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core.Contracts;
using PingPilot.Optimization;

namespace PingPilot.Infrastructure;

/// <summary>
/// Runs Windows tools from a fixed allowlist with a strict timeout. No shell, no redirection and
/// no user supplied command text. Output is captured for parsing and logging.
/// </summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    private readonly ILogger<ProcessCommandRunner> _logger;

    public ProcessCommandRunner(ILogger<ProcessCommandRunner>? logger = null)
    {
        _logger = logger ?? NullLogger<ProcessCommandRunner>.Instance;
    }

    public async Task<CommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var path = CommandPolicy.ResolveExecutable(executable);
        if (path is null)
        {
            return CommandResult.Fail($"'{executable}' is not an allowed tool on this system.");
        }

        var validation = CommandPolicy.Validate(path, arguments);
        if (!validation.Allowed)
        {
            _logger.LogWarning("Refused to run {Executable}: {Reason}", executable, validation.Reason);
            return CommandResult.Fail(validation.Reason ?? "The command was refused.");
        }

        var startInfo = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = startInfo };

        try
        {
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException)
                    {
                        // The process already exited.
                    }
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return CommandResult.Fail($"'{executable}' did not finish within {timeout.TotalSeconds:0} seconds.");
            }

            var output = await outputTask.ConfigureAwait(false);
            var error = await errorTask.ConfigureAwait(false);
            stopwatch.Stop();

            return new CommandResult(process.ExitCode, output, error, stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Running {Executable} failed", executable);
            return CommandResult.Fail(ex.Message);
        }
    }
}
