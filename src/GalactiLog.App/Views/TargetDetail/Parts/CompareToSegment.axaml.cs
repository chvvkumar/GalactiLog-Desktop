using Avalonia.Controls;

namespace GalactiLog.App.Views.TargetDetail.Parts;

public partial class CompareToSegment : StackPanel
{
    public CompareToSegment() => InitializeComponent();

    /// <summary>Whether "Compare to" is drawn before the two buttons; a narrow host turns it off
    /// and the buttons' tips carry it.</summary>
    public bool HasLabel
    {
        get => CompareToLabel.IsVisible;
        set => CompareToLabel.IsVisible = value;
    }
}
