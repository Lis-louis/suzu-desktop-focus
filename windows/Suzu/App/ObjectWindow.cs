using System.Drawing.Drawing2D;
using Suzu.Core;
using Suzu.Platform;

namespace Suzu.App;

/// <summary>
/// 家具・食べ物を 1 つずつ表示するウィンドウ群（macOS 版 ObjectWindow.swift の ObjectLayer に相当）。
/// 重なり順は 椅子 ＜ 鈴 ＜ 机 ＜ 食べ物。画像が manifest に登録されていればそれを、なければ仮の絵を描く。
/// </summary>
internal sealed class ObjectLayer : IDisposable
{
    private readonly Dictionary<int, ObjectWindow> _windows = new();
    private int _drawnRevision = -1;
    private double _drawnHeight;

    /// <summary>ドラッグで動かしている（物の底辺の中央・シミュレーション座標）</summary>
    public event Action<int, PointD>? Moved;
    /// <summary>離した</summary>
    public event Action<int, PointD>? Dropped;
    /// <summary>右クリック（画面座標）</summary>
    public event Action<int, Point>? MenuRequested;

    /// <summary>画像（manifest の objects に登録されたもの）。名前と高さから縮小済みの画像を返す。</summary>
    public Func<ObjectKind, int, Bitmap?> ImageFor { get; set; } = (_, _) => null;

    public bool KeepOnTop { get; set; } = true;
    public byte Alpha { get; set; } = 255;

    /// <summary>世界の物に合わせてウィンドウを作り直し、位置を合わせる。作ったら true（重なり順を整え直す合図）。</summary>
    public bool Sync(WorldObjects world, double bodyPx, bool visible)
    {
        if (!visible) { HideAll(); return false; }
        if (world.Revision == _drawnRevision && _windows.Count == world.Objects.Count && bodyPx == _drawnHeight) return false;
        _drawnRevision = world.Revision;
        _drawnHeight = bodyPx;
        var ids = world.Objects.Select(o => o.Id).ToHashSet();
        foreach (var id in _windows.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            _windows[id].Dispose();
            _windows.Remove(id);
        }
        bool created = false;
        foreach (var o in world.Objects)
        {
            if (!_windows.TryGetValue(o.Id, out var w))
            {
                w = new ObjectWindow(o.Id);
                w.Moved += (id, p) => Moved?.Invoke(id, p);
                w.Dropped += (id, p) => Dropped?.Invoke(id, p);
                w.MenuRequested += (id, p) => MenuRequested?.Invoke(id, p);
                _windows[o.Id] = w;
                created = true;
            }
            w.KeepOnTop = KeepOnTop;
            w.Alpha = Alpha;
            var size = o.Kind.Size(bodyPx);
            // 先に出しておく（ウィンドウができる前に描いても画面に反映されず、見えないままになる）
            if (!w.Visible) { w.Show(); created = true; }
            w.Update(o, size.Width, size.Height, ImageFor(o.Kind, (int)Math.Ceiling(size.Height)));
        }
        return created;
    }

    /// <summary>
    /// 重なり順を整える。Windows では鈴のウィンドウが動くたびに最前面へ上がるので、
    /// 鈴と重なっている机・食べ物を鈴より手前に、椅子を鈴のすぐ後ろに置き直す。
    /// </summary>
    public void Restack(WorldObjects world, IntPtr mascot, Rectangle mascotRect, bool all)
    {
        if (!KeepOnTop) return;
        const uint flags = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE;
        ObjectKind[] order = [ObjectKind.Desk, ObjectKind.Sushi, ObjectKind.Meat, ObjectKind.Rice, ObjectKind.Cake, ObjectKind.Drink];
        foreach (var k in order)
            foreach (var o in world.Objects.Where(o => o.Kind == k))
                if (_windows.TryGetValue(o.Id, out var w) && w.IsHandleCreated && (all || w.ScreenRect.IntersectsWith(mascotRect)))
                    Native.SetWindowPos(w.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, flags);
        foreach (var o in world.Objects.Where(o => o.Kind == ObjectKind.Chair))
            if (_windows.TryGetValue(o.Id, out var w) && w.IsHandleCreated && (all || w.ScreenRect.IntersectsWith(mascotRect)))
                Native.SetWindowPos(w.Handle, mascot, 0, 0, 0, 0, flags);
    }

