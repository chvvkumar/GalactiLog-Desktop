using System.Net;
using System.Text.Json;
using GalactiLog.Api.Ports;
using GalactiLog.Api.Tests.TestSupport;
using Xunit;

namespace GalactiLog.Api.Tests;

// The scan area, end to end: the one area whose service is written, and the example the others
// follow.
public class ScanRouteTests
{
    [Fact]
    public async Task Status_WithNoScanEverRun_IsIdle_WithEveryFieldOfTheWebsModel()
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.GetAsync("/api/v1/scan/status");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            """{"state":"idle","running":false,"pending_rescan":false,"started_at":null,"completed_at":null,"discovered":0,"total":0,"completed":0,"failed":0,"percent":0,"message":""}""",
            body);
    }

    [Fact]
    public async Task Status_ReportsTheHostsSnapshot()
    {
        await using var host = await ApiTestHost.StartAsync();
        host.Scan.Status = new ScanStatusSnapshot(
            "ingesting", Running: true, PendingRescan: true,
            StartedAt: DateTimeOffset.FromUnixTimeMilliseconds(1_796_000_000_500),
            Discovered: 400, Total: 120, Completed: 30, Failed: 2, Percent: 25, Message: "Ingesting 30 of 120");

        using var document = JsonDocument.Parse(await (await host.GetAsync("/api/v1/scan/status")).Content.ReadAsStringAsync());
        var status = document.RootElement;

        Assert.Equal("ingesting", status.GetProperty("state").GetString());
        Assert.True(status.GetProperty("running").GetBoolean());
        Assert.True(status.GetProperty("pending_rescan").GetBoolean());
        Assert.Equal(1_796_000_000.5, status.GetProperty("started_at").GetDouble());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("completed_at").ValueKind);
        Assert.Equal(400, status.GetProperty("discovered").GetInt32());
        Assert.Equal(120, status.GetProperty("total").GetInt32());
        Assert.Equal(30, status.GetProperty("completed").GetInt32());
        Assert.Equal(2, status.GetProperty("failed").GetInt32());
        Assert.Equal(25, status.GetProperty("percent").GetDouble());
        Assert.Equal("Ingesting 30 of 120", status.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Status_APercentThatIsNotANumber_ReadsAsZero_RatherThanFailingTheRoute()
    {
        await using var host = await ApiTestHost.StartAsync();
        host.Scan.Status = new ScanStatusSnapshot("scanning", Running: true, Percent: double.NaN);

        var response = await host.GetAsync("/api/v1/scan/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(ScanRequestOutcome.Started, "started")]
    [InlineData(ScanRequestOutcome.Queued, "queued")]
    public async Task Start_Is202_WithTheWebsStatusWord(ScanRequestOutcome outcome, string expected)
    {
        await using var host = await ApiTestHost.StartAsync();
        host.Scan.NextResult = new ScanRequestResult(outcome);

        var response = await host.SendJsonAsync(HttpMethod.Post, "/api/v1/scan", "", ApiTestHost.WriteKey);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal($$"""{"status":"{{expected}}"}""", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, host.Scan.Requests);
    }

    [Fact]
    public async Task Start_Refused_Is409_WithTheHostsReason()
    {
        await using var host = await ApiTestHost.StartAsync();
        host.Scan.NextResult = ScanRequestResult.Refused("No library folder is configured.");

        var response = await host.SendJsonAsync(HttpMethod.Post, "/api/v1/scan", "", ApiTestHost.WriteKey);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("No library folder is configured.", await ApiTestHost.DetailAsync(response));
    }

    [Fact]
    public void TheDefaultPorts_DoNothing_AndSayNo()
    {
        Assert.Equal(ScanStatusSnapshot.Idle, NullScanControl.Instance.GetStatus());
        Assert.Equal(ScanRequestOutcome.Refused, NullScanControl.Instance.RequestScan().Outcome);
        Assert.Null(NullThumbnailSource.Instance.ReadBytes("anything.jpg"));
        NullApiChangeNotifier.Instance.TargetNotesChanged(Guid.NewGuid());
        NullApiChangeNotifier.Instance.SessionNotesChanged(Guid.NewGuid(), new DateOnly(2026, 3, 1));
    }
}
