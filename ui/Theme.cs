// Colors (dark/light), menu renderer and drawing helpers.
// Part of Study Tracker (compiled at startup with Add-Type, all files in ui\ together).
// Keep this file ASCII-only: Windows PowerShell 5.1 may read it with the ANSI code page.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// ============================================================ theme

public sealed class Palette
{
    public bool Dark;
    public Color Back, Surface, Surface2, Border, Text, TextDim, TextFaint, Track;
    public Color Focus, Break, Nudge, Night, Water, Away, Paused;

    public Color Kind(string kind)
    {
        switch (kind)
        {
            case "focus": case "intervals": return Focus;
            case "break": case "longbreak": return Break;
            case "nudge": return Nudge;
            case "night": return Night;
            case "water": return Water;
            case "away": return Away;
            case "paused": case "off": return Paused;
            case "info": case "ask": return TextFaint;
            default: return Focus;
        }
    }
}

public static class Theme
{
    public static string Mode = "auto"; // auto | dark | light

    static readonly Palette dark = new Palette
    {
        Dark = true,
        Back = Color.FromArgb(28, 28, 32), Surface = Color.FromArgb(40, 40, 46), Surface2 = Color.FromArgb(54, 54, 62),
        Border = Color.FromArgb(68, 68, 78), Text = Color.FromArgb(242, 242, 245), TextDim = Color.FromArgb(185, 185, 195),
        TextFaint = Color.FromArgb(128, 128, 140), Track = Color.FromArgb(58, 58, 68),
        Focus = Color.FromArgb(82, 152, 255), Break = Color.FromArgb(56, 186, 98), Nudge = Color.FromArgb(240, 170, 50),
        Night = Color.FromArgb(166, 128, 245), Water = Color.FromArgb(60, 176, 240), Away = Color.FromArgb(120, 124, 136),
        Paused = Color.FromArgb(128, 128, 140)
    };

    static readonly Palette light = new Palette
    {
        Dark = false,
        Back = Color.FromArgb(243, 243, 247), Surface = Color.White, Surface2 = Color.FromArgb(234, 234, 240),
        Border = Color.FromArgb(216, 216, 224), Text = Color.FromArgb(26, 26, 32), TextDim = Color.FromArgb(88, 88, 100),
        TextFaint = Color.FromArgb(138, 138, 150), Track = Color.FromArgb(226, 226, 234),
        Focus = Color.FromArgb(38, 112, 232), Break = Color.FromArgb(28, 150, 72), Nudge = Color.FromArgb(214, 138, 18),
        Night = Color.FromArgb(124, 86, 214), Water = Color.FromArgb(18, 140, 214), Away = Color.FromArgb(150, 152, 164),
        Paused = Color.FromArgb(150, 150, 162)
    };

    static bool cachedDark, haveCache;
    static int cachedAt;

    // Windows "app mode" setting: AppsUseLightTheme = 0 means dark. Read at most every 2 seconds.
    public static bool SystemDark()
    {
        int now = Environment.TickCount;
        if (haveCache && unchecked(now - cachedAt) < 2000) return cachedDark;
        bool d = false;
        try
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            d = v is int && (int)v == 0;
        }
        catch { d = false; }
        cachedDark = d; cachedAt = now; haveCache = true;
        return d;
    }

    public static bool IsDark
    {
        get
        {
            if (Mode == "dark") return true;
            if (Mode == "light") return false;
            return SystemDark();
        }
    }

    public static Palette Current { get { return IsDark ? dark : light; } }
    public static Palette For(bool isDark) { return isDark ? dark : light; }

    public static Color Blend(Color a, Color b, double t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
}

// Menus (tray, pause) in the same colors as the rest of the app.
public class MenuColors : ProfessionalColorTable
{
    static Palette P { get { return Theme.Current; } }
    public override Color ToolStripDropDownBackground { get { return P.Surface; } }
    public override Color ImageMarginGradientBegin { get { return P.Surface; } }
    public override Color ImageMarginGradientMiddle { get { return P.Surface; } }
    public override Color ImageMarginGradientEnd { get { return P.Surface; } }
    public override Color MenuBorder { get { return P.Border; } }
    public override Color MenuItemBorder { get { return P.Surface2; } }
    public override Color MenuItemSelected { get { return P.Surface2; } }
    public override Color MenuItemSelectedGradientBegin { get { return P.Surface2; } }
    public override Color MenuItemSelectedGradientEnd { get { return P.Surface2; } }
    public override Color MenuItemPressedGradientBegin { get { return P.Surface2; } }
    public override Color MenuItemPressedGradientMiddle { get { return P.Surface2; } }
    public override Color MenuItemPressedGradientEnd { get { return P.Surface2; } }
    public override Color SeparatorDark { get { return P.Border; } }
    public override Color SeparatorLight { get { return P.Surface; } }
    public override Color CheckBackground { get { return P.Surface2; } }
    public override Color CheckSelectedBackground { get { return P.Surface2; } }
    public override Color CheckPressedBackground { get { return P.Surface2; } }
}

