using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using GalactiLog.App.Services;
using GalactiLog.App.ViewModels.Dashboard;
using GalactiLog.Core.Settings;
using GalactiLog.Core.Wbpp;
using GalactiLog.Data.Queries;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GalactiLog.App.ViewModels.Settings;

/// <summary>One choice of the preset source picker: the mode, its label and a one line
/// description.</summary>
public sealed record PresetSourceOption(PresetSourceMode Mode, string Label, string Description);

/// <summary>One rig the preset table can show. <paramref name="Key"/> is the rig label the values
/// are stored under; <paramref name="InLibrary"/> is false for a key that has stored values but no
/// frames in the library any more.</summary>
public sealed record WbppPresetRigOption(
    string Key,
    string Label,
    string? Telescope,
    string? Camera,
    bool InLibrary);

/// <summary>One text field of the preset table: a metric and a step of one rig. Blank means not set;
/// a value that does not parse or is not valid for the metric stays on screen, flagged, and is never
/// committed, so <see cref="Committed"/> is always what the document may hold.</summary>
public sealed partial class WbppPresetCellViewModel : ObservableObject
{
    private readonly Func<bool> _isSeeding;
    private readonly Action<bool> _edited;

    internal WbppPresetCellViewModel(WbppMetric metric, PresetStep step, Func<bool> isSeeding, Action<bool> edited)
    {
        Metric = metric;
        Step = step;
        _isSeeding = isSeeding;
        _edited = edited;
    }

    public WbppMetric Metric { get; }

    public PresetStep Step { get; }

    /// <summary>The text in the box.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = "";

    /// <summary>The text does not parse or is not valid for the metric, so it is not saved.</summary>
    [ObservableProperty]
    public partial bool HasError { get; private set; }

    /// <summary>The last valid value, null when the cell is blank.</summary>
    public double? Committed { get; private set; }

    /// <summary>Puts a stored value into the box without raising an edit.</summary>
    internal void Seed(double? value)
    {
        Committed = value;
        Text = value is { } number ? QualityFilter.Format(Metric, number) : "";
        HasError = false;
    }

    partial void OnTextChanged(string value)
    {
        if (_isSeeding())
        {
            return;
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            Commit(null);
        }
        else if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                 && QualityPresets.IsValidEntered(Metric, number))
        {
            Commit(number);
        }
        else
        {
            HasError = true;
            _edited(false);
        }
    }

    private void Commit(double? value)
    {
        var changed = HasError || Committed != value;
        Committed = value;
        HasError = false;
        _edited(changed);
    }
}

/// <summary>One metric row of the preset table.</summary>
public sealed partial class WbppPresetRowViewModel : ObservableObject
{
    internal WbppPresetRowViewModel(WbppMetric metric, Func<bool> isSeeding, Action<bool> edited)
    {
        Metric = metric;
        Name = metric switch
        {
            WbppMetric.Hfr => "HFR (px)",
            WbppMetric.Fwhm => "FWHM (arcsec)",
            WbppMetric.Rms => "RMS (arcsec)",
            WbppMetric.Ecc => "Ecc",
            _ => "Stars",
        };
        Note = metric == WbppMetric.Stars ? "At least. Strict is the highest number." : null;
        Strict = new WbppPresetCellViewModel(metric, PresetStep.Strict, isSeeding, edited);
        Balanced = new WbppPresetCellViewModel(metric, PresetStep.Balanced, isSeeding, edited);
        Relaxed = new WbppPresetCellViewModel(metric, PresetStep.Relaxed, isSeeding, edited);
        HintText = metric == WbppMetric.Stars ? "Entered values only" : "";
    }

    public WbppMetric Metric { get; }

    public string Name { get; }

    /// <summary>Stars only: the export window applies it as "at least", so the strictest preset is
    /// the highest number.</summary>
    public string? Note { get; }

    public bool HasNote => Note is not null;

    public WbppPresetCellViewModel Strict { get; }

    public WbppPresetCellViewModel Balanced { get; }

