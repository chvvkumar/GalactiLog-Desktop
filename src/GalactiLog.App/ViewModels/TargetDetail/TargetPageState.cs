using CommunityToolkit.Mvvm.ComponentModel;
using GalactiLog.Core.Metrics;
using GalactiLog.Core.Settings;
using Microsoft.Extensions.Logging;

namespace GalactiLog.App.ViewModels.TargetDetail;

/// <summary>
/// The one live copy of spec 5.8.2's <c>display.target_page</c> choices: the grading baseline and
/// the Copy Frame List dialog's three and the lanes heights. One instance per process, registered in <c>AppHost</c>.
/// It also holds the grade axes: the profile's default from the same document, and each night's
/// own selection, which is a row of <c>session_grade_axes</c> rather than a key of the document.
/// </summary>
/// <remarks>
/// <para>
/// The choices persist per profile, which is one value per key. Seeding
/// each card and each page from the startup document instead gave the process one copy per
/// object, each frozen at the value the process started with: a toggle on one night was invisible
/// on the next night, and a page opened after a toggle was rebuilt from the snapshot and showed
/// the old value until a relaunch. The holder is what makes the document's
/// single value a single value in the running process too.
/// </para>
/// <para>
/// The shape is <see cref="ChartSelectionViewModel"/>'s, which holds spec 5.8.3's chart
/// disclosure the same way: a singleton seeded once from the document, written through its
/// writer on change, and read live by every view-model that shows the flag.
/// </para>
/// </remarks>
public sealed partial class TargetPageState : ObservableObject
{
    // The one write of display.target_page, normally DisplayColumnWriter.Write. Null in a test
    // that does not assert persistence, which makes every toggle a pure in-memory flip.
    private readonly Action<Func<DisplaySettings, DisplaySettings>>? _writeDisplay;

    // The one write of session_grade_axes, normally TargetWriteRepository.SaveSessionGradeAxes.
    // Null in a test that does not assert persistence. A null text deletes the night's row.
    private readonly Action<Guid, DateOnly, string?>? _saveNightGradeAxes;

    // The tail of the night writes, which run one after another off the UI thread, so two toggles
    // of one night land in the order they were made.
    private readonly object _nightSaveGate = new();
    private Task _nightSaves = Task.CompletedTask;

    // The selections this process has set for a night, a null value meaning "back to the
    // default". An entry outranks what a detail read from the database says, because the write
    // behind it may not have landed when that detail was read. Touched on the UI thread only.
    private readonly Dictionary<(string GroupKey, DateOnly Night), GradeAxes?> _nightGradeAxes = new();

    private GradeAxes _defaultGradeAxes;

    private readonly ILogger? _logger;

    /// <param name="stored">The stored record, normally <c>display.target_page</c> read once on
    /// the host's thread. Null is a fresh profile.</param>
    /// <param name="writeDisplay">Normally <c>DisplayColumnWriter.Write</c>, the one chain over
    /// the display document. Null leaves every toggle unpersisted.</param>
    /// <param name="saveNightGradeAxes">Normally
    /// <c>TargetWriteRepository.SaveSessionGradeAxes</c>. Called off the UI thread, one write at a
    /// time. Null leaves a night's selection in this process alone.</param>
    /// <param name="logger">Optional. A failed night write is logged, never rethrown.</param>
    public TargetPageState(
        TargetPageSettings? stored = null,
        Action<Func<DisplaySettings, DisplaySettings>>? writeDisplay = null,
        Action<Guid, DateOnly, string?>? saveNightGradeAxes = null,
        ILogger? logger = null)
    {
        _logger = logger;
        var seed = stored ?? new TargetPageSettings();
        _writeDisplay = writeDisplay;
        _saveNightGradeAxes = saveNightGradeAxes;
        _defaultGradeAxes = GradeAxesText.Parse(seed.GradeAxes) ?? GradeAxes.All;

        // Backing fields, not the properties: setting the properties here would queue a write of
        // the values just read back out of the document (ChartSelectionViewModel's constructor
        // follows the same rule for spec 5.8.3's two chart flags).
        _gradingBaseline = ParseBaseline(seed.GradingBaseline);
        _frameListFormat = seed.FrameListFormat;
        _frameListMode = seed.FrameListMode;
        _frameListIncludeUnmeasured = seed.FrameListIncludeUnmeasured;
        foreach (var (key, state) in seed.Layouts)
        {
            _layouts[key] = state ?? new TargetLayoutState();
        }
    }

