using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using GalactiLog.App.ViewModels.TargetDetail;

namespace GalactiLog.App.Views.TargetDetail.Parts;

public partial class FramesPart : UserControl
{
    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<FramesPart, bool>(nameof(IsCompact));

    public static readonly StyledProperty<bool> HasPillRowProperty =
        AvaloniaProperty.Register<FramesPart, bool>(nameof(HasPillRow), defaultValue: true);

    public static readonly StyledProperty<bool> HasActionLabelsProperty =
        AvaloniaProperty.Register<FramesPart, bool>(nameof(HasActionLabels), defaultValue: true);

    public static readonly StyledProperty<bool> HasGradeAxesNamesProperty =
        AvaloniaProperty.Register<FramesPart, bool>(nameof(HasGradeAxesNames), defaultValue: true);

    public static readonly StyledProperty<Control?> ToolbarItemProperty =
        AvaloniaProperty.Register<FramesPart, Control?>(nameof(ToolbarItem));

    public static readonly StyledProperty<bool> HasCompactActionsProperty =
        AvaloniaProperty.Register<FramesPart, bool>(nameof(HasCompactActions));

    private SessionCardViewModel? _card;

    // Whether the card had a table when the controls were last placed.
    private bool _hasTable;

    public FramesPart()
    {
        InitializeComponent();

        // Their own value from the start: a first value equal to the inherited one raises no change,
        // and the controls inside would never hear of the card.
        ChromeLine.DataContext = null;
        FilterLineHost.DataContext = null;
        Place();
    }

    /// <summary>True draws the chrome on two lines, the narrowest form: the tally, Grade by as a
    /// glyph, Compare to without its label and help above the table's toolbar, and on the
    /// toolbar's line the Filter
    /// segment, its outlier pills behind one button, and the actions as glyphs. False draws it all
    /// on the toolbar's line.</summary>
    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>On the one line, whether the outlier pills are drawn in their row; false puts them
    /// behind the one button, as the compact form always does.</summary>
    public bool HasPillRow
    {
        get => GetValue(HasPillRowProperty);
        set => SetValue(HasPillRowProperty, value);
    }

    /// <summary>On the one line, whether the table's actions and Grade by carry their labels;
    /// false draws them as glyphs, as the compact form always does.</summary>
    public bool HasActionLabels
    {
        get => GetValue(HasActionLabelsProperty);
        set => SetValue(HasActionLabelsProperty, value);
    }

    /// <summary>Where Grade by carries its label, whether the label names the axes in use when
    /// they are not all three ("Grade by: HFR, Ecc"); false leaves it at "Grade by", and the
    /// button's accent form and its tip carry the selection.</summary>
    public bool HasGradeAxesNames
    {
        get => GetValue(HasGradeAxesNamesProperty);
        set => SetValue(HasGradeAxesNamesProperty, value);
    }

    /// <summary>What the frame table draws on its toolbar's line before its actions: the whole
    /// chrome line, or the Filter segment alone in the compact form.</summary>
    public Control? ToolbarItem
    {
        get => GetValue(ToolbarItemProperty);
        private set => SetValue(ToolbarItemProperty, value);
    }

    /// <summary>Whether the frame table draws its actions as glyphs.</summary>
    public bool HasCompactActions
    {
        get => GetValue(HasCompactActionsProperty);
        private set => SetValue(HasCompactActionsProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCompactProperty)
        {
            Place();
            ShowPills();
        }
        else if (change.Property == HasPillRowProperty)
        {
            ShowPills();
        }
        else if (change.Property == HasActionLabelsProperty)
        {
            HasCompactActions = IsCompact || !HasActionLabels;
            ShowGradeBy();
        }
        else if (change.Property == HasGradeAxesNamesProperty)
        {
            ShowGradeBy();
        }
        else if (change.Property == DataContextProperty)
        {
            // Both can sit in the table's toolbar, whose context is the table, so they keep the card's.
            var card = DataContext as SessionCardViewModel;
            ChromeLine.DataContext = card;
            FilterLineHost.DataContext = card;
            Watch(card);
        }
    }

    private void Watch(SessionCardViewModel? card)
    {
        if (_card is not null)
        {
            _card.PropertyChanged -= OnCardChanged;
        }

        _card = card;
        if (card is not null)
        {
            card.PropertyChanged += OnCardChanged;
        }

        Follow();
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SessionCardViewModel.FrameTable)
            or nameof(SessionCardViewModel.OutlierPills)
            or nameof(SessionCardViewModel.HasActiveFilters))
        {
            Dispatcher.UIThread.Post(Follow);
        }
    }

    // The card's table came, went or changed its filter.
    private void Follow()
    {
        if (_hasTable != (_card?.FrameTable is not null))
        {
            Place();
        }

        ShowPills();
    }

    // Grade by follows the table's actions: a glyph until the form has room for labels, then its
    // two words, and from the form with room for them the axes in use after the words when they
    // are not all three. In every form its tip says what the full label would, and its accent
    // form marks a narrowed selection.
    private void ShowGradeBy()
    {
        var labelled = !HasCompactActions;
        GradeByGlyph.IsVisible = !labelled;
        GradeByLabel.IsVisible = labelled && !HasGradeAxesNames;
        GradeByNamedLabel.IsVisible = labelled && HasGradeAxesNames;
        GradeByChevron.IsVisible = labelled;
    }

    // Set from code: the bound row stayed empty on first load, and the cause was not found.
    private void ShowPills()
    {
        var table = _card?.FrameTable;
        RigPillRow.ItemsSource = table?.RigPills;
        RigPillRow.IsVisible = table?.IsMultiRig == true;

        // One of the two drawings of the outlier pills. The button's figure is every flag of the
        // night, or the pill the table is filtered to, so a filter set from the flyout stays named
        // once the flyout is closed.
        var pills = _card?.OutlierPills ?? [];
        var row = HasPillRow && !IsCompact;
        if (row)
        {
            OutlierMenuButton.Flyout?.Hide();
        }

        OutlierGroup.IsVisible = pills.Count > 0 && row;
        OutlierMenuButton.IsVisible = pills.Count > 0 && !row;
        OutlierMenuCount.Text = pills.FirstOrDefault(pill => pill.IsActive)?.ShortLabel
            ?? pills.Sum(pill => pill.Count).ToString(CultureInfo.CurrentCulture);
    }

    // Every moving control leaves every host before any takes it, so no host keeps one. The one
    // line is the table's toolbar's, so a night with no table yet keeps the chrome line above
    // where the table will be, whole, and hands it over once the table is there.
    private void Place()
    {
        // Grade by moves with the chrome line, and a flyout left open over the move would keep
        // its place and lose the card.
        GradeByButton.Flyout?.Hide();

        ToolbarItem = null;
        FramesChrome.Content = null;
        PillHost.Content = null;

        HasCompactActions = IsCompact || !HasActionLabels;
        CompareToSegment.HasLabel = !IsCompact;
        ShowGradeBy();
        _hasTable = _card?.FrameTable is not null;
        if (IsCompact)
        {
            FramesChrome.Margin = new Thickness(0, 0, 0, 4);
            FramesChrome.Content = ChromeLine;
            ToolbarItem = FilterLineHost;
            return;
        }

        PillHost.Content = FilterLineHost;
        if (_hasTable)
        {
            FramesChrome.Margin = default;
            ToolbarItem = ChromeLine;
            return;
        }

        FramesChrome.Margin = new Thickness(0, 0, 0, 4);
        FramesChrome.Content = ChromeLine;
    }
}
