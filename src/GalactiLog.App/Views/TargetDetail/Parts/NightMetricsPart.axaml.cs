using Avalonia;
using Avalonia.Controls;

namespace GalactiLog.App.Views.TargetDetail.Parts;

public partial class NightMetricsPart : UserControl
{
    /// <summary>False folds the lane down to its header line: the pills and the chevron stay,
    /// the plot goes, and the host hides the timeline with it. The chevron in the header writes
    /// it; the host stores it.</summary>
    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<NightMetricsPart, bool>(nameof(IsOpen), defaultValue: true);

    public NightMetricsPart() => InitializeComponent();

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }
}