    public WbppPresetCellViewModel Relaxed { get; }

    /// <summary>What history would give for the selected rig, or why it gives nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHintText))]
    public partial string HintText { get; private set; }

    public bool HasHintText => HintText.Length > 0;

    /// <summary>Eccentricity only, when history gives nothing: the fixed ladder automatic mode falls
    /// back to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDefaultText))]
    public partial string DefaultText { get; private set; } = "";

    public bool HasDefaultText => DefaultText.Length > 0;

    /// <summary>Names the cells that are flagged and why they are not saved; empty when none is.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorText))]
    public partial string ErrorText { get; private set; } = "";

    public bool HasErrorText => ErrorText.Length > 0;

    internal IEnumerable<WbppPresetCellViewModel> Cells => [Strict, Balanced, Relaxed];

    internal WbppPresetCellViewModel Cell(PresetStep step) => step switch
    {
        PresetStep.Strict => Strict,
        PresetStep.Balanced => Balanced,
        _ => Relaxed,
    };

    internal PresetLadder Committed => new(Strict.Committed, Balanced.Committed, Relaxed.Committed);

    internal void RefreshError()
    {
        var bad = Cells.Where(cell => cell.HasError).Select(cell => cell.Step.ToString()).ToList();
        if (bad.Count == 0)
        {
            ErrorText = "";
            return;
        }

        var rule = Metric switch
        {
            WbppMetric.Ecc => "a number above 0 and at most 1",
            WbppMetric.Stars => "a number, 0 or more",
            _ => "a number above 0",
        };
        ErrorText = $"Not saved: {string.Join(" and ", bad)} of {Name} needs {rule}.";
    }

    internal void SetHistoryPending()
    {
        if (QualityPresets.HasHistory(Metric))
        {
            HintText = "History: reading...";
            DefaultText = "";
        }
    }

    /// <summary>Writes the hint from the rig's history rows. <paramref name="history"/> null means the
    /// rows are unavailable, for the reason <paramref name="unavailable"/> gives.</summary>
    internal void SetHistory(IReadOnlyList<FilterHistory>? history, string unavailable)
    {
        if (!QualityPresets.HasHistory(Metric))
        {
            return;
        }

        var ladder = history is null ? null : QualityPresets.HistoryLadder(Metric, history);
        if (ladder is not null)
        {
            HintText = "History: " + Ladder(ladder) + " (loosest of all filters)";
            DefaultText = "";
            return;
        }

        HintText = history is null
            ? unavailable
            : $"History: not enough frames yet (needs {QualityPresets.MinFrames} over {QualityPresets.MinNights} nights per filter)";
        DefaultText = Metric == WbppMetric.Ecc ? "Default: " + Ladder(QualityPresets.EccentricityDefault) : "";
    }

    private string Ladder(PresetLadder ladder)
        => string.Join(" / ", QualityPresets.Steps.Select(step => QualityFilter.Format(Metric, ladder.At(step)!.Value)));
}

/// <summary>
/// The "WBPP quality presets" section of the Settings Equipment tab: which sources the export
/// window's Strict, Balanced and Relaxed buttons draw on, and the values the user types per rig.
/// </summary>
/// <remarks>
/// <para>
/// Saves as you go, like the PHD2 profiles panel beside it, through <c>MutateGeneral</c> and never
/// the app-wide save bar. The source choice is written at once. A typed cell is coalesced: every
/// valid edit replaces the pending snapshot of the rig and restarts one
/// <see cref="Debouncer"/> window (<see cref="DashboardViewModel.DebounceWindow"/>), and the write
/// lands when the typing pauses. Switching rig and disposing write the pending snapshot straight
/// away, so a change is never lost to a rig switch. Every write runs on one chain, in order.
/// </para>
/// <para>
/// The history read is a full library pass, so it runs off the UI thread and only when the selected
/// rig changes.
/// </para>
/// </remarks>
public sealed partial class WbppPresetsViewModel : ObservableObject, IDisposable
{
    /// <summary>The metrics in the order the table lists them.</summary>
    private static readonly WbppMetric[] RowOrder =
        [WbppMetric.Hfr, WbppMetric.Fwhm, WbppMetric.Rms, WbppMetric.Ecc, WbppMetric.Stars];

