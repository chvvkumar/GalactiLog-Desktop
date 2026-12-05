using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalactiLog.Api;
using GalactiLog.App.Services;
using GalactiLog.Core.Settings;
using Microsoft.Extensions.Logging;

namespace GalactiLog.App.ViewModels.Settings;

/// <summary>
/// What the External Tools tab's Local API section needs from the running application. One
/// record rather than seven more constructor parameters, and null hides the section whole.
/// </summary>
/// <param name="Status">Normally <c>LocalApiService.Status</c>.</param>
/// <param name="SubscribeStatusChanged">Normally
/// <c>handler =&gt; localApi.StatusChanged += handler</c>. Raised off the UI thread.</param>
/// <param name="UnsubscribeStatusChanged">Its pair, called from <c>DisposeCore</c>.</param>
/// <param name="Retry">Normally <c>LocalApiService.Retry</c>.</param>
/// <param name="NetworkAddresses">This computer's IPv4 addresses right now.</param>
/// <param name="CopyText">Normally <c>ShellIntegration.CopyTextAsync</c>.</param>
/// <param name="Keys">The key list, which writes for itself.</param>
public sealed record LocalApiPanel(
    Func<ApiServerStatus> Status,
    Action<EventHandler<ApiServerStatus>> SubscribeStatusChanged,
    Action<EventHandler<ApiServerStatus>> UnsubscribeStatusChanged,
    Action Retry,
    Func<IReadOnlyList<LocalNetworkAddress>> NetworkAddresses,
    Func<string, Task> CopyText,
    ApiKeysViewModel Keys);

/// <summary>One choice of where the local API can be reached from.</summary>
/// <param name="Address">The extra address to listen on, or null for this computer only.</param>
/// <param name="Label">What the list shows.</param>
/// <param name="IsMissing">The stored address is not one this computer has right now.</param>
public sealed record ApiReachOption(string? Address, string Label, bool IsMissing = false);

// The Local API section of the External Tools tab: the six general.api_* settings, the server's
// live status, and the addresses a client needs. Every control saves at once through
// ImmediateSave, like the rest of this tab; the key list beside it is ApiKeysViewModel.
public sealed partial class ExternalToolsTabViewModel
{
    /// <summary>The address every client on this computer uses.</summary>
    public const string LoopbackAddress = "127.0.0.1";

    /// <summary>What the copied client configuration carries where the key goes.</summary>
    public const string KeyPlaceholder = "<your key>";

    private LocalApiPanel? _localApi;

    /// <summary>False when the tab was built without the section's seams; the view hides it.
    /// </summary>
    public bool HasLocalApi => _localApi is not null;

    /// <summary>The key list, or null when <see cref="HasLocalApi"/> is false.</summary>
    public ApiKeysViewModel? ApiKeys => _localApi?.Keys;