    public void HideAll()
    {
        foreach (var w in _windows.Values) w.Dispose();
        _windows.Clear();
        _drawnRevision = -1;
    }

    /// <summary>表示を作り直す（大きさ・不透明度が変わったときなど）</summary>
    public void Invalidate()
    {
        _drawnRevision = -1;
        foreach (var w in _windows.Values) w.ForceRedraw();
    }

    public void Dispose() => HideAll();
}

internal sealed class ObjectWindow : LayeredWindow
{
    public event Action<int, PointD>? Moved;
    public event Action<int, PointD>? Dropped;
    public event Action<int, Point>? MenuRequested;

    private readonly int _id;
    private LayeredSurface? _surface;
    private (ObjectKind Kind, bool Empty, int Servings, int W, int H, Bitmap? Image) _drawn;
    private bool _forceRedraw = true;
    private Point _origin = new(int.MinValue, int.MinValue);
    private Point? _downAt;
    private Point _grabOffset;
    private bool _dragging;
    private const int Pad = 2;

    public ObjectWindow(int id) { _id = id; }

    /// <summary>画面上の位置と大きさ（物理ピクセル）</summary>
    public Rectangle ScreenRect => _surface == null ? Rectangle.Empty : new Rectangle(_origin, new Size(_surface.Width, _surface.Height));

    public void ForceRedraw() => _forceRedraw = true;

    public void Update(WorldObject o, double width, double height, Bitmap? image)
    {
        int w = (int)Math.Ceiling(width) + Pad * 2, h = (int)Math.Ceiling(height) + Pad * 2;
        var key = (o.Kind, o.Consumed, o.ServingsLeft, w, h, image);
        bool redraw = _forceRedraw || _surface == null || _drawn != key;
        if (redraw)
        {
            if (_surface == null || _surface.Width != w || _surface.Height != h)
            {
                _surface?.Dispose();
                _surface = new LayeredSurface(w, h);
            }
            using (var g = _surface.BeginDraw())
            {
                Theme.PrepareHighQuality(g);
                var r = new RectangleF(Pad, Pad, w - Pad * 2, h - Pad * 2);
                if (image != null && !o.Consumed)
                {
                    float s = Math.Min(r.Width / image.Width, r.Height / image.Height);
                    float iw = image.Width * s, ih = image.Height * s;
                    g.DrawImage(image, r.X + (r.Width - iw) / 2, r.Bottom - ih, iw, ih);
                }
                else PlaceholderArt.Draw(g, o.Kind, r, o.Consumed, o.ServingsLeft);
            }
            _drawn = key;
            _forceRedraw = false;
        }
        if (_dragging) return;
        int left = (int)Math.Round(o.X - w / 2.0);
        int top = (int)Math.Round(-o.Y - h + Pad);
        if (redraw || _origin.X == int.MinValue) Present(_surface!, left, top);
        else if (_origin != new Point(left, top)) MoveTo(left, top);
        _origin = new Point(left, top);
    }

    /// <summary>物の底辺の中央（シミュレーション座標）</summary>
    private PointD BottomCenter(Point windowTopLeft) =>
        EnvironmentSensor.ToSim(new Point(windowTopLeft.X + (_surface?.Width ?? Width) / 2, windowTopLeft.Y + (_surface?.Height ?? Height) - Pad));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right) { MenuRequested?.Invoke(_id, Cursor.Position); return; }
        if (e.Button != MouseButtons.Left) return;
        _downAt = Cursor.Position;
        _dragging = false;
        _grabOffset = new Point(_origin.X - Cursor.Position.X, _origin.Y - Cursor.Position.Y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_downAt is not { } start || (MouseButtons & MouseButtons.Left) == 0) return;
        var p = Cursor.Position;
        if (!_dragging && Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y) > 3) _dragging = true;
        if (!_dragging) return;
        var tl = new Point(p.X + _grabOffset.X, p.Y + _grabOffset.Y);
        MoveTo(tl.X, tl.Y);
        _origin = tl;
        Moved?.Invoke(_id, BottomCenter(tl));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || _downAt == null) return;
        bool dragged = _dragging;
        _downAt = null;
        _dragging = false;
        if (dragged) Dropped?.Invoke(_id, BottomCenter(_origin));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _surface?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>画像素材がないときの仮の絵。鈴の配色（白・水色・紺）に合わせた、シンプルな 2D の図形。</summary>