    private readonly Dictionary<string, TargetLayoutState> _layouts = new();

    /// <summary>A layout's stored state; a fresh record for a key never written.</summary>
    public TargetLayoutState Layout(string layoutKey) => _layouts.GetValueOrDefault(layoutKey) ?? new TargetLayoutState();

    /// <summary>Stores one change to a layout's state. One queued write per change; a change that
    /// leaves the record equal writes nothing. The change is applied again inside the queued write,
    /// to the layout entry as loaded, so it clobbers no sibling key.</summary>
    public void SetLayout(string layoutKey, Func<TargetLayoutState, TargetLayoutState> change)
    {
        var next = change(Layout(layoutKey));
        if (next == Layout(layoutKey))
        {
            return;
        }

        _layouts[layoutKey] = next;
        _writeDisplay?.Invoke(document => document with
        {
            TargetPage = document.TargetPage with
            {
                Layouts = new Dictionary<string, TargetLayoutState>(document.TargetPage.Layouts)
                {
                    [layoutKey] = change(document.TargetPage.Layouts.GetValueOrDefault(layoutKey) ?? new TargetLayoutState()),
                },
            },
        });
    }

    /// <summary>The lanes region's stored height for a layout key; null is the layout's automatic rule.</summary>
    public double? LanesHeight(string layoutKey) => Layout(layoutKey).LanesHeight;

    /// <summary>Stores a layout's lanes height, or null to return to the automatic rule.</summary>
    public void SetLanesHeight(string layoutKey, double? value) => SetLayout(layoutKey, state => state with { LanesHeight = value });

    /// <summary>Spec 5.8.2's "a stored value outside a key's listed set reads as that key's
    /// default rather than throwing". Only <c>rig</c>, ordinal and case insensitive, is
    /// <see cref="GradingBaseline.Rig"/>; everything else, junk included, is the default.</summary>
    public static GradingBaseline ParseBaseline(string? stored)
        => string.Equals(stored, "rig", StringComparison.OrdinalIgnoreCase)
            ? GradingBaseline.Rig
            : GradingBaseline.Session;

    /// <summary>The stored form of <paramref name="baseline"/>, the lower-case literal spec
    /// 5.8.2's table lists.</summary>
    public static string BaselineToStored(GradingBaseline baseline)
        => baseline == GradingBaseline.Rig ? "rig" : "session";

    /// <summary>Spec 12.4's "Compare to" baseline, <c>grading_baseline</c>. The session's own
    /// frames on a fresh profile. Page wide, so switching nights keeps it.</summary>
    [ObservableProperty]
    private GradingBaseline _gradingBaseline;

    // ---- the grade axes -----------------------------------------------------------------------
    //
    // Which of the three axes feed a frame's row score: one default for the profile and, for a
    // night that has been given one, that night's own selection. Both live here so the frame
    // table and the Copy Frame List dialog read one answer.

    /// <summary>Raised after the default selection or any night's selection changed, on the
    /// thread that changed it, which is the UI thread. A listener re-reads
    /// <see cref="EffectiveGradeAxes"/> for the nights it shows.</summary>
    public event Action? GradeAxesChanged;

    /// <summary>The selection a night without one of its own is graded by,
    /// <c>display.target_page.grade_axes</c>. All three on a fresh profile. An empty selection is
    /// ignored: a score needs at least one axis.</summary>
    public GradeAxes DefaultGradeAxes
    {
        get => _defaultGradeAxes;
        set
        {
            var next = value & GradeAxes.All;
            if (next == GradeAxes.None || next == _defaultGradeAxes)
            {
                return;
            }

            _defaultGradeAxes = next;
            OnPropertyChanged();

            // Applied to the document as loaded inside the queued write, like the keys below.
            var stored = GradeAxesText.ToStored(next);
            _writeDisplay?.Invoke(document => document with
            {
                TargetPage = document.TargetPage with { GradeAxes = stored },
            });
            GradeAxesChanged?.Invoke();
        }
    }

    /// <summary>The tail of the night writes, so a test can await it instead of sleeping. Nothing
    /// in the application awaits it: a toggle must not wait on SQLite.</summary>
    public Task PendingNightGradeAxes
    {
        get
        {
            lock (_nightSaveGate)
            {
                return _nightSaves;
            }
        }
    }

