using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using DndTray.Core;

namespace DndTray.Ui;

/// <summary>
/// The tray icons, drawn in code at 32×32. Each is created once and lives for the whole process,
/// so callers must not dispose what <see cref="For"/> returns.
/// </summary>
public static class Icons
{
    private const int Size = 32;

    private static readonly Color Red = Color.FromArgb(220, 30, 30);
    private static readonly Color Grey = Color.FromArgb(128, 128, 128);
    private static readonly Color Amber = Color.FromArgb(245, 165, 0);
    private static readonly Color BadgeInk = Color.FromArgb(32, 32, 32);

    private static readonly Lazy<Icon> OnIcon = new(() => Draw(DrawOn));
    private static readonly Lazy<Icon> OffIcon = new(() => Draw(DrawRing));
    private static readonly Lazy<Icon> ProblemIcon = new(() => Draw(g =>
    {
        DrawRing(g);
        DrawBadge(g);
    }));

    public static Icon For(TrayStatus s) => s switch
    {
        TrayStatus.On => OnIcon.Value,
        TrayStatus.Off => OffIcon.Value,
        _ => ProblemIcon.Value, // SignUnreachable and HubMissing look the same; the tooltip tells them apart
    };

    private static void DrawOn(Graphics g)
    {
        using var brush = new SolidBrush(Red);
        g.FillEllipse(brush, 2, 2, Size - 4, Size - 4);
    }

    private static void DrawRing(Graphics g)
    {
        using var pen = new Pen(Grey, 4);
        g.DrawEllipse(pen, 3, 3, Size - 6, Size - 6);
    }

    private static void DrawBadge(Graphics g)
    {
        using var amber = new SolidBrush(Amber);
        g.FillEllipse(amber, 16.5f, 16.5f, 15, 15);

        // "!" as two blocks, so it does not depend on installed fonts.
        using var ink = new SolidBrush(BadgeInk);
        g.SmoothingMode = SmoothingMode.None;
        g.FillRectangle(ink, 23, 19, 2, 7);
        g.FillRectangle(ink, 23, 27, 2, 2);
    }

    /// <summary>Renders into a bitmap and returns an icon that owns its own handle.</summary>
    private static Icon Draw(Action<Graphics> paint)
    {
        using var bitmap = new Bitmap(Size, Size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            paint(g);
        }

        var handle = bitmap.GetHicon();
        try
        {
            // FromHandle does not own the handle; Clone copies it into an icon that does.
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
