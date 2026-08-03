using DeskManager.Core.Windows;

namespace DeskManager.Core.Tests.Windows;

public sealed class IslandInteractionStateMachineTests
{
    [Fact]
    public void HoverAndLeave_RespectExactThresholdsAndInteractionLock()
    {
        var model = new IslandInteractionStateMachine();
        var now = DateTimeOffset.UtcNow;
        model.HotspotEntered(now);
        Assert.False(model.Tick(now.AddMilliseconds(249)));
        Assert.True(model.Tick(now.AddMilliseconds(250)));
        Assert.Equal(IslandPresentationState.Expanded, model.State);
        model.PointerLeft(now.AddMilliseconds(300));
        model.SetInteractionLock(true);
        Assert.False(model.Tick(now.AddMilliseconds(1000)));
        model.SetInteractionLock(false);
        model.PointerLeft(now.AddMilliseconds(1000));
        Assert.False(model.Tick(now.AddMilliseconds(1399)));
        Assert.True(model.Tick(now.AddMilliseconds(1400)));
        Assert.Equal(IslandPresentationState.Collapsed, model.State);
    }

    [Fact]
    public void EscapeAndFullscreen_FollowQuickDetailExpandedCollapsedSequence()
    {
        var model = new IslandInteractionStateMachine();
        Assert.True(model.ActivateExpanded());
        Assert.True(model.OpenQuickDetail());
        Assert.True(model.Escape());
        Assert.Equal(IslandPresentationState.Expanded, model.State);
        Assert.True(model.Escape());
        Assert.Equal(IslandPresentationState.Collapsed, model.State);
        Assert.True(model.SetFullscreen(true));
        Assert.Equal(IslandPresentationState.Suspended, model.State);
        Assert.True(model.SetFullscreen(false));
        Assert.Equal(IslandPresentationState.Collapsed, model.State);
    }
}
