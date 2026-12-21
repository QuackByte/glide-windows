namespace Glide.Core.Tests;

public class TaskbarSpaceTests
{
    private static readonly Rect Taskbar = new(0, 2484, 4112, 96);

    private static TaskbarSpace? Find(double iconsLeft, double iconsRight, double start = 0) =>
        TaskbarSpace.Find(Taskbar, start, iconsLeft, iconsRight, trayLeft: 3557, margin: 16, minimum: 300);

    [Fact]
    public void LeftOfCenteredIcons() =>
        Assert.Equal(new TaskbarSpace(new Rect(16, 2484, 1715, 96), false), Find(1747, 2365));

    [Fact]
    public void BetweenLeftAlignedIconsAndTheTray() =>
        Assert.Equal(new TaskbarSpace(new Rect(650, 2484, 2891, 96), true), Find(16, 634));

    [Fact]
    public void AfterTheWidgets() => Assert.Equal(316, Find(1747, 2365, start: 300)!.Frame.X);

    [Fact]
    public void ManyCenteredIconsLeaveNoRoomOnEitherSide() => Assert.Null(Find(100, 3500));

    [Fact]
    public void WorkspacesNeverGiveWay()
    {
        Assert.DoesNotContain(TopBarItem.Workspaces, TopBarItems.FirstToGo);
        // Every other item has its turn, once.
        Assert.Equal(TopBarItems.All.Where(i => i != TopBarItem.Workspaces).Order(), TopBarItems.FirstToGo.Order());
    }
}