    /// <summary>The three source choices.</summary>
    public static IReadOnlyList<PresetSourceOption> SourceOptions { get; } =
    [
        new(PresetSourceMode.Automatic, "Automatic", "Typed values first, then history, then the Ecc default."),
        new(PresetSourceMode.Entered, "Entered only", "Only the values typed below."),
        new(PresetSourceMode.History, "History only", "Only what this rig's frames in the catalogue give."),
    ];

    /// <summary>Shown in place of the table when the library holds no rig.</summary>
    public const string EmptyStateMessage = "No rigs yet. Presets appear here once the library holds light frames.";

    private readonly Func<GeneralSettings> _loadGeneral;
    private readonly Func<Func<GeneralSettings, GeneralSettings>, GeneralSettings> _mutateGeneral;
    private readonly Func<IReadOnlyList<LibraryRig>> _listRigs;
    private readonly Func<string?, string?, IReadOnlyList<FilterHistory>> _readHistory;
    private readonly Action<Action> _post;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Debouncer _window;
    private readonly object _gate = new();

    private Dictionary<string, RigPresets> _rigPresets = new(StringComparer.Ordinal);
    private (string Rig, RigPresets Presets)? _pending;
    private bool _seeding;
    private bool _disposed;
    private int _loadGeneration;
    private int _historyGeneration;

    /// <param name="loadGeneral">Normally <c>SettingsStore.GetGeneral</c>. Called off the UI
    /// thread.</param>
    /// <param name="mutateGeneral">Normally <c>SettingsStore.MutateGeneral</c>. Every write goes
    /// through it.</param>
    /// <param name="listRigs">Normally <c>RigPresetHistoryQuery.ListRigs</c>. Off the UI thread.
    /// </param>
    /// <param name="readHistory">Telescope and camera of a rig to its history rows over every
    /// filter, normally <c>RigPresetHistoryQuery.ReadAllFilters</c>. A full library pass, off the UI
    /// thread, once per rig change.</param>
    /// <param name="delay">The debounce delay seam, so a test does not sleep. Normally
    /// <c>Task.Delay</c>.</param>
    /// <param name="post">How to reach the UI thread. Defaults to <c>UiPost.Default</c>.</param>
    /// <param name="logger">Optional. A failed read or write is logged, never rethrown.</param>
    public WbppPresetsViewModel(
        Func<GeneralSettings> loadGeneral,
        Func<Func<GeneralSettings, GeneralSettings>, GeneralSettings> mutateGeneral,
        Func<IReadOnlyList<LibraryRig>> listRigs,
        Func<string?, string?, IReadOnlyList<FilterHistory>> readHistory,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Action<Action>? post = null,
        ILogger? logger = null)
    {
        _loadGeneral = loadGeneral;
        _mutateGeneral = mutateGeneral;
        _listRigs = listRigs;
        _readHistory = readHistory;
        _post = post ?? UiPost.Default;
        _logger = logger ?? NullLogger.Instance;
        _window = new Debouncer(_lifetime.Token, delay ?? Task.Delay, DashboardViewModel.DebounceWindow);

        Rows = [.. RowOrder.Select(metric => new WbppPresetRowViewModel(metric, () => _seeding, CellEdited))];
        _selectedSource = SourceOptions[0];

        Load();
    }

    /// <summary>The table's rows: HFR, FWHM, RMS, Ecc, Stars.</summary>
    public IReadOnlyList<WbppPresetRowViewModel> Rows { get; }

    /// <summary>The library's rigs, busiest first, then any rig with stored values that the library
    /// no longer holds.</summary>
    public ObservableCollection<WbppPresetRigOption> Rigs { get; } = [];

    public IReadOnlyList<PresetSourceOption> Sources => SourceOptions;

