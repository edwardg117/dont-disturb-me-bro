using DndTray.Core;

namespace DndTray.Tests;

public class EdgeTriggerTests
{
    [Fact] public void First_value_is_emitted() => Assert.Equal(true, new EdgeTrigger().Update(true));
    [Fact] public void Repeat_is_silent() { var e = new EdgeTrigger(); e.Update(true); Assert.Null(e.Update(true)); }
    [Fact] public void Change_is_emitted() { var e = new EdgeTrigger(); e.Update(true); Assert.Equal(false, e.Update(false)); }
    [Fact] public void Reset_re_emits() { var e = new EdgeTrigger(); e.Update(true); e.Reset(); Assert.Equal(true, e.Update(true)); }
}
