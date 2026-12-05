using System.Net;
using System.Net.Http.Headers;
using GalactiLog.Api.Ports;
using GalactiLog.Data;
using GalactiLog.Data.Repositories;
using GalactiLog.Data.Tests;
using Xunit;

namespace GalactiLog.Api.Tests;

// The one class that runs the server with nothing replaced: a migrated database, a key created
// through ApiKeyRepository, and the verifier the application will use. Everything else in this
// assembly fakes the key store.
public class RealKeyStoreTests : IDisposable
{
    private readonly TestDatabaseHandle _db = TestDatabaseFactory.CreateMigratedDatabase();

    public void Dispose() => _db.Dispose();

    private ApiServer MakeServer() => new(
        new ApiHostServices
        {
            Database = new DatabaseConnectionString(_db.ConnectionString),
            Settings = new SettingsStore(new SettingsRepository(_db.ConnectionString)),
            Scan = NullScanControl.Instance,
        },
        new TestSupport.CapturingLoggerFactory());

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string method, string path, string key)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return (await client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task AKeyFromTheRepository_Authenticates_HonoursItsWriteFlag_AndDiesWhenRevoked()
    {
        var keys = new ApiKeyRepository(_db.ConnectionString);
        var read = keys.Create("reader", canWrite: false);
        var write = keys.Create("writer", canWrite: true);
        await using var server = MakeServer();
        var status = await server.StartAsync(new ApiServerOptions { Enabled = true, Port = 0 });
        using var client = new HttpClient { BaseAddress = new Uri(status.Endpoints[0]) };

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "GET", "/api/v1/scan/status", read.RawKey));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, "POST", "/api/v1/scan", read.RawKey));

        // The default scan port refuses, which is a 409 from the handler: the write key got in.
        Assert.Equal(HttpStatusCode.Conflict, await StatusAsync(client, "POST", "/api/v1/scan", write.RawKey));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(client, "GET", "/api/v1/scan/status", read.RawKey.ToUpperInvariant()));

        Assert.NotNull(keys.List().Single(key => key.Id == read.Key.Id).LastUsedAt);

        keys.Revoke(read.Key.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(client, "GET", "/api/v1/scan/status", read.RawKey));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "GET", "/api/v1/scan/status", write.RawKey));
    }
}
