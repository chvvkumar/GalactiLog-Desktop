using System.ComponentModel;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Services;
using GalactiLog.Api.V1;
using ModelContextProtocol.Server;

namespace GalactiLog.Api.Mcp.Tools;

// The worked example of both kinds of tool. See McpToolCatalog for the rules they follow.

[McpServerToolType]
public static class ScanReadTools
{
    [McpServerTool(Name = "get_scan_status", Title = "Scan status", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Reports whether GalactiLog is scanning the library folders for new frames right now. " +
        "state is idle, scanning (walking the folders), ingesting (reading the files found) or " +
        "complete; while running, total, completed, failed and percent give the progress in " +
        "files. started_at and completed_at are Unix times in seconds. Frames found by a scan " +
        "that is still running may not be in the other tools' answers yet.")]
    public static Task<V1ScanStatus> GetScanStatus(IScanApi scan, CancellationToken ct = default)
        => scan.GetStatusAsync(ct);
}

// Registered only while general.api_mcp_allow_scan is on.
[McpServerToolType]
public static class ScanWriteTools
{
    // Marked destructive because a scan is not only additive: it also drops the catalogue's
    // records of files that are no longer on disk. Idempotent because a second call changes
    // nothing a first did not, it only queues one more pass over the same folders.
    [McpServerTool(Name = "start_scan", Title = "Start a scan", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Starts a scan of the user's library folders, which adds new frames to the log, updates " +
        "changed ones and removes the records of files that are gone. It takes no arguments and " +
        "returns at once: status is \"started\", or \"queued\" when a scan was already running " +
        "and another will follow it. A scan can run for minutes; follow it with get_scan_status " +
        "rather than calling this again. Needs an API key with write access.")]
    public static Task<V1ScanAccepted> StartScan(ApiCallerAccessor caller, IScanApi scan, CancellationToken ct = default)
    {
        caller.RequireWrite();
        return scan.StartAsync(ct);
    }
}