    /// <summary>Gives one night its own selection, or with null returns it to the default.
    /// Recorded here at once, so every live table re-grades before the write lands, and written
    /// to <c>session_grade_axes</c> when <paramref name="groupKey"/> is a target id. An
    /// <c>obj:</c> group has no target to key a row on, so its selection lasts for the process.
    /// An empty selection is ignored.</summary>
    public void SetNightGradeAxes(string groupKey, DateOnly night, GradeAxes? value)
    {
        var next = value & GradeAxes.All;
        if (next == GradeAxes.None)
        {
            return;
        }

        _nightGradeAxes[(groupKey, night)] = next;

        if (_saveNightGradeAxes is { } save && Guid.TryParse(groupKey, out var targetId))
        {
            var stored = next is { } axes ? GradeAxesText.ToStored(axes) : null;
            lock (_nightSaveGate)
            {
                // A failed write leaves the selection in this process and the chain alive: the
                // next toggle of the night writes the whole selection again.
                _nightSaves = _nightSaves.ContinueWith(
                    _ =>
                    {
                        try
                        {
                            save(targetId, night, stored);
                        }
                        catch (Exception ex)
                        {
                            _logger?.LogWarning(
                                ex,
                                "Saving the grade axes of {SessionDate} failed; what is on screen is unchanged",
                                night);
                        }
                    },
                    TaskScheduler.Default);
            }
        }

        GradeAxesChanged?.Invoke();
    }

    /// <summary>Whether this process has set <paramref name="night"/>'s selection, and to what:
    /// a true answer with a null <paramref name="value"/> is a night returned to the default.
    /// </summary>
    public bool TryGetNightGradeAxes(string groupKey, DateOnly night, out GradeAxes? value)
        => _nightGradeAxes.TryGetValue((groupKey, night), out value);

    /// <summary>Whether <paramref name="night"/> is graded by a selection of its own rather than
    /// the default: what this process set for it if anything, else whether
    /// <paramref name="stored"/>, the value its detail was read with, is one.</summary>
    public bool HasNightGradeAxes(string groupKey, DateOnly night, GradeAxes? stored)
        => TryGetNightGradeAxes(groupKey, night, out var set) ? set is not null : stored is not null;

    /// <summary>The selection <paramref name="night"/> is graded by: what this process set for it
    /// if anything, else <paramref name="stored"/>, the value its detail was read with, else the
    /// default.</summary>
    public GradeAxes EffectiveGradeAxes(string groupKey, DateOnly night, GradeAxes? stored)
        => TryGetNightGradeAxes(groupKey, night, out var set)
            ? set ?? DefaultGradeAxes
            : stored ?? DefaultGradeAxes;

    /// <summary>Spec 12.4's Copy Frame List format, <c>frame_list_format</c>. The stored literal,
    /// <c>paths</c> on a fresh profile.</summary>
    [ObservableProperty]
    private string _frameListFormat = "paths";

    /// <summary>Spec 12.4's Copy Frame List mode, <c>frame_list_mode</c>. The stored literal,
    /// <c>good</c> on a fresh profile.</summary>
    [ObservableProperty]
    private string _frameListMode = "good";

    /// <summary>Spec 12.4's Copy Frame List unmeasured box,
    /// <c>frame_list_include_unmeasured</c>. Checked on a fresh profile.</summary>
    [ObservableProperty]
    private bool _frameListIncludeUnmeasured = true;

    // The persistence for the section keys. Each mutation is a nested with expression applied to
    // the document as loaded inside the queued write, never to a snapshot taken here, which is
    // what keeps one of these toggles from clobbering a column write or either of the other two
    // over the same target_page object.
    partial void OnGradingBaselineChanged(GradingBaseline value)
        => _writeDisplay?.Invoke(document => document with
        {
            TargetPage = document.TargetPage with { GradingBaseline = BaselineToStored(value) },
        });

    partial void OnFrameListFormatChanged(string value)
        => _writeDisplay?.Invoke(document => document with
        {
            TargetPage = document.TargetPage with { FrameListFormat = value },
        });

    partial void OnFrameListModeChanged(string value)
        => _writeDisplay?.Invoke(document => document with
        {
            TargetPage = document.TargetPage with { FrameListMode = value },
        });

    partial void OnFrameListIncludeUnmeasuredChanged(bool value)
        => _writeDisplay?.Invoke(document => document with
        {
            TargetPage = document.TargetPage with { FrameListIncludeUnmeasured = value },
        });
}
