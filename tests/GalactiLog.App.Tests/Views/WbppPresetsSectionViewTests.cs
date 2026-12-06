using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GalactiLog.App.Controls;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.ViewModels.Settings;
using GalactiLog.App.Views.Settings;
using GalactiLog.Core.Settings;
using GalactiLog.Core.Wbpp;
using GalactiLog.Data.Queries;
using Xunit;

namespace GalactiLog.App.Tests.Views;

// The WBPP quality presets section hosted on EquipmentTabView: it parses, lays out and binds against
// a populated library and an empty one.
public class WbppPresetsSectionViewTests
{
    private static Window Show(Control view)
    {
        var window = new Window { Width = 1280, Height = 900, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static IReadOnlyList<string> VisibleTexts(Control view)
        => [.. view.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(block => block.IsEffectivelyVisible)
            .Select(block => block.Text ?? "")];

    private static EquipmentTabViewModel BuildTab(IReadOnlyList<LibraryRig> rigs, GeneralSettings? seed = null)
    {
        var general = seed ?? new GeneralSettings();
        var presets = new WbppPresetsViewModel(
            () => general,
            mutate => general = mutate(general),
            () => rigs,
            (_, _) => [new FilterHistory("L", WbppMetric.Hfr, 2.0, 0.1, 60, 4)],
            delay: (_, _) => Task.CompletedTask,
            post: action => action());
        presets.PendingLoad?.Wait(TimeSpan.FromSeconds(5));
        presets.PendingHistory?.Wait(TimeSpan.FromSeconds(5));
        return new EquipmentTabViewModel(
            () => new EquipmentSettings(),
            _ => { },
            () => [],
            _ => { },
            () => [],
            () => [],
            post: action => action(),
            wbppPresets: presets);
    }

    [AvaloniaFact]
    public void TheSection_WithARig_ShowsTheTableTheHintsAndItsGlyph()
    {
        var vm = BuildTab([new LibraryRig("Askar / ASI294", "Askar", "ASI294", 500)]);
        var view = new EquipmentTabView { DataContext = vm };
        Show(view);

        Assert.True(view.GetControl<Border>("WbppPresetsSection").IsEffectivelyVisible);
        Assert.True(view.GetControl<StackPanel>("WbppPresetsTable").IsEffectivelyVisible);
        Assert.False(view.GetControl<TextBlock>("WbppPresetsEmptyText").IsEffectivelyVisible);
        Assert.True(view.GetControl<ComboBox>("WbppSourceBox").IsEffectivelyVisible);
        Assert.True(view.GetControl<ComboBox>("WbppRigBox").IsEffectivelyVisible);

        var texts = VisibleTexts(view);
        Assert.Contains("WBPP quality presets", texts);
        Assert.Contains("HFR (px)", texts);
        Assert.Contains("Stars", texts);
        Assert.Contains("History: 2.15 / 2.30 / 2.45 (loosest of all filters)", texts);
        Assert.Contains("Entered values only", texts);

        // Five rows of three cells.
        var cells = view.GetVisualDescendants().OfType<TextBox>()
            .Where(box => box.IsEffectivelyVisible && box.DataContext is WbppPresetRowViewModel);
        Assert.Equal(15, cells.Count());

        Assert.Contains(
            view.GetVisualDescendants().OfType<HelpButton>(),
            glyph => glyph.Topic == "settings.equipment.wbpp-presets");
    }

    [AvaloniaFact]
    public void TheSection_WithAnEmptyLibrary_ShowsTheEmptyStateAndNoTable()
    {
        var vm = BuildTab([]);
        var view = new EquipmentTabView { DataContext = vm };
        Show(view);

        Assert.True(view.GetControl<Border>("WbppPresetsSection").IsEffectivelyVisible);
        Assert.True(view.GetControl<TextBlock>("WbppPresetsEmptyText").IsEffectivelyVisible);
        Assert.False(view.GetControl<StackPanel>("WbppPresetsTable").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TheSection_IsHidden_WhenTheTabHasNoPresetsViewModel()
    {
        var vm = new EquipmentTabViewModel(
            () => new EquipmentSettings(),
            _ => { },
            () => [],
            _ => { },
            () => [],
            () => [],
            post: action => action());
        var view = new EquipmentTabView { DataContext = vm };
        Show(view);

        Assert.False(view.GetControl<Border>("WbppPresetsSection").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TypingAnInvalidValue_ShowsTheErrorCallout_AndKeepsTheText()
    {
        var vm = BuildTab([new LibraryRig("Askar / ASI294", "Askar", "ASI294", 500)]);
        var view = new EquipmentTabView { DataContext = vm };
        Show(view);

        var row = vm.WbppPresets!.Rows.Single(r => r.Metric == WbppMetric.Hfr);
        var box = view.GetVisualDescendants().OfType<TextBox>()
            .First(b => ReferenceEquals(b.DataContext, row));
        box.Text = "abc";
        Dispatcher.UIThread.RunJobs();

        Assert.True(row.Strict.HasError);
        Assert.Equal("abc", row.Strict.Text);
        Assert.Contains(row.ErrorText, VisibleTexts(view));
    }
}
