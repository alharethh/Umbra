using Umbra.Core.Layout;
using Umbra.Shell.Shell;

namespace Umbra.Shell.Tests;

/// <summary>
/// The Start menu opens by the Start button. With a centred row Start heads the centred block,
/// so the menu has to open centred too; it used to be pinned to the left whatever the row did.
/// </summary>
public class StartMenuAlignmentTests
{
    [Theory]
    [InlineData(BarEdge.Bottom, Alignment.Start, 0)]
    [InlineData(BarEdge.Bottom, Alignment.Center, 1)]
    [InlineData(BarEdge.Top, Alignment.Center, 1)]
    [InlineData(BarEdge.Left, Alignment.Center, 0)]
    [InlineData(BarEdge.Right, Alignment.Center, 0)]
    [InlineData(BarEdge.Left, Alignment.Start, 0)]
    public void The_Start_Menu_Follows_The_Start_Button(BarEdge edge, Alignment alignment, int taskbarAl)
    {
        Assert.Equal(taskbarAl, ShellHost.StartMenuAlignmentFor(edge, alignment));
    }
}
