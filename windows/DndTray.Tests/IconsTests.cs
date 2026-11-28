using System.Drawing;
using DndTray.Core;
using DndTray.Ui;

namespace DndTray.Tests;

public class IconsTests
{
    private static Color Pixel(TrayStatus status, int x, int y)
    {
        using var bitmap = Icons.For(status).ToBitmap();
        return bitmap.GetPixel(x, y);
    }

    private static bool IsRed(Color c) => c.A > 200 && c.R > 180 && c.G < 80 && c.B < 80;

    private static bool IsGrey(Color c) => c.A > 200 && Math.Abs(c.R - c.G) < 10 && Math.Abs(c.G - c.B) < 10 && c.R is > 80 and < 200;

    private static bool IsAmber(Color c) => c.A > 200 && c.R > 200 && c.G is > 120 and < 220 && c.B < 60;

    [Theory]
    [InlineData(TrayStatus.On)]
    [InlineData(TrayStatus.Off)]
    [InlineData(TrayStatus.SignUnreachable)]
    [InlineData(TrayStatus.HubMissing)]
    public void Every_icon_is_32_by_32(TrayStatus status) =>
        Assert.Equal(new Size(32, 32), Icons.For(status).Size);

    [Fact]
    public void On_is_a_filled_red_circle()
    {
        Assert.True(IsRed(Pixel(TrayStatus.On, 16, 16)));
        Assert.True(IsRed(Pixel(TrayStatus.On, 5, 16)));
        Assert.Equal(0, Pixel(TrayStatus.On, 0, 0).A);
    }

    [Fact]
    public void Off_is_a_grey_ring_with_a_hollow_centre()
    {
        Assert.True(IsGrey(Pixel(TrayStatus.Off, 3, 16)));
        Assert.Equal(0, Pixel(TrayStatus.Off, 16, 16).A);
        Assert.False(IsAmber(Pixel(TrayStatus.Off, 25, 25)));
    }

    [Theory]
    [InlineData(TrayStatus.SignUnreachable)]
    [InlineData(TrayStatus.HubMissing)]
    public void Problems_are_a_grey_ring_with_an_amber_badge(TrayStatus status)
    {
        Assert.True(IsGrey(Pixel(status, 3, 16)));
        Assert.True(IsAmber(Pixel(status, 20, 25)));
    }

    [Fact]
    public void Icons_are_cached_so_callers_need_not_dispose_them() =>
        Assert.Same(Icons.For(TrayStatus.On), Icons.For(TrayStatus.On));
}
