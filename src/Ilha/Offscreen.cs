using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.UI.Composition;

namespace Ilha;

/// <summary>
/// Draws into a PNG with no window, with the same code that draws on the island: that is how a look is checked without
/// opening it on somebody's screen.
/// </summary>
internal static class Offscreen
{
    /// <param name="size">In DIP; the picture has `scale` pixels for each.</param>
    /// <param name="factory">The one that made the shapes that will be drawn (null = a new one, handed to `draw`).</param>
    public static void ToPng(string path, Vector2 size, float scale, Action<ID2D1DeviceContext, ID2D1Factory1> draw, ID2D1Factory1? factory = null)
    {
        int w = (int)(size.X * scale), h = (int)(size.Y * scale);
        var levels = new[] { Vortice.Direct3D.FeatureLevel.Level_11_0, Vortice.Direct3D.FeatureLevel.Level_10_0 };
        using var d3d = D3D11.D3D11CreateDevice(DriverType.Warp, DeviceCreationFlags.BgraSupport, levels);
        using var dxgi = d3d.QueryInterface<IDXGIDevice>();
        using var own = factory == null ? D2D1.D2D1CreateFactory<ID2D1Factory1>() : null;
        var f = factory ?? own!;
        using var dev = f.CreateDevice(dxgi);
        using var dc = dev.CreateDeviceContext(DeviceContextOptions.None);
        var fmt = new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied);
        using var target = dc.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0, new BitmapProperties1(fmt, 96 * scale, 96 * scale, BitmapOptions.Target));
        dc.Target = target;
        dc.SetDpi(96 * scale, 96 * scale);
        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 1));
        draw(dc, f);
        dc.Transform = Matrix3x2.Identity;
        dc.EndDraw();
        using var cpu = dc.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0, new BitmapProperties1(fmt, 96 * scale, 96 * scale, BitmapOptions.CannotDraw | BitmapOptions.CpuRead));
        cpu.CopyFromBitmap(target);
        var map = cpu.Map(MapOptions.Read);
        try
        {
            using var bmp = new System.Drawing.Bitmap(w, h, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var row = new byte[w * 4];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(map.Bits + y * (int)map.Pitch, row, 0, row.Length);
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
            bmp.UnlockBits(data);
            bmp.Save(path, ImageFormat.Png);
        }
        finally { cpu.Unmap(); }
    }

    /// <summary>
    /// Scenes one under the other, each one on its black pill, standing still: animations are not played, and the logos
    /// that come from strips of frames are left out.
    /// </summary>
    public static void Scenes(string path, Palco p, IReadOnlyList<Cena> scenes, float scale = 2)
    {
        const float GAP = 14, PAD_X = 14, PAD_Y = 10;
        var size = new Vector2(scenes.Max(c => c.Tamanho.X) + 2 * (GAP + PAD_X), GAP + scenes.Sum(c => c.Tamanho.Y + 2 * PAD_Y + GAP));
        ToPng(path, size, scale, (dc, _) =>
        {
            dc.Clear(new Color4(0.36f, 0.4f, 0.46f, 1));
            float y = GAP;
            foreach (var c in scenes)
            {
                float w = c.Tamanho.X + 2 * PAD_X, h = c.Tamanho.Y + 2 * PAD_Y;
                dc.Transform = Matrix3x2.Identity;
                Icone.Retangulo(dc, GAP, y, w, h, MathF.Min(h / 2, 26), new Color4(0, 0, 0, 1));
                foreach (var v in c.Raiz.Children) Draw(dc, p, c, v, Matrix3x2.CreateTranslation(GAP + PAD_X, y + PAD_Y), 1);
                y += h + GAP;
            }
        }, p.G.Fabrica);
    }

    private static void Draw(ID2D1DeviceContext dc, Palco p, Cena scene, Visual v, Matrix3x2 parent, float opacity)
    {
        opacity *= v.Opacity;
        if (opacity <= 0) return;
        Vector2 Dip(Vector3 px) => new Vector2(px.X, px.Y) / p.Escala;
        var place = Matrix3x2.CreateScale(new Vector2(v.Scale.X, v.Scale.Y), Dip(v.CenterPoint)) * Matrix3x2.CreateTranslation(Dip(v.Offset)) * parent;
        if (v is SpriteVisual sprite && scene.Superficies.Find(s => ReferenceEquals(s.Pincel, sprite.Brush)) is { EmPixels: false } surface)
        {
            dc.Transform = place;
            if (opacity < 1) dc.PushLayer(new LayerParameters1 { ContentBounds = new Vortice.RawRectF(-4000, -4000, 4000, 4000), Opacity = opacity, MaskTransform = Matrix3x2.Identity }, null!);
            surface.Drawing(dc, surface.TamanhoDip);
            if (opacity < 1) dc.PopLayer();
        }
        if (v is ContainerVisual box)
            foreach (var child in box.Children) Draw(dc, p, scene, child, place, opacity);
    }
}
