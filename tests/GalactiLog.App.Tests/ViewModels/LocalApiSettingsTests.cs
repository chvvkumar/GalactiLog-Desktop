using System.Text.Json;
using GalactiLog.Api;
using GalactiLog.App.Services;
using GalactiLog.App.ViewModels.Settings;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.App.Tests.ViewModels;

// The External Tools tab's Local API section and its key list. Delegates throughout, so every
// case runs with lambdas, no server and no database.
public class LocalApiSettingsTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    private sealed class FakeStore
    {
        public GeneralSettings Current { get; set; } = new();

        public int Writes { get; private set; }

        public Func<GeneralSettings, GeneralSettings>? Refuse { get; set; }

        public GeneralSettings Get() => Current;

        public GeneralSettings Mutate(Func<GeneralSettings, GeneralSettings> mutate)
        {
            var next = mutate(Current);
            Refuse?.Invoke(next);
            Writes++;
            Current = next;
            return Current;
        }
    }

    // An in-memory stand-in for ApiKeyRepository with the same rules.
    private sealed class FakeKeys
    {
        private readonly List<ApiKeyInfo> _keys = [];
        private int _serial;

        public bool ListThrows { get; set; }

        public List<string> RawKeysIssued { get; } = [];

        public IReadOnlyList<ApiKeyInfo> List()
            => ListThrows ? throw new InvalidOperationException("database is locked") : [.. _keys];

        public CreatedApiKey Create(string name, bool canWrite)
        {
            if (name.Length > ApiKeyRepository.MaxNameLength)
            {
                throw new ArgumentException("A key name must be 1 to 100 characters.", nameof(name));
            }

            var raw = ApiKeyRepository.KeyPrefix + (++_serial).ToString("x40");
            RawKeysIssued.Add(raw);
            var info = new ApiKeyInfo(
                Guid.NewGuid(), name, raw[..ApiKeyRepository.PrefixLength], canWrite,
                new DateTime(2026, 3, 1, 20, 0, 0, DateTimeKind.Utc), null, null);
            _keys.Add(info);
            return new CreatedApiKey(info, raw);
        }

        public bool Revoke(Guid id)
        {
            var index = _keys.FindIndex(key => key.Id == id);
            if (index < 0)
            {
                return false;
            }

            _keys[index] = _keys[index] with { RevokedAt = new DateTime(2026, 3, 2, 8, 30, 0, DateTimeKind.Utc) };
            return true;
        }

        public bool Delete(Guid id)
        {
            var key = _keys.Find(candidate => candidate.Id == id);
            if (key is null)
            {
                return false;
            }

            if (!key.IsRevoked)
            {
                throw new InvalidOperationException("Revoke the key first.");
            }

            _keys.Remove(key);
            return true;
        }

        public void Seed(ApiKeyInfo key) => _keys.Add(key);
    }

    private sealed class Rig
    {
        public FakeStore Store { get; } = new();

        public FakeKeys KeyStore { get; } = new();

        public List<string> Clipboard { get; } = [];

        public ApiServerStatus Status { get; set; } = ApiServerStatus.Stopped;

        public EventHandler<ApiServerStatus>? StatusFollowers;

        public int Retries;

        public List<LocalNetworkAddress> Addresses { get; } = [new("192.168.1.20", "Ethernet")];

        public ApiKeysViewModel Keys { get; private set; } = null!;

        public ExternalToolsTabViewModel Tab { get; private set; } = null!;

        public async Task<Rig> BuildAsync()
        {
            Keys = new ApiKeysViewModel(
                KeyStore.List, KeyStore.Create, KeyStore.Revoke, KeyStore.Delete,
                text =>
                {
                    Clipboard.Add(text);
                    return Task.CompletedTask;
                },
                () => new GeneralSettings { Timezone = "UTC", Use24HTime = true },
                post: action => action());
            Tab = new ExternalToolsTabViewModel(
                Store.Get,
                Store.Mutate,
                () => [],
                post: action => action(),
                localApi: new LocalApiPanel(
                    () => Status,
                    handler => StatusFollowers += handler,
                    handler => StatusFollowers -= handler,
                    () => Retries++,
                    () => Addresses,
                    text =>
                    {
                        Clipboard.Add(text);
                        return Task.CompletedTask;
                    },
                    Keys));
            await Tab.PendingLoad!.WaitAsync(Budget);
            return this;
        }

        public Task Settle() => Tab.PendingWrite.WaitAsync(Budget);
    }

    private static Task<Rig> NewRigAsync(GeneralSettings? seed = null)
    {
        var rig = new Rig();
        if (seed is not null)
        {
            rig.Store.Current = seed;
        }

        return rig.BuildAsync();
    }

    // ---- the settings ---------------------------------------------------------------------------

    [Fact]
    public async Task TheSection_ShowsTheStoredSettings_AndWritesNothingWhileLoading()
    {
        var rig = await NewRigAsync(new GeneralSettings
        {
            ApiEnabled = true,
            ApiPort = 9000,
            ApiBindAddress = "192.168.1.20",
            ApiMcpEnabled = false,
            ApiMcpAllowNotes = true,
            ApiMcpAllowScan = true,
        });
        var tab = rig.Tab;

        Assert.True(tab.HasLocalApi);
        Assert.True(tab.ApiEnabled);
        Assert.Equal("9000", tab.ApiPortText);
        Assert.Equal("192.168.1.20", tab.SelectedApiReach!.Address);
        Assert.False(tab.SelectedApiReach.IsMissing);
        Assert.False(tab.ApiMcpEnabled);
        Assert.True(tab.ApiMcpAllowNotes);
        Assert.True(tab.ApiMcpAllowScan);
        Assert.Equal(0, rig.Store.Writes);
    }

    [Fact]
    public async Task ATabBuiltWithoutTheSection_HidesIt()
    {
        var tab = new ExternalToolsTabViewModel(
            () => new GeneralSettings(), mutate => mutate(new GeneralSettings()), () => [], post: action => action());
        await tab.PendingLoad!.WaitAsync(Budget);

        Assert.False(tab.HasLocalApi);
        Assert.Null(tab.ApiKeys);
    }

    [Fact]
    public async Task EachSwitch_SavesAtOnce_AndOnlyItsOwnKey()
    {
        var rig = await NewRigAsync(new GeneralSettings { AstroBinBortle = 4 });
        var tab = rig.Tab;

        tab.ApiEnabled = true;
        await rig.Settle();
        Assert.True(rig.Store.Current.ApiEnabled);
        Assert.Equal("Local API turned on", tab.StatusMessage);

        tab.ApiMcpEnabled = false;
        tab.ApiMcpAllowNotes = true;
        tab.ApiMcpAllowScan = true;
        await rig.Settle();

        var stored = rig.Store.Current;
        Assert.False(stored.ApiMcpEnabled);
        Assert.True(stored.ApiMcpAllowNotes);
        Assert.True(stored.ApiMcpAllowScan);
        Assert.Equal(4, stored.AstroBinBortle);
        Assert.Equal(GeneralSettings.DefaultApiPort, stored.ApiPort);
        Assert.Null(stored.ApiBindAddress);
        Assert.Equal(4, rig.Store.Writes);
    }

    [Fact]
    public async Task TheOptInSwitches_AreOffUntilTurnedOn()
    {
        var rig = await NewRigAsync();

        Assert.False(rig.Tab.ApiEnabled);
        Assert.True(rig.Tab.ApiMcpEnabled);
        Assert.False(rig.Tab.ApiMcpAllowNotes);
        Assert.False(rig.Tab.ApiMcpAllowScan);
    }

    [Fact]
    public async Task AValidPort_IsSaved_AndTheAddressesFollowIt()
    {
        var rig = await NewRigAsync();

        rig.Tab.ApiPortText = " 9123 ";
        await rig.Settle();

        Assert.Equal(9123, rig.Store.Current.ApiPort);
        Assert.Null(rig.Tab.ApiPortError);
        Assert.Equal("http://127.0.0.1:9123/api/v1", rig.Tab.ApiBaseUrl);
        Assert.Equal("http://127.0.0.1:9123/mcp", rig.Tab.ApiMcpUrl);
    }

    [Theory]
    [InlineData("80")]
    [InlineData("1023")]
    [InlineData("65536")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("84.73")]
    public async Task APortOutsideTheRange_IsRefused_TheBoxReverts_AndNothingIsWritten(string typed)
    {
        var rig = await NewRigAsync();

        rig.Tab.ApiPortText = typed;
        await rig.Settle();

        Assert.Equal("Enter a port from 1024 to 65535.", rig.Tab.ApiPortError);
        Assert.Equal("8473", rig.Tab.ApiPortText);
        Assert.Equal(0, rig.Store.Writes);
    }

    [Fact]
    public async Task TheSamePortTypedAgain_WritesNothing()
    {
        var rig = await NewRigAsync();

        rig.Tab.ApiPortText = "08473";
        await rig.Settle();

        Assert.Equal(0, rig.Store.Writes);
        Assert.Null(rig.Tab.ApiPortError);
    }

    [Fact]
    public async Task ASaveTheStoreRefuses_RollsTheControlBack_AndSaysWhy()
    {
        var rig = await NewRigAsync();
        rig.Store.Refuse = _ => throw new SettingsValidationException("general.api_port must be 1024-65535, got 9.");

        rig.Tab.ApiPortText = "9000";
        await rig.Settle();
        Assert.Equal("8473", rig.Tab.ApiPortText);
        Assert.NotNull(rig.Tab.ErrorMessage);

        rig.Tab.ApiEnabled = true;
        await rig.Settle();
        Assert.False(rig.Tab.ApiEnabled);
        Assert.Equal(0, rig.Store.Writes);
    }

    [Fact]
    public async Task TheReachList_OffersThisPcAndEachAddress_AndSavesTheChoice()
    {
        var rig = await NewRigAsync();
        var tab = rig.Tab;

        Assert.Equal(new string?[] { null, "192.168.1.20" }, tab.ApiReachOptions.Select(option => option.Address));
        Assert.Equal("This PC only", tab.ApiReachOptions[0].Label);
        Assert.Equal("192.168.1.20 (Ethernet)", tab.ApiReachOptions[1].Label);
        Assert.Null(tab.SelectedApiReach!.Address);
        Assert.False(tab.ApiReachesNetwork);

        tab.SelectedApiReach = tab.ApiReachOptions[1];
        await rig.Settle();

        Assert.Equal("192.168.1.20", rig.Store.Current.ApiBindAddress);
        Assert.True(tab.ApiReachesNetwork);
        Assert.Equal("http://192.168.1.20:8473/api/v1", tab.ApiBaseUrl);

        tab.SelectedApiReach = tab.ApiReachOptions[0];
        await rig.Settle();

        Assert.Null(rig.Store.Current.ApiBindAddress);
        Assert.Equal("http://127.0.0.1:8473/api/v1", tab.ApiBaseUrl);
    }

    [Fact]
    public async Task AStoredAddressThisPcNoLongerHas_StaysListedAndSelected_AndIsNotRewritten()
    {
        var rig = await NewRigAsync(new GeneralSettings { ApiBindAddress = "100.64.0.7" });
        var tab = rig.Tab;

        var selected = tab.SelectedApiReach!;
        Assert.Equal("100.64.0.7", selected.Address);
        Assert.True(selected.IsMissing);
        Assert.Equal("100.64.0.7 (not available right now)", selected.Label);
        Assert.Contains(selected, tab.ApiReachOptions);

        // The adapter comes up; a refresh finds it and keeps the choice.
        rig.Addresses.Add(new LocalNetworkAddress("100.64.0.7", "Tailscale"));
        tab.RefreshApiAddressesCommand.Execute(null);
        await rig.Settle();

        Assert.Equal("100.64.0.7", tab.SelectedApiReach!.Address);
        Assert.False(tab.SelectedApiReach.IsMissing);
        Assert.Equal(0, rig.Store.Writes);
        Assert.Equal("100.64.0.7", rig.Store.Current.ApiBindAddress);
    }

    // ---- the status line ------------------------------------------------------------------------

    [Fact]
    public async Task TheStatusLine_FollowsTheServer()
    {
        var rig = await NewRigAsync();
        var tab = rig.Tab;
        Assert.Equal("Off", tab.ApiStatusText);
        Assert.False(tab.CanRetryApi);

        rig.StatusFollowers!(this, new ApiServerStatus(ApiServerState.Listening, ["http://127.0.0.1:8473"]));
        Assert.Equal("Listening on http://127.0.0.1:8473", tab.ApiStatusText);
        Assert.False(tab.HasApiStatusWarning);

        rig.StatusFollowers(this, new ApiServerStatus(
            ApiServerState.Listening, ["http://127.0.0.1:8473"], "Could not listen on 100.64.0.7. Listening on this computer only."));
        Assert.Equal("Could not listen on 100.64.0.7. Listening on this computer only.", tab.ApiStatusWarning);
        Assert.True(tab.CanRetryApi);

        rig.StatusFollowers(this, ApiServerStatus.Failed("Port 8473 is already in use by another program."));
        Assert.Equal("Not running", tab.ApiStatusText);
        Assert.Equal(
            "The local API could not start. Port 8473 is already in use by another program.", tab.ApiStatusError);
        Assert.False(tab.HasApiStatusWarning);

        tab.RetryApiCommand.Execute(null);
        Assert.Equal(1, rig.Retries);

        tab.Dispose();
        Assert.Null(rig.StatusFollowers);
    }

    // ---- the client configuration -----------------------------------------------------------------

    [Fact]
    public async Task CopyClientConfiguration_CopiesPasteReadyJson_WithAPlaceholderAndNoKey()
    {
        var rig = await NewRigAsync(new GeneralSettings { ApiPort = 9000, ApiBindAddress = "192.168.1.20" });
        rig.Keys.NewKeyName = "Claude";
        await rig.Keys.CreateCommand.ExecuteAsync(null);

        await rig.Tab.CopyClientConfigCommand.ExecuteAsync(null);

        var copied = Assert.Single(rig.Clipboard);
        using var json = JsonDocument.Parse(copied);
        var server = json.RootElement.GetProperty("mcpServers").GetProperty("galactilog");
        Assert.Equal("http", server.GetProperty("type").GetString());
        Assert.Equal("http://192.168.1.20:9000/mcp", server.GetProperty("url").GetString());
        Assert.Equal("Bearer <your key>", server.GetProperty("headers").GetProperty("Authorization").GetString());

        // Written as itself, so the user sees what to replace.
        Assert.Contains("Bearer <your key>", copied, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.KeyStore.RawKeysIssued.Single(), copied, StringComparison.Ordinal);
        Assert.Contains("<your key>", rig.Tab.StatusMessage, StringComparison.Ordinal);
    }

    // ---- the keys -----------------------------------------------------------------------------

    [Fact]
    public async Task CreatingAKey_ShowsItOnce_ListsOnlyItsPrefix_AndClearsTheForm()
    {
        var rig = await NewRigAsync();
        var keys = rig.Keys;
        await keys.RefreshAsync();
        Assert.True(keys.IsEmpty);
        Assert.False(keys.CreateCommand.CanExecute(null));

        keys.NewKeyName = "  Home Assistant  ";
        keys.NewKeyCanWrite = true;
        Assert.True(keys.CreateCommand.CanExecute(null));
        await keys.CreateCommand.ExecuteAsync(null);

        var raw = rig.KeyStore.RawKeysIssued.Single();
        Assert.Equal(raw, keys.CreatedKey);
        Assert.Equal("Home Assistant", keys.CreatedKeyName);
        Assert.True(keys.HasCreatedKey);
        Assert.Equal("", keys.NewKeyName);
        Assert.False(keys.NewKeyCanWrite);
        Assert.False(keys.IsEmpty);

        var row = Assert.Single(keys.Rows);
        Assert.Equal("Home Assistant", row.Name);
        Assert.Equal(raw[..ApiKeyRepository.PrefixLength] + "...", row.PrefixText);
        Assert.Equal("Read and write", row.AccessText);
        Assert.Equal("2026-03-01 20:00", row.CreatedText);
        Assert.Equal("Never", row.LastUsedText);
        Assert.Equal("Active", row.StateText);

        // No row carries the key itself.
        Assert.DoesNotContain(
            new[] { row.Name, row.PrefixText, row.AccessText, row.CreatedText, row.LastUsedText, row.StateText },
            text => text.Contains(raw, StringComparison.Ordinal));

        await keys.CopyCreatedKeyCommand.ExecuteAsync(null);
        Assert.Equal(raw, Assert.Single(rig.Clipboard));
        Assert.True(keys.CreatedKeyCopied);

        // Dismissed, it is gone for good: a later read of the list cannot bring it back.
        keys.DismissCreatedKeyCommand.Execute(null);
        Assert.Null(keys.CreatedKey);
        Assert.False(keys.HasCreatedKey);
        Assert.False(keys.CopyCreatedKeyCommand.CanExecute(null));
        await keys.RefreshAsync();
        Assert.Null(keys.CreatedKey);
    }

    [Fact]
    public async Task ASecondKey_ReplacesTheFirstOnesOneTimeDisplay()
    {
        var rig = await NewRigAsync();
        rig.Keys.NewKeyName = "one";
        await rig.Keys.CreateCommand.ExecuteAsync(null);
        rig.Keys.NewKeyName = "two";
        await rig.Keys.CreateCommand.ExecuteAsync(null);

        Assert.Equal(rig.KeyStore.RawKeysIssued[1], rig.Keys.CreatedKey);
        Assert.Equal("two", rig.Keys.CreatedKeyName);
        Assert.Equal("Read only", rig.Keys.Rows[1].AccessText);
    }

    [Fact]
    public async Task ANameThatIsTooLong_IsRefusedBeforeAnyWrite()
    {
        var rig = await NewRigAsync();
        rig.Keys.NewKeyName = new string('k', ApiKeyRepository.MaxNameLength + 1);

        await rig.Keys.CreateCommand.ExecuteAsync(null);

        Assert.Equal("A key name can be up to 100 characters.", rig.Keys.ErrorMessage);
        Assert.Empty(rig.KeyStore.RawKeysIssued);
        Assert.Null(rig.Keys.CreatedKey);
    }

    [Fact]
    public async Task RevokeThenDelete_AreEachTwoPresses_AndDeleteIsOnlyOfferedOnceRevoked()
    {
        var rig = await NewRigAsync();
        var keys = rig.Keys;
        keys.NewKeyName = "one";
        await keys.CreateCommand.ExecuteAsync(null);
        keys.NewKeyName = "two";
        await keys.CreateCommand.ExecuteAsync(null);

        var first = keys.Rows[0];
        Assert.True(first.CanRevoke);
        Assert.False(first.IsRevoked);
        Assert.False(first.ConfirmCommand.CanExecute(null));

        // Arming one row disarms the other.
        keys.Rows[1].ArmCommand.Execute(null);
        first.ArmCommand.Execute(null);
        Assert.True(first.ConfirmPending);
        Assert.False(keys.Rows[1].ConfirmPending);
        Assert.Contains("Revoke this key?", first.ConfirmMessage, StringComparison.Ordinal);

        // Cancel leaves it alone.
        first.CancelConfirmCommand.Execute(null);
        await keys.PendingWork.WaitAsync(Budget);
        Assert.False(keys.Rows[0].IsRevoked);

        first.ArmCommand.Execute(null);
        await first.ConfirmCommand.ExecuteAsync(null);

        var revoked = keys.Rows[0];
        Assert.True(revoked.IsRevoked);
        Assert.False(revoked.CanRevoke);
        Assert.Equal("Revoked 2026-03-02 08:30", revoked.StateText);
        Assert.False(revoked.ConfirmPending);
        Assert.Contains("Delete this key", revoked.ConfirmMessage, StringComparison.Ordinal);

        revoked.ArmCommand.Execute(null);
        await revoked.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("two", Assert.Single(keys.Rows).Name);
        Assert.Null(keys.ErrorMessage);
    }

    [Fact]
    public async Task AFailedRead_SaysSo_AndKeepsTheRowsItHad()
    {
        var rig = await NewRigAsync();
        rig.Keys.NewKeyName = "one";
        await rig.Keys.CreateCommand.ExecuteAsync(null);

        rig.KeyStore.ListThrows = true;
        await rig.Keys.RefreshAsync();

        Assert.Equal("The keys could not be read. See the log for details.", rig.Keys.ErrorMessage);
        Assert.Single(rig.Keys.Rows);

        rig.KeyStore.ListThrows = false;
        await rig.Keys.RefreshAsync();
        Assert.Null(rig.Keys.ErrorMessage);
    }

    [Fact]
    public async Task TheKeyList_ShowsLastUsedInTheDisplayZone()
    {
        var rig = await NewRigAsync();
        rig.KeyStore.Seed(new ApiKeyInfo(
            Guid.NewGuid(), "old", "glg_0123abcd", false,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 2, 3, 4, 5, 0, DateTimeKind.Utc),
            null));

        await rig.Keys.RefreshAsync();

        Assert.Equal("2026-02-03 04:05", Assert.Single(rig.Keys.Rows).LastUsedText);
    }

    // ---- with the real repository -------------------------------------------------------------

    [Fact]
    public async Task OverTheRealRepository_ACreatedKeyVerifies_AndARevokedOneDoesNot()
    {
        using var database = new TestSupport.TempDatabase("galactilog-apikeys");
        var repository = new ApiKeyRepository(database.ConnectionString);
        var keys = new ApiKeysViewModel(
            repository.List, repository.Create, repository.Revoke, repository.Delete,
            _ => Task.CompletedTask, post: action => action());

        keys.NewKeyName = "script";
        await keys.CreateCommand.ExecuteAsync(null);
        var raw = keys.CreatedKey!;

        Assert.StartsWith(ApiKeyRepository.KeyPrefix, raw, StringComparison.Ordinal);
        Assert.NotNull(repository.Verify(raw));

        var row = Assert.Single(keys.Rows);
        row.ArmCommand.Execute(null);
        await row.ConfirmCommand.ExecuteAsync(null);
        Assert.Null(repository.Verify(raw));

        var revoked = Assert.Single(keys.Rows);
        revoked.ArmCommand.Execute(null);
        await revoked.ConfirmCommand.ExecuteAsync(null);
        Assert.Empty(keys.Rows);
        Assert.Empty(repository.List());
    }
}