internal static class PlaceholderArt
{
    private static readonly Color Wood = Color.FromArgb(232, 210, 176);
    private static readonly Color WoodDark = Color.FromArgb(176, 140, 100);

    public static void Draw(Graphics g, ObjectKind kind, RectangleF r, bool empty, int servings)
    {
        float lw = Math.Max(1f, r.Height / 40f);
        using var pen = new Pen(Theme.Navy, lw);
        void Fill(GraphicsPath path, Color c) { using var b = new SolidBrush(c); g.FillPath(b, path); g.DrawPath(pen, path); }
        GraphicsPath RectPath(RectangleF x) { var p = new GraphicsPath(); p.AddRectangle(x); return p; }
        GraphicsPath Round(RectangleF x, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(rad * 2, Math.Min(x.Width, x.Height)));
            p.AddArc(x.X, x.Y, d, d, 180, 90);
            p.AddArc(x.Right - d, x.Y, d, d, 270, 90);
            p.AddArc(x.Right - d, x.Bottom - d, d, d, 0, 90);
            p.AddArc(x.X, x.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        GraphicsPath Ellipse(RectangleF x) { var p = new GraphicsPath(); p.AddEllipse(x); return p; }

        // GDI+ は y 下向き。r.Bottom が床
        switch (kind)
        {
            case ObjectKind.Desk:
            {
                var top = new RectangleF(r.X, r.Y, r.Width, r.Height * 0.16f);
                using (var p = Round(top, lw * 2)) Fill(p, Wood);
                var apron = new RectangleF(r.X + r.Width * 0.05f, top.Bottom, r.Width * 0.9f, r.Height * 0.12f);
                using (var p = RectPath(apron)) Fill(p, WoodDark);
                float legW = r.Width * 0.06f;
                foreach (var x in new[] { r.X + r.Width * 0.08f, r.Right - r.Width * 0.08f - legW })
                    using (var p = RectPath(new RectangleF(x, apron.Bottom, legW, r.Bottom - apron.Bottom))) Fill(p, WoodDark);
                break;
            }
            case ObjectKind.Chair:
            {
                float seatY = r.Bottom - r.Height * 0.45f;
                var back = new RectangleF(r.X + r.Width * 0.12f, r.Y, r.Width * 0.76f, seatY - r.Y);
                using (var p = Round(back, r.Width * 0.12f)) Fill(p, Wood);
                var cushion = RectangleF.Inflate(back, -back.Width * 0.16f, -back.Height * 0.2f);
                using (var p = Round(cushion, cushion.Width * 0.2f)) Fill(p, Theme.SuzuBubble);
                var seat = new RectangleF(r.X, seatY, r.Width, r.Height * 0.12f);
                using (var p = Round(seat, lw * 2)) Fill(p, Theme.Accent);
                float legW = r.Width * 0.09f;
                foreach (var x in new[] { r.X + r.Width * 0.1f, r.Right - r.Width * 0.1f - legW })
                    using (var p = RectPath(new RectangleF(x, seat.Bottom, legW, r.Bottom - seat.Bottom))) Fill(p, WoodDark);
                break;
            }
            case ObjectKind.Drink:
            {
                var glass = new RectangleF(r.X + r.Width * 0.12f, r.Bottom - r.Height * 0.82f, r.Width * 0.76f, r.Height * 0.82f);
                if (!empty)
                {
                    float level = 0.25f + 0.65f * servings / 3f;
                    float lh = (glass.Height - lw * 2) * level;
                    using (var b = new SolidBrush(Color.FromArgb(170, 214, 255)))
                        g.FillRectangle(b, glass.X + lw, glass.Bottom - lw - lh, glass.Width - lw * 2, lh);
                    using var straw = new Pen(Color.FromArgb(255, 140, 170), lw * 1.5f);
                    g.DrawLine(straw, glass.X + glass.Width * 0.6f, glass.Bottom - glass.Height * 0.3f, glass.Right + r.Width * 0.02f, r.Y);
                }
                using (var b = new SolidBrush(Color.FromArgb(64, 255, 255, 255))) g.FillRectangle(b, glass);
                g.DrawRectangle(pen, glass.X, glass.Y, glass.Width, glass.Height);
                break;
            }
            default:
            {
                bool bowl = kind == ObjectKind.Rice;
                var plate = bowl
                    ? new RectangleF(r.X + r.Width * 0.15f, r.Bottom - r.Height * 0.55f, r.Width * 0.7f, r.Height * 0.55f)
                    : new RectangleF(r.X, r.Bottom - r.Height * 0.28f, r.Width, r.Height * 0.28f);
                if (bowl)
                {
                    using var p = new GraphicsPath();
                    p.AddBezier(plate.X, plate.Y, plate.X + plate.Width * 0.1f, plate.Bottom + plate.Height * 0.3f,
                                plate.Right - plate.Width * 0.1f, plate.Bottom + plate.Height * 0.3f, plate.Right, plate.Y);
                    p.CloseFigure();
                    Fill(p, Theme.SuzuBubble);
                }
                else using (var p = Ellipse(plate)) Fill(p, Color.White);
                if (empty) break;
                switch (kind)
                {
                    case ObjectKind.Sushi:
                        for (int i = 0; i < 2; i++)
                        {
                            float w = r.Width * 0.36f, x = r.X + r.Width * (0.1f + 0.44f * i);
                            var rice = new RectangleF(x, plate.Y + plate.Height * 0.5f - r.Height * 0.32f, w, r.Height * 0.32f);
                            using (var p = Round(rice, rice.Height * 0.45f)) Fill(p, Color.White);
                            var fish = new RectangleF(x - w * 0.05f, rice.Y - rice.Height * 0.25f, w * 1.1f, rice.Height * 0.7f);
                            using (var p = Round(fish, fish.Height * 0.45f)) Fill(p, i == 0 ? Color.FromArgb(255, 140, 100) : Color.FromArgb(230, 70, 80));
                        }
                        break;
                    case ObjectKind.Meat:
                    {
                        var steak = new RectangleF(r.X + r.Width * 0.12f, plate.Y + plate.Height * 0.5f - r.Height * 0.5f, r.Width * 0.62f, r.Height * 0.5f);
                        using (var p = Ellipse(steak)) Fill(p, Color.FromArgb(150, 85, 55));
                        using (var grill = new Pen(Color.FromArgb(95, 50, 30), lw))
                            for (int i = 0; i < 3; i++)
                            {
                                float x = steak.X + steak.Width * (0.3f + 0.2f * i);
                                g.DrawLine(grill, x - steak.Width * 0.08f, steak.Bottom - steak.Height * 0.25f, x + steak.Width * 0.08f, steak.Y + steak.Height * 0.25f);
                            }
                        using (var p = Ellipse(new RectangleF(steak.Right - r.Width * 0.02f, plate.Y + plate.Height * 0.5f - r.Height * 0.3f, r.Width * 0.2f, r.Height * 0.3f)))
                            Fill(p, Color.FromArgb(120, 190, 110));
                        break;
                    }
                    case ObjectKind.Rice:
                    {
                        float dh = plate.Height * (servings >= 2 ? 0.95f : 0.6f);
                        var dome = new RectangleF(plate.X + plate.Width * 0.04f, plate.Y + plate.Height * 0.35f - dh, plate.Width * 0.92f, dh);
                        using (var p = Ellipse(dome)) Fill(p, Color.White);
                        break;
                    }
                    case ObjectKind.Cake:
                    {
                        var body = new RectangleF(r.X + r.Width * 0.15f, plate.Y + plate.Height * 0.5f - r.Height * 0.5f, r.Width * 0.7f, r.Height * 0.5f);
                        using (var p = RectPath(body)) Fill(p, Color.FromArgb(255, 248, 235));
                        using (var b = new SolidBrush(Color.FromArgb(255, 200, 210)))
                            g.FillRectangle(b, body.X + lw, body.Y + body.Height * 0.42f, body.Width - lw * 2, body.Height * 0.16f);
                        var berry = new RectangleF(body.X + body.Width / 2 - r.Width * 0.12f, body.Y - r.Height * 0.19f, r.Width * 0.24f, r.Height * 0.24f);
                        using (var p = Ellipse(berry)) Fill(p, Color.FromArgb(235, 60, 80));
                        break;
                    }
                }
                break;
            }
        }
    }
}
