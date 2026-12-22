using System;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Ilha.Recorder;

/// <summary>
/// Draws menu icons (each on the menu's gray ball) into a PNG with no window, with the same drawing code the menu uses,
/// so the icons can be checked without opening the island. With no list: the recorder's two tiles, idle and recording.
/// </summary>
internal static class IconPreview
{
    public static void Render(string path, float scale = 6) => Render(path, new Action<ID2D1DeviceContext, ID2D1Factory1, System.Drawing.RectangleF>[]
    {
        (dc, f, box) => Icons.Camera(dc, f, box, live: false),
        (dc, f, box) => Icons.Camera(dc, f, box, live: true),
        (dc, f, box) => Icons.MicTile(dc, f, box, live: false),
        (dc, f, box) => Icons.MicTile(dc, f, box, live: true),
    }, scale);

    public static void Render(string path, Action<ID2D1DeviceContext, ID2D1Factory1, System.Drawing.RectangleF>[] icons, float scale = 6)
    {
        const float BALL = 54, CELL = 64;
        Offscreen.ToPng(path, new Vector2(CELL * icons.Length, CELL), scale, (dc, f) =>
        {
            for (int i = 0; i < icons.Length; i++)
            {
                var center = new Vector2(CELL * i + CELL / 2, CELL / 2);
                Icone.Circulo(dc, center, BALL / 2, new Color4(1, 1, 1, 0.06f));
                var box = new System.Drawing.RectangleF(center.X - 12, center.Y - 12, 24, 24);
                // the menu draws icons for 24 DIP and scales them by 28/24
                dc.Transform = Matrix3x2.CreateScale(28f / 24f, center);
                icons[i](dc, f, box);
                dc.Transform = Matrix3x2.Identity;
            }
        });
    }
}
