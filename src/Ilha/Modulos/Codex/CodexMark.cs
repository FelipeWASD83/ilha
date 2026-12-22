using System;
using System.Numerics;
using Ilha.Games;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Windows.UI.Composition;

namespace Ilha.Codex;

/// <summary>
/// The symbol of Codex on the island: a terminal prompt, a chevron and a cursor on a blue tile, so it is never taken for
/// Claude's coral star. It is drawn here on purpose: OpenAI's logo is a brand and this repository is public. It moves in
/// the compositor, in 24 steps a second like the strips of the other logos.
/// </summary>
internal sealed class CodexMark
{
    public enum Mood
    {
        /// <summary>The cursor comes and goes slowly.</summary>
        Thinking,
        /// <summary>The cursor types, again and again.</summary>
        Working,
        /// <summary>Orange, and beating: it needs the person.</summary>
        Waiting,
        /// <summary>Types once and stays (the alert at the end).</summary>
        Done,
    }

    private const int STEPS_A_SECOND = 24;

    private readonly Compositor _c;
    private readonly ContainerVisual _box;
    private readonly Visual _warm, _cursor;
    private Mood? _mood;

    /// <param name="side">In DIP; the tile fills 5/6 of it.</param>
    public CodexMark(Palco p, Cena scene, Vector2 pos, float side)
    {
        _c = p.C;
        _box = p.C.CreateContainerVisual();
        _box.Size = p.Px(new Vector2(side, side));
        _box.Offset = new Vector3(p.Px(pos), 0);
        _box.CenterPoint = new Vector3(_box.Size / 2, 0);
        scene.Raiz.Children.InsertAtTop(_box);
        var whole = new Vector2(side, side);
        Celebrations.Layer(p, scene, Vector2.Zero, whole, (dc, s) => Tile(dc, s.X, false), _box);
        _warm = Celebrations.Layer(p, scene, Vector2.Zero, whole, (dc, s) => Tile(dc, s.X, true), _box);
        _warm.Opacity = 0;
        Celebrations.Layer(p, scene, Vector2.Zero, whole, (dc, s) => Chevron(dc, p.G.Fabrica, s.X), _box);
        _cursor = Celebrations.Layer(p, scene, Vector2.Zero, whole, (dc, s) => Cursor(dc, s.X), _box);
        // it grows from its left end, like something being typed
        _cursor.CenterPoint = new Vector3(_box.Size.X * CURSOR.X, _box.Size.Y / 2, 0);
    }

    public void Show(Mood mood)
    {
        if (_mood == mood) return;
        bool first = _mood == null;
        _mood = mood;
        foreach (string property in new[] { "Opacity", "Scale" }) _cursor.StopAnimation(property);
        _box.StopAnimation("Scale");
        _cursor.Opacity = 1;
        _cursor.Scale = _box.Scale = Vector3.One;
        float warm = mood == Mood.Waiting ? 1 : 0;
        if (first) _warm.Opacity = warm;
        else
        {
            var change = _c.CreateScalarKeyFrameAnimation();
            change.InsertKeyFrame(1f, warm);
            change.Duration = TimeSpan.FromMilliseconds(240);
            _warm.StartAnimation("Opacity", change);
        }
        switch (mood)
        {
            case Mood.Thinking:
                Play(_cursor, "Opacity", 2.2, true, at => 0.6f + 0.4f * MathF.Cos(at * MathF.Tau));
                break;
            case Mood.Working:
                Play(_cursor, "Scale", 1.5, true, at => new Vector3(Typed(at), 1, 1));
                break;
            case Mood.Waiting:
                Play(_box, "Scale", 1.3, true, at => new Vector3(Vector2.One * (1.05f - 0.05f * MathF.Cos(at * MathF.Tau)), 1));
                break;
            case Mood.Done:
                Play(_cursor, "Scale", 1.0, false, at => new Vector3(Typed(at), 1, 1));
                break;
        }
    }

    /// <summary>Four letters in the first half, and then it rests.</summary>
    private static float Typed(float at) => MathF.Min(1, MathF.Floor(at * 8 + 1) / 4);

    private void Play(Visual v, string property, double seconds, bool forever, Func<float, float> value)
    {
        var a = _c.CreateScalarKeyFrameAnimation();
        Frames(seconds, (at, easing) => a.InsertKeyFrame(at, value(at), easing));
        Start(v, property, a, seconds, forever);
    }

    private void Play(Visual v, string property, double seconds, bool forever, Func<float, Vector3> value)
    {
        var a = _c.CreateVector3KeyFrameAnimation();
        Frames(seconds, (at, easing) => a.InsertKeyFrame(at, value(at), easing));
        Start(v, property, a, seconds, forever);
    }

    private void Frames(double seconds, Action<float, CompositionEasingFunction> frame)
    {
        var step = _c.CreateStepEasingFunction(1);
        int n = (int)(seconds * STEPS_A_SECOND);
        for (int i = 0; i <= n; i++) frame(i / (float)n, step);
    }

    private static void Start(Visual v, string property, KeyFrameAnimation a, double seconds, bool forever)
    {
        a.Duration = TimeSpan.FromSeconds(seconds);
        if (forever) a.IterationBehavior = AnimationIterationBehavior.Forever;
        v.StartAnimation(property, a);
    }

    // ------------------------------------------------------------------ the drawing, in parts of the side

    private static readonly System.Drawing.RectangleF CURSOR = new(0.525f, 0.62f, 0.2f, 0.09f);

    private static void Tile(ID2D1DeviceContext dc, float side, bool warm)
    {
        float edge = side / 12, size = side - 2 * edge;
        var (from, to) = warm
            ? (new Color4(1f, 0.71f, 0.2f, 1f), new Color4(0.97f, 0.5f, 0.02f, 1f))
            : (new Color4(0.35f, 0.6f, 1f, 1f), new Color4(0.36f, 0.27f, 0.95f, 1f));
        using var stops = dc.CreateGradientStopCollection(new[] { new GradientStop(0f, from), new GradientStop(1f, to) });
        using var fill = dc.CreateLinearGradientBrush(new LinearGradientBrushProperties
        {
            StartPoint = new Vector2(edge + size * 0.2f, edge), EndPoint = new Vector2(edge + size * 0.8f, edge + size),
        }, stops);
        var tile = new RoundedRectangle(new System.Drawing.RectangleF(edge, edge, size, size), size * 0.3f, size * 0.3f);
        dc.FillRoundedRectangle(ref tile, fill);
    }

    private static void Chevron(ID2D1DeviceContext dc, ID2D1Factory1 f, float side)
    {
        using var line = f.CreatePathGeometry();
        using (var s = line.Open())
        {
            s.BeginFigure(new Vector2(0.29f, 0.35f) * side, FigureBegin.Hollow);
            s.AddLine(new Vector2(0.44f, 0.5f) * side);
            s.AddLine(new Vector2(0.29f, 0.65f) * side);
            s.EndFigure(FigureEnd.Open);
            s.Close();
        }
        using var white = dc.CreateSolidColorBrush(Cor.Branco);
        using var round = f.CreateStrokeStyle(new StrokeStyleProperties { StartCap = CapStyle.Round, EndCap = CapStyle.Round, LineJoin = LineJoin.Round });
        dc.DrawGeometry(line, white, side * 0.09f, round);
    }

    private static void Cursor(ID2D1DeviceContext dc, float side) =>
        Icone.Retangulo(dc, CURSOR.X * side, CURSOR.Y * side, CURSOR.Width * side, CURSOR.Height * side, CURSOR.Height * side / 2, Cor.Branco);
}
