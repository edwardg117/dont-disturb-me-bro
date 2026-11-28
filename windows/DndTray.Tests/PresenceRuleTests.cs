using DndTray.Core;

namespace DndTray.Tests;

public class PresenceRuleTests
{
    [Theory]
    [InlineData("Busy", true)] [InlineData("DoNotDisturb", true)]
    [InlineData("Available", false)] [InlineData("AvailableIdle", false)]
    [InlineData("Away", false)] [InlineData("BeRightBack", false)]
    [InlineData("BusyIdle", true)] [InlineData("Offline", false)]
    [InlineData("SomethingNew", false)]
    [InlineData("busy", true)] [InlineData("donotdisturb", true)]
    public void Known_values(string a, bool expected) => Assert.Equal(expected, PresenceRule.ShouldLight(a));

    [Theory] [InlineData(null)] [InlineData("")] [InlineData(" ")] [InlineData("PresenceUnknown")]
    public void Unknown_means_leave_alone(string? a) => Assert.Null(PresenceRule.ShouldLight(a));
}