public class ThemedRenderer : ToolStripProfessionalRenderer
{
    public ThemedRenderer() : base(new MenuColors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Current.Text : Theme.Current.TextFaint;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.Current.TextDim;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Rectangle r = e.ImageRectangle;
        Graphics g = e.Graphics;
        SmoothingMode old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (Pen pen = new Pen(Theme.Current.Focus, Math.Max(1.6f, r.Height / 8f)))
        {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
            g.DrawLines(pen, new PointF[] {
                new PointF(r.Left + r.Width * 0.2f, r.Top + r.Height * 0.52f),
                new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.74f),
                new PointF(r.Left + r.Width * 0.8f, r.Top + r.Height * 0.28f) });
        }
        g.SmoothingMode = old;
    }
}

// ============================================================ drawing helpers

static class Gfx
{
    public const TextFormatFlags Base = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    public static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        float d = rad * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        if (d < 1) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Fill(Graphics g, Color c, RectangleF r, float rad)
    {
        using (GraphicsPath p = RoundRect(r, rad))
        using (SolidBrush b = new SolidBrush(c)) { g.FillPath(b, p); }
    }

    public static void Stroke(Graphics g, Color c, RectangleF r, float rad, float width)
    {
        using (GraphicsPath p = RoundRect(r, rad))
        using (Pen pen = new Pen(c, width)) { g.DrawPath(pen, p); }
    }

    public static void Text(Graphics g, string t, Font f, Color c, RectangleF r, TextFormatFlags flags)
    {
        TextRenderer.DrawText(g, t ?? "", f, Rectangle.Round(r), c, flags | Base);
    }

    public static Size Measure(Graphics g, string t, Font f)
    {
        return TextRenderer.MeasureText(g, t ?? "", f, new Size(100000, 100000), Base);
    }

    public static void Drop(Graphics g, Color c, RectangleF r)
    {
        using (GraphicsPath p = new GraphicsPath())
        {
            float cx = r.X + r.Width / 2f, w = r.Width;
            float join = r.Bottom - w / 2f;
            p.AddBezier(cx, r.Y, cx + w * 0.12f, r.Y + r.Height * 0.22f, r.Right, join - w * 0.45f, r.Right, join);
            p.AddArc(r.X, r.Bottom - w, w, w, 0, 180);
            p.AddBezier(r.X, join, r.X, join - w * 0.45f, cx - w * 0.12f, r.Y + r.Height * 0.22f, cx, r.Y);
            p.CloseFigure();
            using (SolidBrush b = new SolidBrush(c)) { g.FillPath(b, p); }
        }
    }

    public static void Gear(Graphics g, Color c, RectangleF r, Color hole)
    {
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, rad = r.Width / 2f;
        PointF[] pts = new PointF[32];
        for (int i = 0; i < pts.Length; i++)
        {
            double a = (i - 0.5) * Math.PI * 2 / pts.Length - Math.PI / 2;
            float rr = (i % 4 < 2) ? rad : rad * 0.72f;
            pts[i] = new PointF(cx + rr * (float)Math.Cos(a), cy + rr * (float)Math.Sin(a));
        }
        using (SolidBrush b = new SolidBrush(c)) { g.FillPolygon(b, pts); }
        float hr = rad * 0.34f;
        using (SolidBrush hb = new SolidBrush(hole)) { g.FillEllipse(hb, cx - hr, cy - hr, hr * 2, hr * 2); }
    }

    public static void Plus(Graphics g, Color c, RectangleF r, float width, bool vertical)
    {
        using (Pen pen = new Pen(c, width))
        {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
            float m = r.Width * 0.3f, cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            g.DrawLine(pen, r.X + m, cy, r.Right - m, cy);
            if (vertical) g.DrawLine(pen, cx, r.Y + m, cx, r.Bottom - m);
        }
    }
}

// Paints the way a double-buffered window does (into a GDI memory buffer), then copies the pixels
// into a bitmap. Drawing ClearType text straight onto a Bitmap gives it dark fringes; this does not.
public static class Offscreen
{
    public static Bitmap Paint(Size size, Action<Graphics> paint)
    {
        Bitmap bmp = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero))
        using (BufferedGraphicsContext ctx = new BufferedGraphicsContext())
        {
            ctx.MaximumBuffer = new Size(size.Width + 1, size.Height + 1);
            using (BufferedGraphics buf = ctx.Allocate(screen, new Rectangle(Point.Empty, size)))
            {
                paint(buf.Graphics);
                using (Graphics target = Graphics.FromImage(bmp)) { buf.Render(target); }
            }
        }
        return bmp;
    }
}