    [ObservableProperty]
    public partial bool ApiEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApiBaseUrl), nameof(ApiMcpUrl))]
    public partial string ApiPortText { get; set; } = "";

    [ObservableProperty]
    public partial string? ApiPortError { get; set; }

    /// <summary>"This PC only" first, then one entry per IPv4 address this computer has, then
    /// the stored address when it is not among them.</summary>
    public ObservableCollection<ApiReachOption> ApiReachOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApiBaseUrl), nameof(ApiMcpUrl), nameof(ApiReachesNetwork))]
    public partial ApiReachOption? SelectedApiReach { get; set; }

    /// <summary>True while an address other than this computer's own is chosen, which is when the
    /// view says what that exposes.</summary>
    public bool ApiReachesNetwork => SelectedApiReach?.Address is not null;

    [ObservableProperty]
    public partial bool ApiMcpEnabled { get; set; }

    [ObservableProperty]
    public partial bool ApiMcpAllowNotes { get; set; }

    [ObservableProperty]
    public partial bool ApiMcpAllowScan { get; set; }

    /// <summary>The server's state in one line: off, listening and where, or not running.</summary>
    [ObservableProperty]
    public partial string ApiStatusText { get; private set; } = "";

    /// <summary>Why the server could not start, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasApiStatusError), nameof(CanRetryApi))]
    public partial string? ApiStatusError { get; private set; }

    /// <summary>The server's own warning while it listens on less than was asked for, or null.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasApiStatusWarning), nameof(CanRetryApi))]
    public partial string? ApiStatusWarning { get; private set; }

    public bool HasApiStatusError => ApiStatusError is not null;

    public bool HasApiStatusWarning => ApiStatusWarning is not null;

    /// <summary>Shows "Try again": the server failed, or is up without the chosen address.</summary>
    public bool CanRetryApi => HasApiStatusError || HasApiStatusWarning;

    /// <summary>The REST base address, from the address and port as they are set here.</summary>
    public string ApiBaseUrl => $"http://{ApiHost}:{ApiPortForUrls}/api/v1";

    /// <summary>The MCP endpoint, from the same two values.</summary>
    public string ApiMcpUrl => $"http://{ApiHost}:{ApiPortForUrls}/mcp";

    private string ApiHost => SelectedApiReach?.Address ?? LoopbackAddress;

    // The port as stored. The box can hold a half-typed value for a moment; the addresses shown
    // beside it should not follow that.
    private int ApiPortForUrls => Saved.ApiPort;

    /// <summary>
    /// The ready-to-paste client configuration for the MCP endpoint, with
    /// <see cref="KeyPlaceholder"/> where the key goes. It never carries a real key: this tab
    /// does not have one to give.
    /// </summary>
    internal static string BuildClientConfig(string host, int port)
    {
        var config = new Dictionary<string, object>
        {
            ["mcpServers"] = new Dictionary<string, object>
            {
                ["galactilog"] = new Dictionary<string, object>
                {
                    ["type"] = "http",
                    ["url"] = string.Create(CultureInfo.InvariantCulture, $"http://{host}:{port}/mcp"),
                    ["headers"] = new Dictionary<string, object>
                    {
                        ["Authorization"] = $"Bearer {KeyPlaceholder}",
                    },
                },
            },
        };

        // Relaxed, so the placeholder's angle brackets are written as themselves.
        return JsonSerializer.Serialize(config, ClientConfigJson);
    }

    private static readonly JsonSerializerOptions ClientConfigJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [RelayCommand]
    private async Task CopyClientConfigAsync()
    {
        if (_localApi is null)
        {
            return;
        }

        try
        {
            await _localApi.CopyText(BuildClientConfig(ApiHost, ApiPortForUrls));
            ErrorMessage = null;
            StatusMessage = $"Client configuration copied. Replace {KeyPlaceholder} with one of your keys.";
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Copying the local API client configuration failed");
            StatusMessage = null;
            ErrorMessage = "The client configuration could not be copied.";
        }
    }

    [RelayCommand]
    private void RetryApi() => _localApi?.Retry();

    /// <summary>Re-reads this computer's addresses, for an adapter that came up after the tab was
    /// opened. The choice is kept.</summary>
    [RelayCommand]
    private void RefreshApiAddresses()
    {
        if (!IsReadyToSave)
        {
            return;
        }

        Apply(() => RebuildReachOptions(Saved.ApiBindAddress));
    }

    private void InitializeLocalApi(LocalApiPanel? localApi)
    {
        _localApi = localApi;
        if (localApi is null)
        {
            return;
        }

        localApi.SubscribeStatusChanged(OnApiStatusChanged);
        PublishApiStatus(localApi.Status());
    }

    private void DisposeLocalApi() => _localApi?.UnsubscribeStatusChanged(OnApiStatusChanged);

    // Called from ApplyDocument, so inside Apply: nothing set here is mistaken for a gesture.
    private void ApplyLocalApi(GeneralSettings general)
    {
        if (_localApi is null)
        {
            return;
        }

        ApiEnabled = general.ApiEnabled;
        ApiPortText = general.ApiPort.ToString(CultureInfo.InvariantCulture);
        ApiPortError = null;
        RebuildReachOptions(general.ApiBindAddress);
        ApiMcpEnabled = general.ApiMcpEnabled;
        ApiMcpAllowNotes = general.ApiMcpAllowNotes;
        ApiMcpAllowScan = general.ApiMcpAllowScan;
        NotifyApiUrls();
        PublishApiStatus(_localApi.Status());
    }

    // Must run inside Apply: clearing the list makes a bound selector write null back.
    private void RebuildReachOptions(string? storedAddress)
    {
        if (_localApi is null)
        {
            return;
        }

        var stored = string.IsNullOrWhiteSpace(storedAddress) ? null : storedAddress.Trim();
        var options = new List<ApiReachOption> { new(null, "This PC only") };
        options.AddRange(_localApi.NetworkAddresses()
            .Select(entry => new ApiReachOption(entry.Address, $"{entry.Address} ({entry.AdapterName})")));

        var selected = stored is null
            ? options[0]
            : options.FirstOrDefault(option => string.Equals(option.Address, stored, StringComparison.OrdinalIgnoreCase));
        if (selected is null)
        {
            // Kept in the list and kept selected: the adapter may simply not be up yet, and
            // dropping the choice here would rewrite the setting the next time anything saved.
            selected = new ApiReachOption(stored, $"{stored} (not available right now)", IsMissing: true);
            options.Add(selected);
        }

        ApiReachOptions.Clear();
        foreach (var option in options)
        {
            ApiReachOptions.Add(option);
        }

        SelectedApiReach = selected;
    }

    partial void OnApiEnabledChanged(bool value)
        => SaveApiFlag(
            general => general with { ApiEnabled = value },
            value ? "Local API turned on" : "Local API turned off",
            () => ApiEnabled = !value);

    partial void OnApiMcpEnabledChanged(bool value)
        => SaveApiFlag(
            general => general with { ApiMcpEnabled = value },
            value ? "MCP endpoint turned on" : "MCP endpoint turned off",
            () => ApiMcpEnabled = !value);

    partial void OnApiMcpAllowNotesChanged(bool value)
        => SaveApiFlag(
            general => general with { ApiMcpAllowNotes = value },
            value ? "MCP clients can now edit notes" : "MCP clients can no longer edit notes",
            () => ApiMcpAllowNotes = !value);

    partial void OnApiMcpAllowScanChanged(bool value)
        => SaveApiFlag(
            general => general with { ApiMcpAllowScan = value },
            value ? "MCP clients can now start scans" : "MCP clients can no longer start scans",
            () => ApiMcpAllowScan = !value);

    private void SaveApiFlag(Func<GeneralSettings, GeneralSettings> mutate, string message, Action rollBack)
    {
        if (IsApplying)
        {
            return;
        }

        ImmediateSave(mutate, message, rollBack);
    }

    partial void OnApiPortTextChanged(string value)
    {
        if (IsApplying)
        {
            return;
        }

        var previous = Saved.ApiPort;
        var previousText = previous.ToString(CultureInfo.InvariantCulture);
        if (!int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port is < GeneralSettings.MinApiPort or > GeneralSettings.MaxApiPort)
        {
            ApiPortError = $"Enter a port from {GeneralSettings.MinApiPort} to {GeneralSettings.MaxApiPort}.";
            Apply(() => ApiPortText = previousText);
            return;
        }

        ApiPortError = null;
        if (port == previous)
        {
            return;
        }

        _ = Write(
            general => general with { ApiPort = port },
            onSuccess: () =>
            {
                StatusMessage = $"Local API port set to {port}";
                NotifyApiUrls();
            },
            onFailure: () =>
            {
                StatusMessage = null;
                Apply(() => ApiPortText = previousText);
            });
    }

    partial void OnSelectedApiReachChanged(ApiReachOption? oldValue, ApiReachOption? newValue)
    {
        // Null is the selector losing its items during a rebuild, never a choice.
        if (IsApplying || newValue is null)
        {
            return;
        }

        var address = newValue.Address;
        ImmediateSave(
            general => general with { ApiBindAddress = address },
            address is null ? "Local API limited to this PC" : $"Local API also listening on {address}",
            rollBack: () => SelectedApiReach = oldValue);
    }

    private void NotifyApiUrls()
    {
        OnPropertyChanged(nameof(ApiBaseUrl));
        OnPropertyChanged(nameof(ApiMcpUrl));
    }

    // Raised on whichever thread finished the server's start or stop.
    private void OnApiStatusChanged(object? sender, ApiServerStatus status) => Post(() =>
    {
        if (!IsDisposed)
        {
            PublishApiStatus(status);
        }
    });

    private void PublishApiStatus(ApiServerStatus status)
    {
        switch (status.State)
        {
            case ApiServerState.Listening:
                ApiStatusText = "Listening on " + string.Join(" and ", status.Endpoints);
                ApiStatusError = null;
                ApiStatusWarning = status.Message;
                break;
            case ApiServerState.Failed:
                ApiStatusText = "Not running";
                ApiStatusError = status.Message is { Length: > 0 } reason
                    ? $"The local API could not start. {reason}"
                    : "The local API could not start. See the log for details.";
                ApiStatusWarning = null;
                break;
            default:
                ApiStatusText = "Off";
                ApiStatusError = null;
                ApiStatusWarning = null;
                break;
        }
    }
}
