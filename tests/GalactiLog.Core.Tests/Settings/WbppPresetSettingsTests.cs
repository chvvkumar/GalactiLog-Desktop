using System.Text.Json;
using GalactiLog.Core.Settings;
using GalactiLog.Core.Wbpp;
using Xunit;

namespace GalactiLog.Core.Tests.Settings;

// wbpp_quality_presets_by_rig and wbpp_preset_source: the two keys holding the quality chips'
// typed presets. Same contract as the four Phase 16 keys: GeneralSettings must deserialise any
// hand-edited document, and the readers must be total.
public class WbppPresetSettingsTests
{
    private static GeneralSettings Read(string json)
        => JsonSerializer.Deserialize<GeneralSettings>(json)!;

    private static RigPresets Presets(params (WbppMetric Metric, double? S, double? B, double? R)[] cells)
        => new(cells.ToDictionary(c => c.Metric, c => new PresetLadder(c.S, c.B, c.R)));

    [Fact]
    public void AbsentKeys_ReadAsEmptyAndAutomatic()
    {
        var settings = Read("{}");

        Assert.Null(settings.WbppQualityPresetsByRigDocument);
        Assert.Empty(WbppSettingsRead.ReadPresetsByRig(settings.WbppQualityPresetsByRigDocument).Rigs);
        Assert.Equal(PresetSourceMode.Automatic, WbppSettingsRead.ReadPresetSource(settings.WbppPresetSourceDocument));
    }

    [Theory]
    [InlineData("\"automatic\"", PresetSourceMode.Automatic)]
    [InlineData("\"entered\"", PresetSourceMode.Entered)]
    [InlineData("\"history\"", PresetSourceMode.History)]
    [InlineData("\"HISTORY\"", PresetSourceMode.Automatic)]
    [InlineData("\"nope\"", PresetSourceMode.Automatic)]
    [InlineData("\"\\ud800\"", PresetSourceMode.Automatic)]
    [InlineData("5", PresetSourceMode.Automatic)]
    [InlineData("null", PresetSourceMode.Automatic)]
    [InlineData("{\"a\":1}", PresetSourceMode.Automatic)]
    public void PresetSource_ReadsTolerantly(string stored, PresetSourceMode expected)
        => Assert.Equal(
            expected,
            WbppSettingsRead.ReadPresetSource(Read($$"""{"wbpp_preset_source": {{stored}} }""").WbppPresetSourceDocument));

    [Theory]
    [InlineData(PresetSourceMode.Automatic)]
    [InlineData(PresetSourceMode.Entered)]
    [InlineData(PresetSourceMode.History)]
    public void PresetSource_RoundTripsThroughGeneralSettings(PresetSourceMode mode)
    {
        var json = JsonSerializer.Serialize(new GeneralSettings { WbppPresetSourceDocument = WbppSettingsRead.WritePresetSource(mode) });
        var round = JsonSerializer.Deserialize<GeneralSettings>(json)!;

        Assert.Contains("\"wbpp_preset_source\"", json, StringComparison.Ordinal);
        Assert.Equal(mode, WbppSettingsRead.ReadPresetSource(round.WbppPresetSourceDocument));
    }

    [Fact]
    public void Presets_WriteThenRead_RoundTripsAndKeepsNullCells()
    {
        var written = WbppSettingsRead.WritePresetsForRig(
            null,
            "Scope / Cam",
            Presets((WbppMetric.Hfr, 1.2, null, 1.8), (WbppMetric.Stars, 800, 500, 300)));

        Assert.Equal(
            """{"Scope / Cam":{"hfr":{"strict":1.2,"balanced":null,"relaxed":1.8},"stars":{"strict":800,"balanced":500,"relaxed":300}}}""",
            written.GetRawText());

        var json = JsonSerializer.Serialize(new GeneralSettings { WbppQualityPresetsByRigDocument = written });
        var round = JsonSerializer.Deserialize<GeneralSettings>(json)!;
        Assert.Contains("\"wbpp_quality_presets_by_rig\"", json, StringComparison.Ordinal);

        var rig = WbppSettingsRead.ReadPresetsByRig(round.WbppQualityPresetsByRigDocument).For("Scope / Cam");
        Assert.Equal(new PresetLadder(1.2, null, 1.8), rig.For(WbppMetric.Hfr));
        Assert.Equal(new PresetLadder(800, 500, 300), rig.For(WbppMetric.Stars));
        Assert.True(rig.For(WbppMetric.Ecc).IsEmpty);
    }

