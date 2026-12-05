using System.Text.Json;
using GalactiLog.Api.Mcp;
using GalactiLog.Api.Services;
using GalactiLog.Api.Tests.TestSupport;
using Xunit;

namespace GalactiLog.Api.Tests;

// The rig arguments of list_frames and list_nights, against the fakes of McpToolTests.
public partial class McpToolTests
{
    [Fact]
    public async Task ListFrames_WithATelescopeOrCamera_PassesTheRigDown_AndPagesWhatWasKept()
    {
        await using var fixture = await StartAsync();
        fixture.Targets.FrameTotal = 120;

        var result = await McpClient.ResultAsync(
            fixture.Host, "list_frames", $$"""{"target_id":"{{Known}}","telescope":"SQA55","camera":"ASI2600MM"}""");

        Assert.Equal(
            ["frames_rig", McpFakeTargetsApi.Known, 1, McpLimits.DefaultFramePageSize, new FrameRigFilter("SQA55", "ASI2600MM")],
            fixture.Targets.Calls.Single());
        Assert.Equal(1, result.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("next_page").ValueKind);
        Assert.Equal("SQA55", result.GetProperty("items")[0].GetProperty("telescope").GetString());
    }

    [Theory]
    [InlineData("""{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301"}""")]
    [InlineData("""{"target_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","telescope":"","camera":"  "}""")]
    public async Task ListFrames_WithNoRig_IsTheRestRoutesCall(string arguments)
    {
        await using var fixture = await StartAsync();

        await McpClient.ResultAsync(fixture.Host, "list_frames", arguments);

        Assert.Equal("frames", fixture.Targets.Calls.Single()[0]);
    }

    [Fact]
    public async Task ListNights_WithIncludeRigs_SplitsTheNightsOfThisPageOnly()
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(fixture.Host, "list_nights", """{"page_size":2,"include_rigs":true}""");

        Assert.Equal(["nights_between", null, null], fixture.Library.Calls[0]);
        Assert.Equal(
            [new DateOnly(2026, 3, 15), new DateOnly(2026, 3, 14)],
            Assert.IsAssignableFrom<IEnumerable<DateOnly>>(fixture.Library.Calls[1][1]));

        var rigs = result.GetProperty("rigs_by_night");
        Assert.Equal(["2026-03-14", "2026-03-15"], rigs.EnumerateObject().Select(night => night.Name).Order(StringComparer.Ordinal));
        var rig = rigs.GetProperty("2026-03-14")[0];
        Assert.Equal("Esprit 100", rig.GetProperty("telescope").GetString());
        Assert.Equal("ASI2600MM", rig.GetProperty("camera").GetString());
        Assert.Equal(12000, rig.GetProperty("integration_seconds").GetDouble());
        Assert.Equal(40, rig.GetProperty("frames").GetInt32());
        Assert.Equal(Known, rig.GetProperty("targets")[0].GetProperty("target_id").GetString());
    }

    [Fact]
    public async Task ListNights_WithoutIncludeRigs_LeavesRigsByNightNull_AndAsksForNoSplit()
    {
        await using var fixture = await StartAsync();

        var result = await McpClient.ResultAsync(fixture.Host, "list_nights");

        Assert.Equal(JsonValueKind.Null, result.GetProperty("rigs_by_night").ValueKind);
        Assert.Equal("nights_between", fixture.Library.Calls.Single()[0]);
    }
}
