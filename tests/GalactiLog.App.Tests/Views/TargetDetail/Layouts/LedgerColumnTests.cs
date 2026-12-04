using GalactiLog.App.Views.TargetDetail.Layouts;
using GalactiLog.Core.Settings;
using Xunit;

namespace GalactiLog.App.Tests.Views.TargetDetail.Layouts;

// The Nights list divider's width rule (spec.md, Nights list): the rail (the stop) when collapsed,
// and open between the narrowest open form and the table's own width, with nothing drawn between
// the stop and the narrowest open form.
public class LedgerColumnTests
{
    private const double Stop = 40;

    private const double Narrow = 240;

    private const double Open = 400;

    [Theory]
    [InlineData(null, false, 240d, 400d, 400d)] // nothing stored is fully open
    [InlineData(300d, false, 240d, 400d, 300d)]
    [InlineData(900d, false, 240d, 400d, 400d)]
    [InlineData(300d, true, 240d, 400d, 40d)] // collapsed is the stop whatever is stored
    [InlineData(null, true, 240d, 400d, 40d)]
    [InlineData(200d, false, 240d, 400d, 240d)] // a stored open width never draws the rail
    [InlineData(10d, false, 240d, 400d, 240d)]
    [InlineData(null, false, 240d, 240d, 240d)] // no custom column: one open width
    [InlineData(null, false, 240d, 200d, 240d)] // open under the narrowest form: that form wins
    public void WidthOf(double? width, bool collapsed, double narrow, double open, double expected)
        => Assert.Equal(expected, LedgerColumn.WidthOf(width, collapsed, Stop, narrow, open));

    [Theory]
    [InlineData(139d, true)]
    [InlineData(140d, false)] // the midpoint goes to the open form
    [InlineData(300d, false)]
    public void IsNearerTheStop(double width, bool expected)
        => Assert.Equal(expected, LedgerColumn.IsNearerTheStop(width, Stop, Narrow));

    [Theory]
    [InlineData(-200d)]
    [InlineData(40d)]
    [InlineData(139d)]
    public void Committed_NearerTheStop_StoresCollapsed_AndKeepsTheLastOpenWidth(double width)
    {
        var state = LedgerColumn.Committed(new TargetLayoutState { SidebarWidth = 300 }, width, Stop, Narrow, Open);

        Assert.True(state.SidebarCollapsed);
        Assert.Equal(300, state.SidebarWidth);
    }

    [Fact]
    public void Committed_InsideTheTravel_StoresTheWidth()
    {
        var state = LedgerColumn.Committed(new TargetLayoutState { SidebarWidth = 300, SidebarCollapsed = true }, 250, Stop, Narrow, Open);

        Assert.False(state.SidebarCollapsed);
        Assert.Equal(250, state.SidebarWidth);
    }

    [Fact]
    public void Committed_UnderTheNarrowestOpenForm_ButNearerIt_StoresThatForm()
    {
        // The width stored is the width drawn. Red against a stored 180 that a later, narrower
        // title line would then draw.
        var state = LedgerColumn.Committed(new TargetLayoutState { SidebarCollapsed = true }, 180, Stop, Narrow, Open);

        Assert.False(state.SidebarCollapsed);
        Assert.Equal(Narrow, state.SidebarWidth);
    }

    [Theory]
    [InlineData(399.6d)]
    [InlineData(520d)]
    public void Committed_AtOpen_StoresFullyOpen(double width)
    {
        var state = LedgerColumn.Committed(new TargetLayoutState { SidebarWidth = 300, SidebarCollapsed = true }, width, Stop, Narrow, Open);

        Assert.False(state.SidebarCollapsed);
        Assert.Null(state.SidebarWidth);
    }

    [Fact]
    public void Committed_WithOneOpenWidth_StoresFullyOpenFromAnyOpenRelease()
    {
        // No custom column: the narrowest open form is open. Red against a release short of it
        // storing a figure, which would not follow a custom column added later.
        var state = LedgerColumn.Committed(new TargetLayoutState { SidebarCollapsed = true }, 200, Stop, Narrow, Narrow);

        Assert.False(state.SidebarCollapsed);
        Assert.Null(state.SidebarWidth);
    }

    [Theory]
    [InlineData(300d, -24d, 276d)] // inside the travel a step is the step
    [InlineData(300d, 24d, 324d)]
    [InlineData(250d, -24d, 240d)] // the last step down the travel ends on the narrowest open form
    [InlineData(240d, -24d, 40d)] // and the next is the rail
    [InlineData(40d, 24d, 240d)] // one step opens the rail
    [InlineData(40d, -24d, 40d)]
    public void Stepped(double current, double step, double expected)
        => Assert.Equal(expected, LedgerColumn.Stepped(current, step, Stop, Narrow));
}
