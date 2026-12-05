using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using GalactiLog.App.ViewModels.Settings;

namespace GalactiLog.App.Views.Settings;

/// <summary>Spec amendment 4c's External Tools settings tab. Every field commits on blur; this
/// view adds the Enter-clears-focus helper <c>StorageTabView</c>'s fields already use, so Enter
/// commits a field the same way blur does, and the two moments the Local API key list follows:
/// it is read each time the tab is shown, and a key shown after a create is forgotten when the
/// tab is left.</summary>
public partial class ExternalToolsTabView : UserControl
{
    public ExternalToolsTabView() => InitializeComponent();

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        RefreshKeys();
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree())
        {
            RefreshKeys();
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        // "You will not see it again" has to stay true after a visit to another tab.
        (DataContext as ExternalToolsTabViewModel)?.ApiKeys?.DismissCreatedKeyCommand.Execute(null);
    }

    private void RefreshKeys()
        => _ = (DataContext as ExternalToolsTabViewModel)?.ApiKeys?.RefreshAsync();

    private void OnCommitFieldKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && TopLevel.GetTopLevel(this)?.FocusManager is { } focus)
        {
            focus.ClearFocus();
            e.Handled = true;
        }
    }
}
