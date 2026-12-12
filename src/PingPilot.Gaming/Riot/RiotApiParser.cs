using System.Text.Json;

namespace PingPilot.Gaming.Riot;

/// <summary>Values from Riot's VAL-CONTENT v1 response. Pure text work, no network.</summary>
public sealed record RiotContentInfo(string? PatchVersion, string? ActiveAct, int AgentCount, int MapCount);

/// <summary>
/// Reads the Riot API JSON. Every field is optional: if Riot changes or omits a value,
/// the value stays empty instead of being guessed.
/// </summary>
public static class RiotApiParser
{
    public static RiotContentInfo ParseContent(string json)
    {
        using var document = Parse(json);
        if (document is null)
        {
            return new RiotContentInfo(null, null, 0, 0);
        }

        var root = document.RootElement;
        var version = ReadString(root, "version");
        var agents = CountArray(root, "characters");
        var maps = CountArray(root, "maps");
        var act = ReadActiveAct(root);

        return new RiotContentInfo(version, act, agents, maps);
    }

    /// <summary>Incident and maintenance lines from Riot's VAL-STATUS v1 response.</summary>
    public static IReadOnlyList<string> ParseStatus(string json)
    {
        using var document = Parse(json);
        if (document is null)
        {
            return Array.Empty<string>();
        }

        var root = document.RootElement;
        var lines = new List<string>();

        if (root.TryGetProperty("maintenance", out var maintenance)
            && maintenance.ValueKind == JsonValueKind.Object
            && ReadString(maintenance, "maintenance_status") is { Length: > 0 } maintenanceStatus)
        {
            lines.Add($"Maintenance: {maintenanceStatus}");
        }

        if (root.TryGetProperty("incidents", out var incidents) && incidents.ValueKind == JsonValueKind.Array)
        {
            foreach (var incident in incidents.EnumerateArray())
            {
                if (incident.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var severity = ReadString(incident, "incident_severity") ?? "incident";
                var title = ReadFirstTitle(incident) ?? "no title";
                lines.Add($"{severity}: {title}");
            }
        }

        return lines;
    }

    private static JsonDocument? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadActiveAct(JsonElement root)
    {
        if (!root.TryGetProperty("acts", out var acts) || acts.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? fallback = null;
        foreach (var act in acts.EnumerateArray())
        {
            if (act.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = ReadString(act, "name");
            if (name is null)
            {
                continue;
            }

            fallback ??= name;
            if (act.TryGetProperty("isActive", out var active) && active.ValueKind == JsonValueKind.True)
            {
                return name;
            }
        }

        return fallback;
    }

    private static string? ReadFirstTitle(JsonElement incident)
    {
        if (!incident.TryGetProperty("titles", out var titles) || titles.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var title in titles.EnumerateArray())
        {
            if (title.ValueKind == JsonValueKind.Object && ReadString(title, "content") is { Length: > 0 } content)
            {
                return content;
            }
        }

        return null;
    }

    private static string? ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString() is { Length: > 0 } text ? text : null;
    }

    private static int CountArray(JsonElement element, string property) =>
        element.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.GetArrayLength()
            : 0;
}
