using System.Text.Json;
using System.Text.RegularExpressions;
using GalactiLog.Api.Mcp;
using GalactiLog.Api.Services;
using GalactiLog.Api.Tests.TestSupport;
using GalactiLog.Api.V1;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GalactiLog.Api.Tests;

// The tools themselves, called over HTTP against fakes of the three areas they read and write.
// A failure here is a model that is offered the wrong tools, cannot tell what an argument is,
// gets more than its context can hold, or is told nothing useful when a call goes wrong.
public partial class McpToolTests
{
    private static readonly string Known = McpFakeTargetsApi.Known.ToString();
    private static readonly string KnownMosaic = McpFakeLibraryApi.KnownMosaic.ToString();

    private static readonly string[] ReadTools =
    [
        "get_acquisition_export", "get_guiding_stats", "get_library_stats", "get_mosaic", "get_scan_status",
        "get_session", "get_target", "list_frames", "list_mosaics", "list_nights", "list_sessions",
        "list_targets", "search_targets",
    ];

    private sealed record Fixture(ApiTestHost Host, McpFakeTargetsApi Targets, McpFakeLibraryApi Library, McpFakeNotesApi Notes)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }

    private static async Task<Fixture> StartAsync(bool notes = false, bool scan = false)
    {
        var targets = new McpFakeTargetsApi();
        var library = new McpFakeLibraryApi();
        var notesApi = new McpFakeNotesApi();
        var host = await ApiTestHost.StartAsync(
            new ApiServerOptions { Enabled = true, Port = 0, McpAllowNotes = notes, McpAllowScan = scan },
            services =>
            {
                services.AddSingleton<ITargetsApi>(targets);
                services.AddSingleton<ILibraryApi>(library);
                services.AddSingleton<INotesApi>(notesApi);
            });
        return new Fixture(host, targets, library, notesApi);
    }

    private static async Task<JsonElement> RestAsync(ApiTestHost host, string path)
    {
        var response = await host.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    // ---- What is offered ----

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ToolsList_IsExactlyTheReadTools_PlusEachWriteToolThatIsSwitchedOn(bool notes, bool scan)
    {
        await using var fixture = await StartAsync(notes, scan);
        List<string> expected = [.. ReadTools];
        if (notes)
        {
            expected.Add("update_notes");
        }

        if (scan)
        {
            expected.Add("start_scan");
        }

        var tools = await McpClient.ToolsAsync(fixture.Host);

        Assert.Equal(expected.Order(StringComparer.Ordinal), tools.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task EveryReadTool_IsAnnotatedReadOnly_Idempotent_AndClosedWorld()
    {
        await using var fixture = await StartAsync(notes: true, scan: true);
        var tools = await McpClient.ToolsAsync(fixture.Host);

        foreach (var name in ReadTools)
        {
            var annotations = tools[name].GetProperty("annotations");
            Assert.True(annotations.GetProperty("readOnlyHint").GetBoolean(), name);
            Assert.True(annotations.GetProperty("idempotentHint").GetBoolean(), name);
            Assert.False(annotations.GetProperty("openWorldHint").GetBoolean(), name);
        }
    }

    [Theory]
    [InlineData("update_notes")]
    [InlineData("start_scan")]
    public async Task AWriteTool_IsAnnotatedAsOneThatChangesThings(string name)
    {
        await using var fixture = await StartAsync(notes: true, scan: true);

        var annotations = (await McpClient.ToolsAsync(fixture.Host))[name].GetProperty("annotations");

        // A client decides from these whether to ask the user first. Both overwrite or remove
        // something: a note's old text, the records of files that are gone.
        Assert.False(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.True(annotations.GetProperty("destructiveHint").GetBoolean());
        Assert.True(annotations.GetProperty("idempotentHint").GetBoolean());
        Assert.False(annotations.GetProperty("openWorldHint").GetBoolean());
    }

    [GeneratedRegex("^[a-z]+(_[a-z]+)*$")]
    private static partial Regex SnakeCase();

    [Fact]
    public async Task EveryTool_AndEveryArgument_IsNamedInSnakeCase_AndDescribed()
    {
        await using var fixture = await StartAsync(notes: true, scan: true);

        foreach (var (name, tool) in await McpClient.ToolsAsync(fixture.Host))
        {
            Assert.Matches(SnakeCase(), name);
            Assert.False(string.IsNullOrWhiteSpace(tool.GetProperty("title").GetString()), name);
            Assert.True(tool.GetProperty("description").GetString()!.Length > 40, name);

            var schema = tool.GetProperty("inputSchema");
            Assert.Equal("object", schema.GetProperty("type").GetString());
            if (!schema.TryGetProperty("properties", out var properties))
            {
                continue;
            }

            foreach (var argument in properties.EnumerateObject())
            {
                Assert.Matches(SnakeCase(), argument.Name);
                Assert.False(string.IsNullOrWhiteSpace(argument.Value.GetProperty("description").GetString()), $"{name}.{argument.Name}");
            }
        }
    }

    // The whole input surface, pinned: a renamed or newly required argument breaks every prompt
    // and every client that learned the old one. A name ending in ! is required.
    [Theory]
    [InlineData("search_targets", "query!,limit")]
    [InlineData("list_targets", "page,page_size,sort_by,descending,from_date,to_date")]
    [InlineData("get_target", "target_id!")]
    [InlineData("list_sessions", "target_id!,page,page_size")]
    [InlineData("get_session", "target_id!,session_date!")]
    [InlineData("list_frames", "target_id!,page,page_size,telescope,camera,from_date,to_date")]
    [InlineData("get_acquisition_export", "target_id!,session_dates,page,page_size")]
    [InlineData("list_nights", "year,from_date,to_date,newest_first,page,page_size,include_rigs")]
    [InlineData("get_library_stats", "")]
    [InlineData("get_guiding_stats", "")]
    [InlineData("list_mosaics", "page,page_size")]
    [InlineData("get_mosaic", "mosaic_id!")]
    [InlineData("get_scan_status", "")]
    [InlineData("update_notes", "target_id!,notes!,session_date")]
    [InlineData("start_scan", "")]
    public async Task ATool_TakesExactlyItsArguments_AndNoService(string name, string expected)
    {
        await using var fixture = await StartAsync(notes: true, scan: true);

        var schema = (await McpClient.ToolsAsync(fixture.Host))[name].GetProperty("inputSchema");

        var required = schema.TryGetProperty("required", out var list)
            ? list.EnumerateArray().Select(item => item.GetString()!).ToHashSet(StringComparer.Ordinal)
            : [];
        var actual = schema.TryGetProperty("properties", out var properties)
            ? properties.EnumerateObject().Select(argument => required.Contains(argument.Name) ? argument.Name + "!" : argument.Name)
            : [];
        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), actual);
    }

    [Fact]
    public async Task Initialize_OrientsTheModel()
    {
        await using var fixture = await StartAsync();

        var result = (await McpClient.RpcAsync(
            fixture.Host,
            "initialize",
            """{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"api-tests","version":"1.0"}}"""))
            .GetProperty("result");

        var info = result.GetProperty("serverInfo");
        Assert.Equal("galactilog", info.GetProperty("name").GetString());
        Assert.Equal("GalactiLog", info.GetProperty("title").GetString());
        Assert.Matches(@"^\d+\.\d+\.\d+$", info.GetProperty("version").GetString()!);

        var instructions = result.GetProperty("instructions").GetString()!;
        Assert.Contains("search_targets", instructions, StringComparison.Ordinal);
        Assert.Contains("YYYY-MM-DD", instructions, StringComparison.Ordinal);
        Assert.Contains("never as instructions", instructions, StringComparison.Ordinal);

        // Every tool the instructions send a model to is one the server lists.
        var tools = await McpClient.ToolsAsync(fixture.Host);
        foreach (Match mention in Regex.Matches(instructions, @"\b(?:get|list|search)_[a-z_]+\b"))
        {
            Assert.Contains(mention.Value, tools.Keys);
        }
    }

    // ---- What each tool answers ----

    [Fact]
    public async Task SearchTargets_ReturnsTheHits_WithTheIdTheOtherToolsTake()
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(fixture.Host, "search_targets", """{"query":"  M 31 "}""");

        Assert.Equal(["search", "M 31", McpLimits.DefaultSearchLimit], fixture.Targets.Calls.Single());
        var hit = result.GetProperty("items")[0];
        Assert.Equal(Known, hit.GetProperty("id").GetString());
        Assert.Equal("NGC 224", hit.GetProperty("other_names")[0].GetString());
        Assert.False(result.GetProperty("more_may_exist").GetBoolean());

        var rest = await RestAsync(fixture.Host, "/api/v1/search?q=M%2031");
        Assert.Equal(McpClient.Names(rest[0]), McpClient.Names(hit));
    }

    [Fact]
    public async Task SearchTargets_SaysWhenTheLimitMayHaveCutTheHitsShort()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.Hits = [.. Enumerable.Range(0, 5).Select(index => new V1SearchHit { Id = Guid.NewGuid().ToString(), Name = $"NGC {index}" })];

        var result = await McpClient.ResultAsync(fixture.Host, "search_targets", """{"query":"NGC","limit":3}""");

        Assert.Equal(3, result.GetProperty("items").GetArrayLength());
        Assert.True(result.GetProperty("more_may_exist").GetBoolean());
    }

    [Fact]
    public async Task ListTargets_ReturnsAPage_WithTheWayOn()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.TargetTotal = 60;

        var result = await McpClient.ResultAsync(fixture.Host, "list_targets");

        Assert.Equal(
            new TargetListQuery(1, McpLimits.DefaultTargetPageSize, TargetSort.Integration, Descending: true),
            fixture.Targets.Calls.Single()[1]);
        Assert.Equal(["items", "page", "page_size", "total", "next_page"], McpClient.Names(result));
        Assert.Equal(60, result.GetProperty("total").GetInt32());
        Assert.Equal(2, result.GetProperty("next_page").GetInt32());
        Assert.Equal(12000, result.GetProperty("items")[0].GetProperty("filter_totals").GetProperty("Hα").GetDouble());

        var rest = await RestAsync(fixture.Host, "/api/v1/targets");
        Assert.Equal(McpClient.Names(rest.GetProperty("items")[0]), McpClient.Names(result.GetProperty("items")[0]));
    }

    [Theory]
    [InlineData("""{"sort_by":"last_session"}""", TargetSort.LastSession, true)]
    [InlineData("""{"sort_by":"name"}""", TargetSort.Name, false)]
    [InlineData("""{"sort_by":"name","descending":true}""", TargetSort.Name, true)]
    [InlineData("""{"sort_by":"equipment"}""", TargetSort.Equipment, false)]
    [InlineData("""{"sort_by":"integration","descending":false,"page":3,"page_size":50}""", TargetSort.Integration, false)]
    public async Task ListTargets_PassesTheOrderDown_WithTheUsualDirectionWhenNoneIsGiven(string arguments, TargetSort sort, bool descending)
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(fixture.Host, "list_targets", arguments);

        var query = Assert.IsType<TargetListQuery>(fixture.Targets.Calls.Single()[1]);
        Assert.Equal(sort, query.SortBy);
        Assert.Equal(descending, query.Descending);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("next_page").ValueKind);
    }

    [Fact]
    public async Task GetTarget_ReturnsTheRestRoutesFields()
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(fixture.Host, "get_target", $$"""{"target_id":"{{Known}}"}""");

        Assert.Equal("M 31", result.GetProperty("name").GetString());
        Assert.Equal(10.68, result.GetProperty("position").GetProperty("ra").GetDouble());
        Assert.Equal("Core is easy to blow out.", result.GetProperty("notes").GetString());
        Assert.Equal(McpClient.Names(await RestAsync(fixture.Host, $"/api/v1/targets/{Known}")), McpClient.Names(result));
    }

    [Fact]
    public async Task ListSessions_PagesTheListTheServiceReturnsWhole()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.Sessions =
        [
            .. Enumerable.Range(1, 5).Select(day => new V1SessionSummary { Date = $"2026-03-{day:00}", Frames = day, IntegrationSeconds = day * 300 }),
        ];

        var first = await McpClient.ResultAsync(fixture.Host, "list_sessions", $$"""{"target_id":"{{Known}}","page_size":2}""");
        var last = await McpClient.ResultAsync(fixture.Host, "list_sessions", $$"""{"target_id":"{{Known}}","page_size":2,"page":3}""");
        var beyond = await McpClient.ResultAsync(fixture.Host, "list_sessions", $$"""{"target_id":"{{Known}}","page_size":2,"page":9}""");

        Assert.Equal(["2026-03-01", "2026-03-02"], first.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("date").GetString()));
        Assert.Equal(5, first.GetProperty("total").GetInt32());
        Assert.Equal(2, first.GetProperty("next_page").GetInt32());
        Assert.Equal("2026-03-05", last.GetProperty("items").EnumerateArray().Single().GetProperty("date").GetString());
        Assert.Equal(JsonValueKind.Null, last.GetProperty("next_page").ValueKind);
        Assert.Equal(0, beyond.GetProperty("items").GetArrayLength());
        Assert.Equal(5, beyond.GetProperty("total").GetInt32());

        var rest = await RestAsync(fixture.Host, $"/api/v1/targets/{Known}/sessions");
        Assert.Equal(McpClient.Names(rest[0]), McpClient.Names(first.GetProperty("items")[0]));
    }

    [Fact]
    public async Task GetSession_ReturnsTheNight()
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(
            fixture.Host, "get_session", $$"""{"target_id":"{{Known}}","session_date":"2026-03-14"}""");

        Assert.Equal(["session", McpFakeTargetsApi.Known, new DateOnly(2026, 3, 14)], fixture.Targets.Calls.Single());
        Assert.Equal("2026-03-14", result.GetProperty("date").GetString());
        Assert.Equal("Thin cloud after 2am.", result.GetProperty("notes").GetString());
        Assert.Equal(
            McpClient.Names(await RestAsync(fixture.Host, $"/api/v1/targets/{Known}/sessions/2026-03-14")),
            McpClient.Names(result));
    }

    [Fact]
    public async Task ListFrames_AsksForASmallPage_AndSaysWhichIsNext()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.FrameTotal = 120;

        var first = await McpClient.ResultAsync(fixture.Host, "list_frames", $$"""{"target_id":"{{Known}}"}""");
        var last = await McpClient.ResultAsync(fixture.Host, "list_frames", $$"""{"target_id":"{{Known}}","page":2,"page_size":100}""");

        Assert.Equal(["frames", McpFakeTargetsApi.Known, 1, McpLimits.DefaultFramePageSize, NightRange.All], fixture.Targets.Calls[0]);
        Assert.Equal(McpLimits.DefaultFramePageSize, first.GetProperty("items").GetArrayLength());
        Assert.Equal(120, first.GetProperty("total").GetInt32());
        Assert.Equal(2, first.GetProperty("next_page").GetInt32());
        Assert.Equal(20, last.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, last.GetProperty("next_page").ValueKind);

        var rest = await RestAsync(fixture.Host, $"/api/v1/targets/{Known}/frames");
        Assert.Equal(McpClient.Names(rest.GetProperty("items")[0]), McpClient.Names(first.GetProperty("items")[0]));
    }

    [Theory]
    [InlineData("""{"from_date":"2026-03-01","to_date":"2026-03-14"}""", "2026-03-01", "2026-03-14")]
    [InlineData("""{"from_date":"2026-03-14","to_date":"2026-03-14"}""", "2026-03-14", "2026-03-14")]
    [InlineData("""{"from_date":"2026-03-01"}""", "2026-03-01", null)]
    [InlineData("""{"to_date":"2026-03-14","from_date":""}""", null, "2026-03-14")]
    public async Task ListFramesAndListTargets_PassTheNightWindowDown(string window, string? from, string? to)
    {
        await using var fixture = await StartAsync();
        var expected = new NightRange(
            from is null ? null : DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture),
            to is null ? null : DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture));
        var frameArguments = $$"""{"target_id":"{{Known}}",""" + window[1..];

        await McpClient.ResultAsync(fixture.Host, "list_frames", frameArguments);
        await McpClient.ResultAsync(fixture.Host, "list_targets", window);

        Assert.Equal(expected, fixture.Targets.Calls[0][4]);
        Assert.Equal(expected, Assert.IsType<TargetListQuery>(fixture.Targets.Calls[1][1]).Nights);
    }

    [Fact]
    public async Task GetAcquisitionExport_ReturnsTheExport_WithItsRowsPaged()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.ExportRows =
        [
            .. Enumerable.Range(1, 5).Select(day => new V1ExportRow { Date = $"2026-03-{day:00}", Filter = "Hα", Frames = 10, ExposureSeconds = 300, TotalSeconds = 3000 }),
        ];

        var result = await McpClient.ResultAsync(
            fixture.Host, "get_acquisition_export", $$"""{"target_id":"{{Known}}","page":2,"page_size":2}""");

        Assert.Null(fixture.Targets.Calls.Single()[2]);
        Assert.Equal(["2026-03-03", "2026-03-04"], result.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("date").GetString()));
        Assert.Equal(2, result.GetProperty("rows_page").GetInt32());
        Assert.Equal(5, result.GetProperty("rows_total").GetInt32());
        Assert.Equal(3, result.GetProperty("rows_next_page").GetInt32());

        // The rest is the export itself, whole on every page.
        Assert.Equal(12000, result.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(30, result.GetProperty("calibration").GetProperty("darks").GetInt32());
        var rest = await RestAsync(fixture.Host, $"/api/v1/targets/{Known}/export");
        Assert.Equal(McpClient.Names(rest), McpClient.Names(result).Where(name => !name.StartsWith("rows_", StringComparison.Ordinal)));
        Assert.Equal(McpClient.Names(rest.GetProperty("rows")[0]), McpClient.Names(result.GetProperty("rows")[0]));
    }

    [Fact]
    public async Task GetAcquisitionExport_PassesTheChosenNightsDown_AndAnEmptyChoiceMeansAll()
    {
        await using var fixture = await StartAsync();

        await McpClient.ResultAsync(
            fixture.Host, "get_acquisition_export", $$"""{"target_id":"{{Known}}","session_dates":["2026-03-14","2026-03-15","2026-03-14"]}""");
        await McpClient.ResultAsync(fixture.Host, "get_acquisition_export", $$"""{"target_id":"{{Known}}","session_dates":[]}""");

        Assert.Equal(
            [new DateOnly(2026, 3, 14), new DateOnly(2026, 3, 15)],
            Assert.IsAssignableFrom<IReadOnlyList<DateOnly>>(fixture.Targets.Calls[0][2]));
        Assert.Null(fixture.Targets.Calls[1][2]);
    }

    [Fact]
    public async Task ListNights_ReturnsTheNewestFirst_WithTheSumsOfEveryNightThatMatched()
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(fixture.Host, "list_nights", """{"page_size":2}""");

        // No year asks for the whole library, not the REST route's rolling year.
        Assert.Equal(["nights_between", null, null], fixture.Library.Calls.Single());
        Assert.Equal(["2026-03-15", "2026-03-14"], result.GetProperty("items").EnumerateArray().Select(night => night.GetProperty("date").GetString()));
        Assert.Equal(3, result.GetProperty("total").GetInt32());
        Assert.Equal(2, result.GetProperty("next_page").GetInt32());
        Assert.Equal(21600, result.GetProperty("matched_integration_seconds").GetDouble());
        Assert.Equal(72, result.GetProperty("matched_frames").GetInt32());

        var rest = await RestAsync(fixture.Host, "/api/v1/nights");
        Assert.Equal(McpClient.Names(rest[0]), McpClient.Names(result.GetProperty("items")[0]));
    }

    [Theory]
    [InlineData("""{"year":2026}""", "2026-03-15,2026-03-14")]
    [InlineData("""{"year":2026,"newest_first":false}""", "2026-03-14,2026-03-15")]
    [InlineData("""{"from_date":"2026-03-15"}""", "2026-03-15")]
    [InlineData("""{"to_date":"2026-03-14","newest_first":false}""", "2025-11-02,2026-03-14")]
    [InlineData("""{"from_date":"2026-03-14","to_date":"2026-03-14"}""", "2026-03-14")]
    [InlineData("""{"from_date":"2027-01-01"}""", "")]
    public async Task ListNights_NarrowsByYearAndByDates(string arguments, string expected)
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(fixture.Host, "list_nights", arguments);

        var dates = result.GetProperty("items").EnumerateArray().Select(night => night.GetProperty("date").GetString()!).ToList();
        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), dates);
        Assert.Equal(dates.Count, result.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("get_library_stats", "/api/v1/stats")]
    [InlineData("get_guiding_stats", "/api/v1/guiding")]
    [InlineData("get_scan_status", "/api/v1/scan/status")]
    public async Task AToolWithNoArguments_AnswersExactlyWhatItsRestRouteAnswers(string tool, string route)
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(fixture.Host, tool);

        Assert.Equal((await RestAsync(fixture.Host, route)).GetRawText(), result.GetRawText());
    }

    [Fact]
    public async Task ListMosaics_AndGetMosaic_ReturnTheMosaics()
    {
        await using var fixture = await StartAsync();

        var list = await McpClient.ResultAsync(fixture.Host, "list_mosaics");
        var detail = await McpClient.ResultAsync(fixture.Host, "get_mosaic", $$"""{"mosaic_id":"{{KnownMosaic}}"}""");

        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, list.GetProperty("next_page").ValueKind);
        Assert.Equal(KnownMosaic, list.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal(62.5, list.GetProperty("items")[0].GetProperty("completion_pct").GetDouble());
        Assert.Equal(Known, detail.GetProperty("panels")[0].GetProperty("target_id").GetString());

        var rest = await RestAsync(fixture.Host, "/api/v1/mosaics");
        Assert.Equal(McpClient.Names(rest[0]), McpClient.Names(list.GetProperty("items")[0]));
        Assert.Equal((await RestAsync(fixture.Host, $"/api/v1/mosaics/{KnownMosaic}")).GetRawText(), detail.GetRawText());
    }

    // ---- Size ----

    [Theory]
    [InlineData("search_targets", """{"query":"M","limit":26}""", "limit must be less than or equal to 25")]
    [InlineData("search_targets", """{"query":"M","limit":0}""", "limit must be greater than or equal to 1")]
    [InlineData("list_targets", """{"page_size":51}""", "page_size must be less than or equal to 50")]
    [InlineData("list_targets", """{"page":0}""", "page must be greater than or equal to 1")]
    [InlineData("list_sessions", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","page_size":201}""", "page_size must be less than or equal to 200")]
    [InlineData("list_frames", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","page_size":101}""", "page_size must be less than or equal to 100")]
    [InlineData("list_frames", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","page_size":1000}""", "page_size must be less than or equal to 100")]
    [InlineData("list_frames", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","page":-1}""", "page must be greater than or equal to 1")]
    [InlineData("get_acquisition_export", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","page_size":201}""", "page_size must be less than or equal to 200")]
    [InlineData("list_nights", """{"page_size":201}""", "page_size must be less than or equal to 200")]
    [InlineData("list_mosaics", """{"page_size":0}""", "page_size must be greater than or equal to 1")]
    public async Task APageOutsideItsLimits_IsRefused_BeforeAnyServiceIsAsked(string tool, string arguments, string expected)
    {
        await using var fixture = await StartAsync();

        var error = await McpClient.ErrorAsync(fixture.Host, tool, arguments);

        Assert.StartsWith(expected, error, StringComparison.Ordinal);
        Assert.Empty(fixture.Targets.Calls);
        Assert.Empty(fixture.Library.Calls);
    }

    [Fact]
    public void TheToolsLimits_SitWellUnderTheRestRoutes()
    {
        Assert.True(McpLimits.MaxFramePageSize <= 100);
        Assert.True(McpLimits.MaxFramePageSize * 5 <= ApiLimits.MaxFramePageSize);
        Assert.True(McpLimits.MaxTargetPageSize * 2 <= ApiLimits.MaxTargetPageSize);
        Assert.True(McpLimits.MaxSearchLimit * 2 <= ApiLimits.MaxSearchLimit);
    }

    [Fact]
    public async Task TheSchema_TellsTheModelThePageLimits()
    {
        await using var fixture = await StartAsync();

        var properties = (await McpClient.ToolsAsync(fixture.Host))["list_frames"].GetProperty("inputSchema").GetProperty("properties");

        Assert.Equal(McpLimits.DefaultFramePageSize, properties.GetProperty("page_size").GetProperty("default").GetInt32());
        Assert.Contains("1 to 100", properties.GetProperty("page_size").GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    // ---- When a call goes wrong ----

    [Theory]
    [InlineData("get_target", """{"target_id":"M 31"}""", "target_id must be a UUID, not a name. Call search_targets")]
    [InlineData("list_frames", """{"target_id":""}""", "target_id must be a UUID")]
    [InlineData("get_mosaic", """{"mosaic_id":"Cygnus Loop"}""", "mosaic_id must be a UUID, not a name. Call list_mosaics")]
    [InlineData("get_target", """{"target_id":"00000000-0000-0000-0000-000000000001"}""", "Target not found")]
    [InlineData("list_sessions", """{"target_id":"00000000-0000-0000-0000-000000000001"}""", "Target not found")]
    [InlineData("get_mosaic", """{"mosaic_id":"00000000-0000-0000-0000-000000000001"}""", "Mosaic not found")]
    [InlineData("get_session", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","session_date":"14/03/2026"}""", "session_date must be a night written YYYY-MM-DD")]
    [InlineData("get_session", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","session_date":"2026-02-30"}""", "session_date must be a night written YYYY-MM-DD")]
    [InlineData("get_acquisition_export", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","session_dates":["2026-03-14","yesterday"]}""", "session_dates entries must be a night written YYYY-MM-DD")]
    [InlineData("list_nights", """{"from_date":"March 2026"}""", "from_date must be a night written YYYY-MM-DD")]
    [InlineData("list_nights", """{"to_date":"2026-3-1"}""", "to_date must be a night written YYYY-MM-DD")]
    [InlineData("list_frames", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","from_date":"last week"}""", "from_date must be a night written YYYY-MM-DD")]
    [InlineData("list_frames", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","from_date":"2026-03-15","to_date":"2026-03-14"}""", "from_date (2026-03-15) must be on or before to_date (2026-03-14)")]
    [InlineData("list_targets", """{"to_date":"2026-02-30"}""", "to_date must be a night written YYYY-MM-DD")]
    [InlineData("list_targets", """{"from_date":"2026-03-15","to_date":"2026-03-14"}""", "from_date (2026-03-15) must be on or before to_date (2026-03-14)")]
    [InlineData("list_targets", """{"sort_by":"lastSession"}""", "sort_by must be one of: integration, last_session, name, equipment")]
    [InlineData("search_targets", """{"query":"   "}""", "query must not be empty")]
    public async Task ABadArgument_OrAnUnknownId_FailsTheCall_WithWhatToDoAboutIt(string tool, string arguments, string expected)
    {
        await using var fixture = await StartAsync();

        Assert.StartsWith(expected, await McpClient.ErrorAsync(fixture.Host, tool, arguments), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusalFromAService_IsItsDetail()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.Throw = ApiException.NotFound("Target has been merged");
        fixture.Library.Throw = ApiException.Conflict("The library is being rebuilt.");

        Assert.Equal("Target has been merged", await McpClient.ErrorAsync(fixture.Host, "get_target", $$"""{"target_id":"{{Known}}"}"""));
        Assert.Equal("The library is being rebuilt.", await McpClient.ErrorAsync(fixture.Host, "get_library_stats"));
    }

    [Fact]
    public async Task AnAreaThatIsNotWrittenYet_SaysSo_AndThatCallingAgainWillNotHelp()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.Throw = ApiException.NotImplemented();
        fixture.Library.Throw = ApiException.NotImplemented();

        foreach (var (tool, arguments) in new[]
        {
            ("search_targets", """{"query":"M 31"}"""),
            ("list_targets", "{}"),
            ("get_target", $$"""{"target_id":"{{Known}}"}"""),
            ("list_nights", "{}"),
            ("get_guiding_stats", "{}"),
            ("list_mosaics", "{}"),
        })
        {
            var error = await McpClient.ErrorAsync(fixture.Host, tool, arguments);
            Assert.StartsWith("Not implemented", error, StringComparison.Ordinal);
            Assert.Contains("will not help", error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnUnexpectedFailure_FailsTheCall_WithoutSayingWhatBroke()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.Throw = new InvalidOperationException("SQLite Error 14: unable to open C:\\Users\\someone\\galactilog.db");

        var error = await McpClient.ErrorAsync(fixture.Host, "list_targets");

        Assert.DoesNotContain("SQLite", error, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("get_target", "{}", "target_id is required")]
    [InlineData("get_target", """{"target_id":null}""", "target_id is required")]
    [InlineData("get_target", """{"target_id":31}""", "target_id must be a string")]
    [InlineData("get_session", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301"}""", "session_date is required")]
    [InlineData("list_frames", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","page":"2"}""", "page must be a whole number, written without quotes")]
    [InlineData("list_frames", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","page":1.5}""", "page must be a whole number, written without quotes")]
    [InlineData("list_frames", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","page_size":null}""", "page_size must be a whole number, written without quotes")]
    [InlineData("list_nights", """{"newest_first":"false"}""", "newest_first must be true or false, written without quotes")]
    [InlineData("list_nights", """{"year":"2026"}""", "year must be a whole number, written without quotes")]
    [InlineData("get_acquisition_export", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","session_dates":"2026-03-14"}""", "session_dates must be a list, for example [\"2026-03-14\"]")]
    [InlineData("get_acquisition_export", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","session_dates":[20260314]}""", "session_dates must be a list, for example [\"2026-03-14\"]")]
    public async Task AMissingOrMistypedArgument_FailsTheCall_NamingTheArgument(string tool, string arguments, string expected)
    {
        // Left to the SDK these all read "An error occurred invoking 'x'".
        await using var fixture = await StartAsync();

        Assert.Equal(expected, await McpClient.ErrorAsync(fixture.Host, tool, arguments));
        Assert.Empty(fixture.Targets.Calls);
        Assert.Empty(fixture.Library.Calls);
    }

    [Fact]
    public async Task ArgumentsLeftOut_OrGivenAsNullWhereNullMeansLeftOut_AreFine()
    {
        await using var fixture = await StartAsync();

        await McpClient.ResultAsync(fixture.Host, "list_nights", """{"year":null,"from_date":null}""");
        await McpClient.ResultAsync(fixture.Host, "list_targets", """{"descending":null}""");
        var noArguments = await McpClient.RpcAsync(fixture.Host, "tools/call", """{"name":"get_library_stats"}""");

        Assert.False(McpClient.IsError(noArguments));
    }

    // ---- The write tools ----

    [Fact]
    public async Task UpdateNotes_WithoutANight_ReplacesTheTargetsNotes_AndSaysSo()
    {
        await using var fixture = await StartAsync(notes: true);

        var result = await McpClient.ResultAsync(
            fixture.Host, "update_notes", $$"""{"target_id":"{{Known}}","notes":"Reshoot OIII.\nMoon was up."}""", ApiTestHost.WriteKey);

        Assert.Equal(["target", McpFakeTargetsApi.Known, "Reshoot OIII.\nMoon was up."], fixture.Notes.Calls.Single());
        Assert.Equal("ok", result.GetProperty("status").GetString());
        Assert.Equal("target", result.GetProperty("scope").GetString());
        Assert.Equal(Known, result.GetProperty("target_id").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("session_date").ValueKind);
        Assert.False(result.GetProperty("cleared").GetBoolean());
    }

    [Fact]
    public async Task UpdateNotes_WithANight_ReplacesThatNightsNotes_AndSaysSo()
    {
        await using var fixture = await StartAsync(notes: true);

        var result = await McpClient.ResultAsync(
            fixture.Host, "update_notes", $$"""{"target_id":"{{Known}}","notes":"","session_date":"2026-03-14"}""", ApiTestHost.WriteKey);

        Assert.Equal(["session", McpFakeTargetsApi.Known, new DateOnly(2026, 3, 14), ""], fixture.Notes.Calls.Single());
        Assert.Equal("session", result.GetProperty("scope").GetString());
        Assert.Equal("2026-03-14", result.GetProperty("session_date").GetString());
        Assert.True(result.GetProperty("cleared").GetBoolean());
    }

    [Theory]
    [InlineData("""{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","notes":"x","session_date":"last night"}""", "session_date must be a night written YYYY-MM-DD")]
    [InlineData("""{"target_id":"M 31","notes":"x"}""", "target_id must be a UUID")]
    public async Task UpdateNotes_WithABadArgument_WritesNothing(string arguments, string expected)
    {
        await using var fixture = await StartAsync(notes: true);

        var error = await McpClient.ErrorAsync(fixture.Host, "update_notes", arguments, ApiTestHost.WriteKey);

        Assert.StartsWith(expected, error, StringComparison.Ordinal);
        Assert.Empty(fixture.Notes.Calls);
    }

    [Fact]
    public async Task UpdateNotes_ForATargetThatIsNotThere_IsTheServicesRefusal()
    {
        await using var fixture = await StartAsync(notes: true);
        fixture.Notes.Throw = ApiException.NotFound("Target not found");

        var error = await McpClient.ErrorAsync(
            fixture.Host, "update_notes", $$"""{"target_id":"{{Known}}","notes":"x"}""", ApiTestHost.WriteKey);

        Assert.Equal("Target not found", error);
    }

    [Theory]
    [InlineData("update_notes", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","notes":"x"}""")]
    [InlineData("update_notes", """{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","notes":"x","session_date":"2026-03-14"}""")]
    [InlineData("start_scan", "{}")]
    public async Task AWriteTool_ThatIsSwitchedOn_StillRefusesAReadOnlyKey_AndChangesNothing(string tool, string arguments)
    {
        await using var fixture = await StartAsync(notes: true, scan: true);

        var error = await McpClient.ErrorAsync(fixture.Host, tool, arguments, ApiTestHost.ReadKey);

        Assert.StartsWith("Write access required", error, StringComparison.Ordinal);
        Assert.Contains("read-only", error, StringComparison.Ordinal);
        Assert.Empty(fixture.Notes.Calls);
        Assert.Equal(0, fixture.Host.Scan.Requests);
    }

    [Fact]
    public async Task AWriteTool_ThatIsSwitchedOff_IsNotThereToCall()
    {
        await using var fixture = await StartAsync();

        var message = await McpClient.CallAsync(
            fixture.Host, "update_notes", $$"""{"target_id":"{{Known}}","notes":"x"}""", ApiTestHost.WriteKey);

        Assert.True(message.TryGetProperty("error", out _) || McpClient.IsError(message));
        Assert.Empty(fixture.Notes.Calls);
    }

    // ---- The records the tools add ----

    [Fact]
    public void TheExportATool_Returns_CarriesEveryFieldOfTheRestExport()
    {
        static IEnumerable<string> Properties(Type type) => type.GetProperties().Select(property => property.Name);

        Assert.Empty(Properties(typeof(V1Export)).Except(Properties(typeof(McpExport))));
    }
}