    [Fact]
    public void WritingOneRig_CarriesOtherRigsThroughAsRawJson_AndKeepsPosition()
    {
        var stored = JsonDocument.Parse(
            """{"A":{"hfr":{"strict":1,  "balanced":2,"relaxed":3},"future":{"x":1}},"B":{"ecc":{"strict":0.5,"balanced":null,"relaxed":null}}}""").RootElement;

        var written = WbppSettingsRead.WritePresetsForRig(stored, "A", Presets((WbppMetric.Fwhm, 2, 3, 4)));

        Assert.Equal(
            """{"A":{"fwhm":{"strict":2,"balanced":3,"relaxed":4}},"B":{"ecc":{"strict":0.5,"balanced":null,"relaxed":null}}}""",
            written.GetRawText());

        var rewrittenB = WbppSettingsRead.WritePresetsForRig(stored, "B", Presets((WbppMetric.Rms, 1, null, null)));
        Assert.StartsWith("""{"A":{"hfr":{"strict":1,  "balanced":2,"relaxed":3},"future":{"x":1}},"B":""", rewrittenB.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void WritingAnEmptyRig_RemovesItsEntryOnly()
    {
        var stored = WbppSettingsRead.WritePresetsForRig(null, "A", Presets((WbppMetric.Hfr, 1, null, null)));
        stored = WbppSettingsRead.WritePresetsForRig(stored, "B", Presets((WbppMetric.Hfr, 2, null, null)));

        var cleared = WbppSettingsRead.WritePresetsForRig(stored, "A", RigPresets.Empty);

        var read = WbppSettingsRead.ReadPresetsByRig(cleared);
        Assert.Equal(["B"], read.Rigs.Keys);
    }

    [Fact]
    public void WritingInvalidCells_StoresThemAsNull()
    {
        var written = WbppSettingsRead.WritePresetsForRig(
            null,
            "A",
            Presets((WbppMetric.Ecc, 1.5, 0.6, double.NaN)));

        Assert.Equal("""{"A":{"ecc":{"strict":null,"balanced":0.6,"relaxed":null}}}""", written.GetRawText());
    }

    [Fact]
    public void BlankRigKey_WritesAndReadsTheDefaultSlot()
    {
        var written = WbppSettingsRead.WritePresetsForRig(null, "  ", Presets((WbppMetric.Hfr, 1, null, null)));

        Assert.Contains("\"default\"", written.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(1, WbppSettingsRead.ReadPresetsByRig(written).For(null).For(WbppMetric.Hfr).Strict);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("\"x\"")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    public void Presets_NonObjectDocument_ReadsAsEmptyAndWritesFromScratch(string stored)
    {
        var element = Read($$"""{"wbpp_quality_presets_by_rig": {{stored}} }""").WbppQualityPresetsByRigDocument;

        Assert.Empty(WbppSettingsRead.ReadPresetsByRig(element).Rigs);
        var written = WbppSettingsRead.WritePresetsForRig(element, "A", Presets((WbppMetric.Hfr, 1, null, null)));
        Assert.Equal(1, WbppSettingsRead.ReadPresetsByRig(written).For("A").For(WbppMetric.Hfr).Strict);
    }

    [Fact]
    public void Presets_MalformedCellsAreDroppedLocally()
    {
        var settings = Read(
            """
            {"wbpp_quality_presets_by_rig": {
              "NotObject": 5,
              "Empty": {},
              "Mixed": {
                "hfr":   {"strict": 1.5, "balanced": "x", "relaxed": -2},
                "nope":  {"strict": 1},
                "ecc":   {"strict": 1.5, "balanced": 0.6, "relaxed": 1},
                "fwhm":  "junk",
                "rms":   {"strict": 1e999, "balanced": null},
                "stars": {"strict": -1, "balanced": 0, "relaxed": 300}
              },
              "\ud800": {"hfr": {"strict": 1}}
            }}
            """);

        var read = WbppSettingsRead.ReadPresetsByRig(settings.WbppQualityPresetsByRigDocument);

        Assert.Equal(["Mixed"], read.Rigs.Keys);
        var mixed = read.For("Mixed");
        Assert.Equal(new PresetLadder(1.5, null, null), mixed.For(WbppMetric.Hfr));
        Assert.Equal(new PresetLadder(null, 0.6, 1), mixed.For(WbppMetric.Ecc));
        Assert.True(mixed.For(WbppMetric.Fwhm).IsEmpty);
        Assert.True(mixed.For(WbppMetric.Rms).IsEmpty);
        Assert.Equal(new PresetLadder(null, 0, 300), mixed.For(WbppMetric.Stars));
    }

    [Fact]
    public void ThePresetKeysAreIndependentOfTheQualityByRigKey()
    {
        var settings = Read(
            """{"wbpp_quality_by_rig": {"R": {"enabled": true}}, "wbpp_quality_presets_by_rig": {"R": {"hfr": {"strict": 1}}}}""");

        Assert.True(WbppSettingsRead.ReadQualityByRig(settings.WbppQualityByRigDocument).For("R").Enabled);
        Assert.Equal(1, WbppSettingsRead.ReadPresetsByRig(settings.WbppQualityPresetsByRigDocument).For("R").For(WbppMetric.Hfr).Strict);
    }
}
