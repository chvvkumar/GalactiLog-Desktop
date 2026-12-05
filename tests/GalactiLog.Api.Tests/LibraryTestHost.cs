using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Ports;
using GalactiLog.Api.Tests.TestSupport;
using GalactiLog.Data;
using GalactiLog.Data.Entities;
using GalactiLog.Data.Repositories;
using GalactiLog.Data.Tests;
using Microsoft.Extensions.DependencyInjection;

namespace GalactiLog.Api.Tests;

// The server over a real, migrated library database, for the library and notes areas: the two
// services, their queries and the repository are the application's own, and only the key store
// and the clock are replaced. The clock stands at 2026-12-04, so the rolling year of /nights
// starts on 2025-12-04.
internal sealed class LibraryTestHost : IAsyncDisposable
{
    private readonly TestDatabaseHandle _db;
    private readonly ApiServer _server;

    private LibraryTestHost(TestDatabaseHandle db, SettingsStore settings, RecordingChangeNotifier changes, CapturingLoggerFactory log, ApiServer server)
    {
        _db = db;
        _server = server;
        Settings = settings;
        Changes = changes;
        Log = log;
        Mosaics = new MosaicRepository(new DatabaseConnectionString(db.ConnectionString));
        Client = new HttpClient { BaseAddress = new Uri(server.Status.Endpoints[0]) };
    }

    public string ConnectionString => _db.ConnectionString;
    public SettingsStore Settings { get; }
    public RecordingChangeNotifier Changes { get; }
    public CapturingLoggerFactory Log { get; }
    public MosaicRepository Mosaics { get; }
    public HttpClient Client { get; }

    public static async Task<LibraryTestHost> StartAsync(ApiServerOptions? options = null)
    {
        var db = TestDatabaseFactory.CreateMigratedDatabase();
        var settings = new SettingsStore(new SettingsRepository(db.ConnectionString));
        var changes = new RecordingChangeNotifier();
        var log = new CapturingLoggerFactory();
        var server = new ApiServer(
            new ApiHostServices
            {
                Database = new DatabaseConnectionString(db.ConnectionString),
                Settings = settings,
                Changes = changes,
            },
            log,
            services => services.AddSingleton<IApiKeyVerifier>(new FakeKeys()),
            new ManualTime(new DateTimeOffset(2026, 12, 4, 20, 0, 0, TimeSpan.Zero)));

        var status = await server.StartAsync(options ?? new ApiServerOptions { Enabled = true, Port = 0 });
        if (!status.IsListening)
        {
            db.Dispose();
            throw new InvalidOperationException($"The test server did not start: {status.Message}");
        }

        return new LibraryTestHost(db, settings, changes, log, server);
    }

    public Target AddTarget(string name, Action<Target>? configure = null)
        => LibrarySeeder.AddTarget(ConnectionString, name, configure);

    /// <summary>One LIGHT frame of 300 seconds unless <paramref name="configure"/> says otherwise.</summary>
    public Image AddFrame(Guid? targetId, DateOnly night, Action<Image>? configure = null)
        => LibrarySeeder.AddFrame(ConnectionString, targetId, night, configure);

    public void AddFrames(int count, Guid? targetId, DateOnly night, Action<Image>? configure = null)
    {
        for (var i = 0; i < count; i++)
        {
            AddFrame(targetId, night, configure);
        }
    }

    public GalactiLogContext OpenContext(bool tracking = false)
        => new(GalactiLogContextOptions.Create(ConnectionString, tracking));

    public async Task<HttpResponseMessage> GetAsync(string path, string? key = ApiTestHost.ReadKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        Authorize(request, key);
        return await Client.SendAsync(request);
    }

    public async Task<HttpResponseMessage> PutJsonAsync(string path, string json, string? key = ApiTestHost.WriteKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        Authorize(request, key);
        return await Client.SendAsync(request);
    }

    /// <summary>The body of a 200, as text.</summary>
    public async Task<string> BodyAsync(string path)
    {
        var response = await GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Xunit.Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {body}\n{Log.AllText}");
        Xunit.Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        return body;
    }

    /// <summary>The body of a 200, parsed.</summary>
    public async Task<JsonElement> JsonAsync(string path)
    {
        using var document = JsonDocument.Parse(await BodyAsync(path));
        return document.RootElement.Clone();
    }

    private static void Authorize(HttpRequestMessage request, string? key)
    {
        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _server.DisposeAsync();
        _db.Dispose();
    }
}

internal static class JsonAssert
{
    /// <summary>The property names of an object, in the order written.</summary>
    public static string[] Names(JsonElement element) => [.. element.EnumerateObject().Select(property => property.Name)];
}