    private PresetSourceOption _selectedSource;

    /// <summary>The global source choice, written when it changes.</summary>
    public PresetSourceOption SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (value is null || !SetProperty(ref _selectedSource, value))
            {
                return;
            }

            OnPropertyChanged(nameof(SourceDescription));
            if (!_seeding)
            {
                WriteSource(value.Mode);
            }
        }
    }

    public string SourceDescription => _selectedSource.Description;

    private WbppPresetRigOption? _selectedRig;

    /// <summary>The rig the table shows.</summary>
    public WbppPresetRigOption? SelectedRig
    {
        get => _selectedRig;
        set
        {
            if (value is null || !SetProperty(ref _selectedRig, value))
            {
                return;
            }

            if (!_seeding)
            {
                FlushPending();
                ShowRig(value);
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool LoadFailed { get; private set; }

    /// <summary>True once loaded with at least one rig to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasRigs { get; private set; }

    /// <summary>Loaded, nothing failed, and no rig to show.</summary>
    public bool IsEmpty => !IsLoading && !LoadFailed && !HasRigs;

    public string LoadFailedMessage => "The WBPP quality presets could not be read.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasErrorMessage => ErrorMessage is not null;

    internal Task? PendingLoad { get; private set; }

    internal Task? PendingHistory { get; private set; }

    /// <summary>The debounce window and the write it ends in, so a test awaits it.</summary>
    internal Task PendingSave { get; private set; } = Task.CompletedTask;

    /// <summary>The tail of the write chain.</summary>
    internal Task PendingWrite { get; private set; } = Task.CompletedTask;

    private void Load()
    {
        IsLoading = true;
        var generation = ++_loadGeneration;
        PendingLoad = Task.Run(() =>
        {
            try
            {
                var general = _loadGeneral();
                var rigs = _listRigs();
                _post(() => Publish(generation, general, rigs, failed: false));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Reading the WBPP quality presets failed");
                _post(() => Publish(generation, null, [], failed: true));
            }
        });
    }

    private void Publish(int generation, GeneralSettings? general, IReadOnlyList<LibraryRig> rigs, bool failed)
    {
        if (generation != _loadGeneration || _disposed)
        {
            return;
        }

        LoadFailed = failed;
        IsLoading = false;
        if (failed || general is null)
        {
            return;
        }

        var stored = WbppSettingsRead.ReadPresetsByRig(general.WbppQualityPresetsByRigDocument);
        _rigPresets = new Dictionary<string, RigPresets>(stored.Rigs, StringComparer.Ordinal);

        var options = rigs
            .Select(rig => new WbppPresetRigOption(rig.Label, rig.Label, rig.Telescope, rig.Camera, InLibrary: true))
            .ToList();
        var known = new HashSet<string>(options.Select(option => option.Key), StringComparer.Ordinal);
        options.AddRange(stored.Rigs.Keys
            .Where(key => !known.Contains(key))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(key => new WbppPresetRigOption(key, key + " (not in the library)", null, null, InLibrary: false)));

        _seeding = true;
        try
        {
            SelectedSource = SourceOptions.First(option => option.Mode == WbppSettingsRead.ReadPresetSource(general.WbppPresetSourceDocument));
            var previous = _selectedRig?.Key;
            Rigs.Clear();
            foreach (var option in options)
            {
                Rigs.Add(option);
            }

            SelectedRig = options.FirstOrDefault(option => option.Key == previous) ?? options.FirstOrDefault();
        }
        finally
        {
            _seeding = false;
        }

        HasRigs = options.Count > 0;
        if (SelectedRig is { } rig)
        {
            ShowRig(rig);
        }
    }

    private void ShowRig(WbppPresetRigOption rig)
    {
        var stored = _rigPresets.GetValueOrDefault(rig.Key) ?? RigPresets.Empty;
        _seeding = true;
        try
        {
            foreach (var row in Rows)
            {
                var ladder = stored.For(row.Metric);
                foreach (var step in QualityPresets.Steps)
                {
                    row.Cell(step).Seed(ladder.At(step));
                }

                row.RefreshError();
            }
        }
        finally
        {
            _seeding = false;
        }

        LoadHistory(rig);
    }

    private void LoadHistory(WbppPresetRigOption rig)
    {
        var generation = ++_historyGeneration;
        if (!rig.InLibrary)
        {
            foreach (var row in Rows)
            {
                row.SetHistory(null, "History: this rig is not in the library");
            }

            return;
        }

        foreach (var row in Rows)
        {
            row.SetHistoryPending();
        }

        PendingHistory = Task.Run(() =>
        {
            try
            {
                var history = _readHistory(rig.Telescope, rig.Camera);
                _post(() => PublishHistory(generation, history));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Reading the rig history for the WBPP presets failed");
                _post(() => PublishHistory(generation, null));
            }
        });
    }

    private void PublishHistory(int generation, IReadOnlyList<FilterHistory>? history)
    {
        if (generation != _historyGeneration || _disposed)
        {
            return;
        }

        foreach (var row in Rows)
        {
            row.SetHistory(history, "History: could not be read");
        }
    }

    // A cell changed. commit is false for an invalid entry, which is flagged and never saved.
    private void CellEdited(bool commit)
    {
        if (_selectedRig is not { } rig)
        {
            return;
        }

        foreach (var row in Rows)
        {
            row.RefreshError();
        }

        if (!commit)
        {
            return;
        }

        var snapshot = Snapshot();
        _rigPresets[rig.Key] = snapshot;
        lock (_gate)
        {
            _pending = (rig.Key, snapshot);
        }

        PendingSave = _window.Restart((_, token) => SaveAfterWindowAsync(token));
    }

    private RigPresets Snapshot()
    {
        var metrics = new Dictionary<WbppMetric, PresetLadder>();
        foreach (var row in Rows)
        {
            var ladder = row.Committed;
            if (!ladder.IsEmpty)
            {
                metrics[row.Metric] = ladder;
            }
        }

        return new RigPresets(metrics);
    }

    private async Task SaveAfterWindowAsync(CancellationToken token)
    {
        try
        {
            await _window.Wait(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A newer edit, a rig switch or a dispose took over this window.
            return;
        }

        await Enqueue(CommitPending).ConfigureAwait(false);
    }

    // Ends the open window and writes what is pending now.
    private void FlushPending()
    {
        _ = _window.Restart((_, _) => Task.CompletedTask);
        PendingSave = Enqueue(CommitPending);
    }

    private Task Enqueue(Action work)
    {
        lock (_gate)
        {
            return PendingWrite = PendingWrite.ContinueWith(
                _ => work(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private void CommitPending()
    {
        (string Rig, RigPresets Presets)? taken;
        lock (_gate)
        {
            taken = _pending;
            _pending = null;
        }

        if (taken is not { } write)
        {
            return;
        }

        try
        {
            _mutateGeneral(general => general with
            {
                WbppQualityPresetsByRigDocument = WbppSettingsRead.WritePresetsForRig(
                    general.WbppQualityPresetsByRigDocument, write.Rig, write.Presets),
            });
            _post(() => ErrorMessage = null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Saving the WBPP quality presets failed");
            _post(() => ErrorMessage = "The WBPP quality presets could not be saved. See the log for details.");
        }
    }

    private void WriteSource(PresetSourceMode mode)
        => PendingSave = Enqueue(() =>
        {
            try
            {
                _mutateGeneral(general => general with
                {
                    WbppPresetSourceDocument = WbppSettingsRead.WritePresetSource(mode),
                });
                _post(() => ErrorMessage = null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Saving the WBPP preset source failed");
                _post(() => ErrorMessage = "The WBPP preset source could not be saved. See the log for details.");
            }
        });

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // A typed value waiting out its window is written now rather than dropped with the tab.
        CommitPending();
        _lifetime.Cancel();
        _window.Dispose();
        _lifetime.Dispose();
    }
}
