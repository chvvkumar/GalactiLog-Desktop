using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GalactiLog.Api;
using GalactiLog.App.Services;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.ViewModels.Settings;
using GalactiLog.App.Views.Settings;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.App.Tests.Views.Settings;

// View smoke tests for the External Tools tab's Local API section: it lays out, binds its
// controls against a populated view-model, shows a new key exactly once, and says nothing in
// internal vocabulary.
public class LocalApiSectionViewTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    private static string ViewPath =>
        Path.Combine(SourceScan.SrcRoot(), "GalactiLog.App", "Views", "Settings", "ExternalToolsTabView.axaml");

    private sealed class Rig
    {
        private readonly List<ApiKeyInfo> _keys = [];

        public List<string> Clipboard { get; } = [];

        public ExternalToolsTabViewModel Tab { get; }

        public Rig(GeneralSettings seed, ApiServerStatus status, bool withSection = true)
        {
            var keys = new ApiKeysViewModel(
                () => [.. _keys],
                (name, canWrite) =>
                {
                    var raw = ApiKeyRepository.KeyPrefix + new string('a', 40);
                    var info = new ApiKeyInfo(
                        Guid.NewGuid(), name, raw[..ApiKeyRepository.PrefixLength], canWrite,
                        new DateTime(2026, 3, 1, 20, 0, 0, DateTimeKind.Utc), null, null);
                    _keys.Add(info);
                    return new CreatedApiKey(info, raw);
                },
                _ => true,
                _ => true,
                Copy,
                post: action => Dispatcher.UIThread.Post(action));
            Tab = new ExternalToolsTabViewModel(
                () => seed,
                mutate => mutate(seed),
                () => [],
                post: action => action(),
                localApi: withSection
                    ? new LocalApiPanel(
                        () => status,
                        _ => { },
                        _ => { },
                        () => { },
                        () => [new LocalNetworkAddress("192.168.1.20", "Ethernet")],
                        Copy,
                        keys)
                    : null);
        }

        private Task Copy(string text)
        {
            Clipboard.Add(text);
            return Task.CompletedTask;
        }
    }

    private static Window Show(Control view)
    {
        var window = new Window { Width = 1000, Height = 1400, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static async Task SettleAsync(Rig rig)
    {
        await rig.Tab.PendingLoad!.WaitAsync(Budget);
        await rig.Tab.ApiKeys!.PendingWork.WaitAsync(Budget);
        Dispatcher.UIThread.RunJobs();
    }

    private static IReadOnlyList<string> VisibleTexts(Control view)
        => [.. view.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(block => block.IsEffectivelyVisible)
            .Select(block => block.Text ?? "")];

    [AvaloniaFact]
    public async Task TheSection_RendersItsControls_BoundToTheStoredSettings()
    {
        var rig = new Rig(
            new GeneralSettings { ApiEnabled = true, ApiPort = 9000, ApiBindAddress = "192.168.1.20" },
            new ApiServerStatus(ApiServerState.Listening, ["http://127.0.0.1:9000", "http://192.168.1.20:9000"]));
        await rig.Tab.PendingLoad!.WaitAsync(Budget);
        var view = new ExternalToolsTabView { DataContext = rig.Tab };
        Show(view);
        await SettleAsync(rig);

        Assert.True(view.FindControl<Border>("LocalApiCard")!.IsEffectivelyVisible);
        Assert.True(view.FindControl<CheckBox>("ApiEnabledBox")!.IsChecked);
        Assert.Equal("9000", view.FindControl<TextBox>("ApiPortBox")!.Text);
        var reach = view.FindControl<ComboBox>("ApiReachBox")!;
        Assert.Equal(2, reach.ItemCount);
        Assert.Equal("192.168.1.20", ((ApiReachOption)reach.SelectedItem!).Address);
        Assert.True(view.FindControl<TextBlock>("ApiReachNote")!.IsEffectivelyVisible);
        Assert.True(view.FindControl<CheckBox>("ApiMcpEnabledBox")!.IsChecked);
        Assert.False(view.FindControl<CheckBox>("ApiMcpAllowNotesBox")!.IsChecked);
        Assert.False(view.FindControl<CheckBox>("ApiMcpAllowScanBox")!.IsChecked);

        var texts = VisibleTexts(view);
        Assert.Contains("Listening on http://127.0.0.1:9000 and http://192.168.1.20:9000", texts);
        Assert.Contains("No keys yet. Create one to let a program connect.", texts);
        Assert.Equal("http://192.168.1.20:9000/api/v1", view.FindControl<SelectableTextBlock>("ApiBaseUrlText")!.Text);
        Assert.Equal("http://192.168.1.20:9000/mcp", view.FindControl<SelectableTextBlock>("ApiMcpUrlText")!.Text);

        // Opening the tab wrote nothing: the settings are as they were stored.
        Assert.Null(rig.Tab.StatusMessage);
    }

    [AvaloniaFact]
    public async Task AFailedStart_ShowsItsReason_AndOffersTryAgain()
    {
        var rig = new Rig(
            new GeneralSettings { ApiEnabled = true },
            ApiServerStatus.Failed("Port 8473 is already in use by another program."));
        await rig.Tab.PendingLoad!.WaitAsync(Budget);
        var view = new ExternalToolsTabView { DataContext = rig.Tab };
        Show(view);
        await SettleAsync(rig);

        Assert.Contains(
            "The local API could not start. Port 8473 is already in use by another program.", VisibleTexts(view));
        Assert.True(view.FindControl<Button>("ApiRetryButton")!.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task ANewKey_IsShownOnceWithItsWarning_AndIsGoneAfterLeavingTheTab()
    {
        var rig = new Rig(new GeneralSettings(), ApiServerStatus.Stopped);
        await rig.Tab.PendingLoad!.WaitAsync(Budget);
        var keys = rig.Tab.ApiKeys!;
        var view = new ExternalToolsTabView { DataContext = rig.Tab };
        var window = Show(view);
        await SettleAsync(rig);
        var callout = view.FindControl<ContentControl>("ApiCreatedKeyCallout")!;
        Assert.False(callout.IsEffectivelyVisible);
        Assert.False(view.FindControl<Button>("ApiCreateKeyButton")!.IsEffectivelyEnabled);

        view.FindControl<TextBox>("ApiNewKeyNameBox")!.Text = "Claude";
        Dispatcher.UIThread.RunJobs();
        Assert.True(view.FindControl<Button>("ApiCreateKeyButton")!.IsEffectivelyEnabled);
        var create = keys.CreateCommand.ExecuteAsync(null);
        await keys.PendingWork.WaitAsync(Budget);
        Dispatcher.UIThread.RunJobs();
        await create.WaitAsync(Budget);

        var raw = ApiKeyRepository.KeyPrefix + new string('a', 40);
        Assert.True(callout.IsEffectivelyVisible);
        Assert.Equal(raw, view.FindControl<SelectableTextBlock>("ApiCreatedKeyText")!.Text);
        var texts = VisibleTexts(view);
        Assert.Contains("Copy this key now. You will not see it again: GalactiLog does not keep it.", texts);

        // The list shows the prefix, never the key.
        var listed = view.FindControl<ItemsControl>("ApiKeyList")!.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? "").ToList();
        Assert.Contains(raw[..ApiKeyRepository.PrefixLength] + "...", listed);
        Assert.DoesNotContain(raw, listed);

        view.FindControl<Button>("ApiCopyKeyButton")!.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(raw, Assert.Single(rig.Clipboard));

        // Leaving the tab forgets it; coming back cannot show it again.
        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(keys.CreatedKey);

        window.Content = view;
        Dispatcher.UIThread.RunJobs();
        await SettleAsync(rig);
        Assert.False(callout.IsEffectivelyVisible);
        Assert.DoesNotContain(raw, VisibleTexts(view));
    }

    [AvaloniaFact]
    public async Task ATabBuiltWithoutTheSection_ShowsNoCard()
    {
        var rig = new Rig(new GeneralSettings(), ApiServerStatus.Stopped, withSection: false);
        await rig.Tab.PendingLoad!.WaitAsync(Budget);
        var view = new ExternalToolsTabView { DataContext = rig.Tab };
        Show(view);

        Assert.False(view.FindControl<Border>("LocalApiCard")!.IsEffectivelyVisible);
    }

    [Fact]
    public void TheSection_MarksBothWriteSwitchesAsOptIn_AndUsesNoInternalNames()
    {
        var source = SourceScan.StripComments(File.ReadAllText(ViewPath));

        Assert.Contains("Allow MCP clients to edit notes (opt-in)", source, StringComparison.Ordinal);
        Assert.Contains("Allow MCP clients to start scans (opt-in)", source, StringComparison.Ordinal);
        foreach (var internalName in new[] { "Kestrel", "ApiServer", "api_keys", "general.api", "bearer", "loopback" })
        {
            Assert.DoesNotContain(internalName, source, StringComparison.OrdinalIgnoreCase);
        }
    }
}
