using System.Text;
using PingPilot.Core.Models;

namespace PingPilot.Gaming.Valorant;

/// <summary>
/// Opens VALORANT's own log file read-only and returns what it says about the session.
/// The file is opened with FileShare.ReadWrite|Delete, so VALORANT keeps writing normally.
/// PingPilot never writes to the log, never changes it and never attaches to the game.
/// </summary>
public sealed class ValorantLogReader
{
    /// <summary>The tail is enough. The log can be many megabytes, so only the end is read.</summary>
    public const long MaxBytesToRead = 4 * 1024 * 1024;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VALORANT",
        "Saved",
        "Logs",
        "ShooterGame.log");

    public Task<ValorantLogStatus> ReadAsync(CancellationToken cancellationToken) =>
        ReadAsync(DefaultPath, cancellationToken);

    public async Task<ValorantLogStatus> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return new ValorantLogStatus
            {
                LogFound = false,
                LogPath = path,
                Notes = new[]
                {
                    "VALORANT has not written a log file on this PC yet. Start VALORANT once, then read again.",
                    "PingPilot only reads this file. It never writes to it and never touches the game."
                }
            };
        }

        var lines = new List<string>();
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                64 * 1024,
                useAsync: true);

            var truncated = stream.Length > MaxBytesToRead;
            if (truncated)
            {
                stream.Seek(-MaxBytesToRead, SeekOrigin.End);
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            if (truncated)
            {
                // The first line may be cut in half. Drop it.
                await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }

            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                lines.Add(line);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ValorantLogStatus
            {
                LogFound = true,
                LogPath = path,
                Notes = new[] { $"The log file exists but could not be read: {ex.Message}" }
            };
        }

        var scan = ValorantLogParser.Parse(lines);
        var notes = new List<string>
        {
            "Region and match state come from VALORANT's own log. PingPilot does not guess them."
        };

        if (scan.Region is null)
        {
            notes.Add("The log has no region line yet. Open the VALORANT lobby or join a match, then read again.");
        }

        return new ValorantLogStatus
        {
            LogFound = true,
            LogPath = path,
            LogWrittenAt = TryGetWriteTime(path),
            Region = scan.Region,
            Shard = scan.Shard,
            MatchState = scan.MatchState,
            MatchId = scan.MatchId,
            Map = scan.Map,
            Agent = scan.Agent,
            Evidence = scan.Evidence,
            Notes = notes
        };
    }

    private static DateTimeOffset? TryGetWriteTime(string path)
    {
        try
        {
            return new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
