namespace PingPilot.Core.Models;

/// <summary>Severity used by findings, issues and recommendations.</summary>
public enum Severity
{
    Info,
    Low,
    Medium,
    High,
    Critical
}

/// <summary>Risk of a proposed change. High risk changes are never applied automatically.</summary>
public enum RiskLevel
{
    None,
    Low,
    Medium,
    High
}

/// <summary>Everything PingPilot knows about one network interface. Null means the value is unavailable.</summary>
public sealed record NetworkAdapterInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string? MacAddress { get; init; }
    public Guid? InterfaceGuid { get; init; }
    public bool IsWireless { get; init; }
    public bool IsConnected { get; init; }
    public bool? IsUsb { get; init; }
    public long? LinkSpeedBitsPerSecond { get; init; }
    public string? Ipv4Address { get; init; }
    public string? Ipv6Address { get; init; }
    public string? Gateway { get; init; }
    public string? DhcpServer { get; init; }
    public bool? DhcpEnabled { get; init; }
    public int? InterfaceMetric { get; init; }
    public bool Ipv4Available { get; init; }
    public bool Ipv6Available { get; init; }
    public string? PhysicalMedium { get; init; }
    public string? DriverProvider { get; init; }
    public string? DriverVersion { get; init; }
    public string? DriverDate { get; init; }
    public bool? PowerManagementAllowed { get; init; }
    public IReadOnlyList<string> DnsServers { get; init; } = Array.Empty<string>();

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Description : Name;

    public double? LinkSpeedMbps => LinkSpeedBitsPerSecond is { } speed ? Math.Round(speed / 1_000_000.0, 1) : null;
}

public sealed record RouteEntry(string DestinationPrefix, string NextHop, int Metric, string InterfaceId);

/// <summary>Windows and host facts collected once per session. Missing values stay null.</summary>
public sealed record SystemInventory
{
    public string OsDescription { get; init; } = string.Empty;
    public int OsBuild { get; init; }
    public string Architecture { get; init; } = string.Empty;
    public string? CpuName { get; init; }
    public int? CpuCores { get; init; }
    public long? TotalRamBytes { get; init; }
    public bool IsElevated { get; init; }
    public bool IsWindows { get; init; }
    public DateTimeOffset CollectedAt { get; init; } = DateTimeOffset.Now;

    public double? TotalRamGb => TotalRamBytes is { } ram ? Math.Round(ram / 1073741824.0, 1) : null;
}

/// <summary>A read-only capture of the current Windows network configuration. Used as the rollback baseline.</summary>
public sealed record NetworkConfigurationSnapshot
{
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.Now;
    public IReadOnlyList<NetworkAdapterInfo> Adapters { get; init; } = Array.Empty<NetworkAdapterInfo>();
    public IReadOnlyList<RouteEntry> Routes { get; init; } = Array.Empty<RouteEntry>();
    public string? TcpGlobalSettings { get; init; }
    public string? MtuReport { get; init; }
    public string? HostName { get; init; }
    public string? DnsSuffix { get; init; }
}

/// <summary>Adapter advanced properties read from the driver registry key. Values are text exactly as stored.</summary>
public sealed record AdapterAdvancedProperty(string Name, string Value)
{
    public override string ToString() => $"{Name}={Value}";
}

public sealed record AdapterSettingsSnapshot
{
    public string AdapterId { get; init; } = string.Empty;
    public string? RegistryKeyPath { get; init; }
    public string? DriverDescription { get; init; }
    public string? DriverProvider { get; init; }
    public string? DriverVersion { get; init; }
    public string? DriverDate { get; init; }
    public int? PnpCapabilities { get; init; }
    public bool? PowerSavingAllowed { get; init; }
    public IReadOnlyList<AdapterAdvancedProperty> AdvancedProperties { get; init; } = Array.Empty<AdapterAdvancedProperty>();
    public bool IsAvailable => !string.IsNullOrEmpty(RegistryKeyPath);
}
