using GalactiLog.Core.Settings;

namespace GalactiLog.Api;

/// <summary>
/// Everything about the server a setting decides. A record, so two values compare equal exactly
/// when a running server would not have to change, which is how
/// <see cref="ApiServer.ApplyAsync"/> knows whether to restart.
/// </summary>
public sealed record ApiServerOptions
{
    /// <summary>Whether the server runs at all.</summary>
    public bool Enabled { get; init; }

    /// <summary>The TCP port. 0 asks the system for a free one, which only a test wants.</summary>
    public int Port { get; init; } = GeneralSettings.DefaultApiPort;

    /// <summary>One extra interface address to bind beside 127.0.0.1, as an IP literal; null or
    /// empty for loopback only.</summary>
    public string? ExtraBindAddress { get; init; }

    /// <summary>Whether the MCP endpoint is served.</summary>
    public bool McpEnabled { get; init; } = true;

    /// <summary>Whether the MCP endpoint offers <c>update_notes</c>.</summary>
    public bool McpAllowNotes { get; init; }

    /// <summary>Whether the MCP endpoint offers <c>start_scan</c>.</summary>
    public bool McpAllowScan { get; init; }

    /// <summary>The options the six <c>general.api_*</c> settings describe.</summary>
    public static ApiServerOptions FromSettings(GeneralSettings general) => new()
    {
        Enabled = general.ApiEnabled,
        Port = general.ApiPort,
        ExtraBindAddress = string.IsNullOrWhiteSpace(general.ApiBindAddress) ? null : general.ApiBindAddress.Trim(),
        McpEnabled = general.ApiMcpEnabled,
        McpAllowNotes = general.ApiMcpAllowNotes,
        McpAllowScan = general.ApiMcpAllowScan,
    };
}
