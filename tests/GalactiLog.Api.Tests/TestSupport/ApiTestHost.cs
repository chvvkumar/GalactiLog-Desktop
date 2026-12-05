using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Ports;
using GalactiLog.Data;
using GalactiLog.Data.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GalactiLog.Api.Tests.TestSupport;

// A real ApiServer on a port the system picks, with the host's side faked: keys held in memory,
// a scan that does what the test says, and a logger that keeps what it is given. Requests go
// over a real socket, so what a test sees is what a client sees.
internal sealed class ApiTestHost : IAsyncDisposable
{
    public const string ReadKey = "glg_1111111111111111111111111111111111111111";
    public const string WriteKey = "glg_2222222222222222222222222222222222222222";
    public const string RevokedKey = "glg_3333333333333333333333333333333333333333";

    private ApiTestHost(ApiServer server, FakeKeys keys, FakeScanControl scan, CapturingLoggerFactory log, ManualTime time)
    {
        Server = server;
        Keys = keys;
        Scan = scan;
        Log = log;
        Time = time;
        Client = new HttpClient { BaseAddress = new Uri(server.Status.Endpoints[0]) };
    }

    public ApiServer Server { get; }
    public FakeKeys Keys { get; }
    public FakeScanControl Scan { get; }
    public CapturingLoggerFactory Log { get; }
    public ManualTime Time { get; }
    public HttpClient Client { get; }

    public static async Task<ApiTestHost> StartAsync(
        ApiServerOptions? options = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var keys = new FakeKeys();
        var scan = new FakeScanControl();
        var log = new CapturingLoggerFactory();
        var time = new ManualTime(new DateTimeOffset(2026, 12, 4, 20, 0, 0, TimeSpan.Zero));
        var server = new ApiServer(
            Services(scan),
            log,
            services =>
            {
                services.AddSingleton<IApiKeyVerifier>(keys);
                configureServices?.Invoke(services);
            },
            time);

        var status = await server.StartAsync(options ?? new ApiServerOptions { Enabled = true, Port = 0 });
        if (!status.IsListening)
        {
            throw new InvalidOperationException($"The test server did not start: {status.Message}");
        }

        return new ApiTestHost(server, keys, scan, log, time);
    }

    // The database is never opened by these tests: the key verifier is replaced, the scan area
    // talks to its port, and the other three areas are stubs or fakes.
    public static ApiHostServices Services(IScanControl? scan = null)
    {
        const string unused = "Data Source=unused-by-api-tests.db;Mode=ReadOnly";
        return new ApiHostServices
        {
            Database = new DatabaseConnectionString(unused),
            Settings = new SettingsStore(new SettingsRepository(unused)),
            Scan = scan ?? NullScanControl.Instance,
        };
    }

    public HttpRequestMessage Request(HttpMethod method, string path, string? key = ReadKey)
    {
        var request = new HttpRequestMessage(method, path);
        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return request;
    }

    public Task<HttpResponseMessage> GetAsync(string path, string? key = ReadKey)
        => Client.SendAsync(Request(HttpMethod.Get, path, key));

    public Task<HttpResponseMessage> SendJsonAsync(HttpMethod method, string path, string json, string? key = ReadKey)
    {
        var request = Request(method, path, key);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return Client.SendAsync(request);
    }

    public static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        Xunit.Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Xunit.Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        Xunit.Assert.Single(document.RootElement.EnumerateObject());
        return document.RootElement.GetProperty("detail").GetString();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Server.DisposeAsync();
    }
}

internal sealed class FakeKeys : IApiKeyVerifier
{
    private readonly ConcurrentDictionary<string, ApiCaller> _keys = new(StringComparer.Ordinal)
    {
        [ApiTestHost.ReadKey] = new ApiCaller(Guid.Parse("11111111-1111-1111-1111-111111111111"), "read", CanWrite: false),
        [ApiTestHost.WriteKey] = new ApiCaller(Guid.Parse("22222222-2222-2222-2222-222222222222"), "write", CanWrite: true),
    };

    private int _lookups;

    public int Lookups => _lookups;

    public void Add(string raw, ApiCaller caller) => _keys[raw] = caller;

    public void Revoke(string raw) => _keys.TryRemove(raw, out _);

    public ApiCaller? Verify(string rawKey)
    {
        Interlocked.Increment(ref _lookups);
        return _keys.TryGetValue(rawKey, out var caller) ? caller : null;
    }
}

internal sealed class FakeScanControl : IScanControl
{
    private int _requests;

    public ScanStatusSnapshot Status { get; set; } = ScanStatusSnapshot.Idle;

    public ScanRequestResult NextResult { get; set; } = ScanRequestResult.Started;

    public int Requests => _requests;

    public ScanStatusSnapshot GetStatus() => Status;

    public ScanRequestResult RequestScan()
    {
        Interlocked.Increment(ref _requests);
        return NextResult;
    }
}

internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    private long _ticks = start.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

internal sealed record LogEntry(string Category, LogLevel Level, string Message, Exception? Exception);

internal sealed class CapturingLoggerFactory : ILoggerFactory
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyList<LogEntry> Entries => [.. _entries];

    public string AllText => string.Join("\n", _entries.Select(entry => $"{entry.Category} {entry.Message} {entry.Exception}"));

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _entries);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => entries.Enqueue(new LogEntry(category, logLevel, formatter(state, exception), exception));
    }
}
