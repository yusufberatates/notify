// UI for HealthReminders.ps1 (compiled at startup with Add-Type).
// Keep this file ASCII-only: Windows PowerShell 5.1 may read it with the ANSI code page.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// ============================================================ platform helpers

public static class NativeHelpers
{
    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)]
    static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr memory);

    // A menu opened from a window that is not in the foreground would not close when you click elsewhere.
    public static void Foreground(IntPtr h) { try { SetForegroundWindow(h); } catch { } }

    public static double IdleSeconds()
    {
        LASTINPUTINFO l = new LASTINPUTINFO();
        l.cbSize = (uint)Marshal.SizeOf(l);
        if (!GetLastInputInfo(ref l)) return 0;
        return unchecked((uint)Environment.TickCount - l.dwTime) / 1000.0;
    }

    // Crisp text on scaled displays (otherwise Windows stretches the windows and they look blurry).
    public static void MakeDpiAware() { try { SetProcessDPIAware(); } catch { } }

    public static float Scale()
    {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { return g.DpiX / 96f; }
    }

    // 1 = this session is locked, 0 = unlocked, -1 = unknown. Cheaper than looking for LogonUI.exe.
    // WTSINFOEXW: DWORD Level, then a union that holds 64-bit fields (so it starts at offset 8):
    // SessionId (8), SessionState (12), SessionFlags (16). Flags: 0 = locked, 1 = unlocked.
    public static int SessionLockState()
    {
        IntPtr buf = IntPtr.Zero;
        int bytes;
        try
        {
            if (!WTSQuerySessionInformationW(IntPtr.Zero, -1, 25 /* WTSSessionInfoEx */, out buf, out bytes) || buf == IntPtr.Zero || bytes < 20) return -1;
            if (Marshal.ReadInt32(buf, 0) != 1) return -1;
            int flags = Marshal.ReadInt32(buf, 16);
            if (flags == 0) return 1;
            if (flags == 1) return 0;
            return -1;
        }
        catch { return -1; }
        finally { if (buf != IntPtr.Zero) { try { WTSFreeMemory(buf); } catch { } } }
    }

    // States 2 (busy: a fullscreen app), 3 (fullscreen Direct3D) and 4 (presentation mode) mean fullscreen.
    // A normal maximized window with a title bar does not count (with an auto-hiding taskbar it fills the screen too).
    public static bool IsFullscreenState(int state, bool zoomedWithCaption)
    {
        return (state == 2 || state == 3 || state == 4) && !zoomedWithCaption;
    }

    public static bool FullscreenAppActive()
    {
        try
        {
            int state;
            if (SHQueryUserNotificationState(out state) != 0) return false;
            if (state != 2 && state != 3 && state != 4) return false;
            IntPtr fg = GetForegroundWindow();
            bool zoomedWithCaption = fg != IntPtr.Zero && IsZoomed(fg) && (GetWindowLong(fg, -16) & 0x00C00000) == 0x00C00000;
            return IsFullscreenState(state, zoomedWithCaption);
        }
        catch { return false; }
    }
}

public static class Dwm
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    // Windows 11 rounded corners for borderless windows.
    public static void Round(IntPtr h) { try { int v = 2; DwmSetWindowAttribute(h, 33, ref v, 4); } catch { } }

    // Dark title bar when the dark theme is used.
    public static void DarkTitle(IntPtr h, bool dark) { try { int v = dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref v, 4); } catch { } }
}

// Knows whether the screen is locked (Win+L), which the app counts as being away on a break.
public class SessionWatcher : NativeWindow
{
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hWnd, int dwFlags);

    public static volatile bool IsLocked;
    static SessionWatcher instance;

    public static void Start()
    {
        if (instance != null) return;
        instance = new SessionWatcher();
        instance.CreateHandle(new CreateParams());
        try { WTSRegisterSessionNotification(instance.Handle, 0); } catch { }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x02B1) // WM_WTSSESSION_CHANGE
        {
            int code = m.WParam.ToInt32();
            if (code == 7) IsLocked = true;        // WTS_SESSION_LOCK
            else if (code == 8) IsLocked = false;  // WTS_SESSION_UNLOCK
        }
        else if (m.Msg == 0x0016 && m.WParam != IntPtr.Zero) // WM_ENDSESSION: shutting down or signing out
        {
            Ui.Raise("sessionend", "");
        }
        base.WndProc(ref m);
    }
}

// Actions from the dashboard, floating timer and menus go back to PowerShell through here.
public static class Ui
{
    public static Action<string, string> OnAction;
    public static void Raise(string action, string arg)
    {
        if (OnAction == null) return;
        try { OnAction(action, arg ?? ""); } catch (Exception) { }
    }
}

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

// ============================================================ data passed from PowerShell

public class Segment
{
    public DateTime Start, End;
    public string Kind, Subject = "";
    public Segment(DateTime start, DateTime end, string kind) { Start = start; End = end; Kind = kind; }
    public Segment(DateTime start, DateTime end, string kind, string subject) { Start = start; End = end; Kind = kind; Subject = subject ?? ""; }
}

// A piece of focus time from the timeline, for the Courses view (Day = the study day it counts for).
public class StudySession
{
    public DateTime Day, Start, End;
    public string Subject = "";
    public StudySession(DateTime day, DateTime start, DateTime end, string subject) { Day = day.Date; Start = start; End = end; Subject = subject ?? ""; }
}

public class DayStat
{
    public DateTime Date;
    public double FocusMin;
    public int Blocks, Water;
    public string[] SubjectNames = new string[0];     // focus minutes per subject from the timeline ("" = no subject)
    public double[] SubjectMinutes = new double[0];
    public DateTime StoppedAt = DateTime.MinValue;    // end of the day's last focus or break
    public DayStat(DateTime date, double focusMin, int blocks, int water) { Date = date; FocusMin = focusMin; Blocks = blocks; Water = water; }
    public bool Active { get { return Blocks > 0 || FocusMin >= 25; } }
}

public class DashState
{
    public string Phase = "focus";   // focus | break | longbreak | paused | away | off | intervals
    public string Title = "", SubText = "", DateText = "", UpNext = "";
    public DateTime PhaseStart = DateTime.Now, PhaseEnd = DateTime.Now, Now = DateTime.Now, DayStart = DateTime.Today;
    public bool LiveClock = true;
    public int BlockIndex, BlocksPerSet;
    public string PresetKey = "", PresetShort = "";
    public string[] PresetKeys = new string[0], PresetShorts = new string[0];
    public int FocusMinutesPerBlock = 50;
    public double TodayFocusMin, FocusGoalMin = 300, WeeklyGoalMin = 1500;
    public int TodayBlocks, Water, WaterGoal = 12, GlassMl = 250, AwayBreakMin = 5, BedRepeatMin = 30;
    public string[] Subjects = new string[0];
    public string[] OldSubjects = new string[0];   // names in the last 7 days of the timeline that are not in Subjects
    public string Subject = "", NoteText = "";
    public string[] ExamNames = new string[0];
    public DateTime[] ExamDates = new DateTime[0];
    public bool BedtimeOn, MiniShow = true, CanExtend, Full;
    public string BedtimeTime = "22:30", ThemeMode = "auto";
    public List<Segment> Segments = new List<Segment>();
    public List<DateTime> WaterTimes = new List<DateTime>();
    public List<DayStat> History = new List<DayStat>();   // oldest first, today last
    public List<StudySession> Sessions = new List<StudySession>();   // all focus time in the timeline, the running piece included

    static CultureInfo Inv { get { return CultureInfo.InvariantCulture; } }

    public DateTime Clock() { return LiveClock ? DateTime.Now : Now; }

    public double RemainingFraction(DateTime now)
    {
        double total = (PhaseEnd - PhaseStart).TotalSeconds;
        if (total <= 0) return 0;
        return Math.Max(0, Math.Min(1, (PhaseEnd - now).TotalSeconds / total));
    }

    public string TimeText(DateTime now)
    {
        if (Phase == "away") return Fmt(now - PhaseStart);
        if (PhaseEnd <= PhaseStart && (Phase == "paused" || Phase == "off")) return "--:--";
        TimeSpan r = PhaseEnd - now;
        if (r < TimeSpan.Zero) r = TimeSpan.Zero;
        return Fmt(r);
    }

    static string Fmt(TimeSpan t)
    {
        int total = (int)Math.Ceiling(Math.Max(0, t.TotalSeconds));
        int h = total / 3600, m = (total % 3600) / 60, s = total % 60;
        if (h > 0) return string.Format(Inv, "{0}:{1:00}:{2:00}", h, m, s);
        return string.Format(Inv, "{0:00}:{1:00}", m, s);
    }

    public string PhaseLabel()
    {
        switch (Phase)
        {
            case "focus": return "FOCUS";
            case "break": return "BREAK";
            case "longbreak": return "LONG BREAK";
            case "paused": return "PAUSED";
            case "away": return "AWAY";
            case "off": return "OFF HOURS";
            case "intervals": return "NEXT REMINDER";
            default: return (Phase ?? "").ToUpperInvariant();
        }
    }

    public string ShortLabel()
    {
        string l = PhaseLabel();
        if (Phase == "focus" && BlocksPerSet > 0) l += "  " + BlockIndex.ToString(Inv) + "/" + BlocksPerSet.ToString(Inv);
        return l;
    }

    public static string Dur(double minutes)
    {
        int m = (int)Math.Round(Math.Max(0, minutes));
        if (m < 60) return m.ToString(Inv) + "m";
        int h = m / 60, r = m % 60;
        if (r == 0) return h.ToString(Inv) + "h";
        return string.Format(Inv, "{0}h {1:00}m", h, r);
    }
}

// ============================================================ tray icon art

public static class TrayArt
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    public static Icon Make(string phase, double remaining)
    {
        return MakeSized(Math.Max(16, SystemInformation.SmallIconSize.Width), phase, remaining);
    }

    // A small "time left" pie: full at the start of a block, empty when the break is due.
    public static Icon MakeSized(int n, string phase, double remaining)
    {
        Palette p = Theme.Current;
        using (Bitmap bmp = new Bitmap(n, n))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float pad = n * 0.06f;
                RectangleF r = new RectangleF(pad, pad, n - 2 * pad, n - 2 * pad);
                Color c = p.Kind(phase);
                using (SolidBrush faint = new SolidBrush(Color.FromArgb(95, c))) { g.FillEllipse(faint, r); }
                using (SolidBrush b = new SolidBrush(c))
                {
                    if (phase == "paused" || phase == "off")
                    {
                        float bw = n * 0.13f, bh = n * 0.42f, top = n / 2f - bh / 2f;
                        g.FillRectangle(b, n / 2f - bw * 1.45f, top, bw, bh);
                        g.FillRectangle(b, n / 2f + bw * 0.45f, top, bw, bh);
                    }
                    else
                    {
                        float sweep = (float)(360.0 * Math.Max(0, Math.Min(1, remaining)));
                        if (sweep >= 359.5f) g.FillEllipse(b, r);
                        else if (sweep > 0.5f) g.FillPie(b, r.X, r.Y, r.Width, r.Height, -90f, sweep);
                    }
                }
            }
            IntPtr h = bmp.GetHicon();
            Icon tmp = Icon.FromHandle(h);
            Icon copy = (Icon)tmp.Clone();
            tmp.Dispose();
            DestroyIcon(h);
            return copy;
        }
    }
}

// ============================================================ popups

// A button drawn on a Label. A real Button grabs keyboard focus when clicked, which would
// activate the popup and pull focus away from whatever you are typing in; a Label never does.
class QuietButton : Label
{
    readonly Color normal, hover, edge;

    public QuietButton(Palette p)
    {
        normal = p.Surface2;
        hover = Theme.Blend(p.Surface2, p.Text, 0.12);
        edge = p.Border;
        UseCompatibleTextRendering = false;
        AutoSize = true;
        BackColor = normal;
        ForeColor = p.Text;
        Cursor = Cursors.Hand;
        TextAlign = ContentAlignment.MiddleCenter;
        MouseEnter += delegate { if (Tag != null) BackColor = hover; };
        MouseLeave += delegate { if (Tag != null) BackColor = normal; };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Tag == null) return;
        using (Pen pen = new Pen(edge)) { e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1); }
    }
}

// Silent, always-on-top popup in the bottom-right corner. It is the app's own window,
// so Windows Do Not Disturb does not hide it, and it never steals keyboard focus.
public class QuietPopup : Form
{
    // Called with the button id; return text to relabel the button and keep the popup open,
    // or null/empty to close the popup.
    public static Func<string, string> Callback;
    static QuietPopup current;

    // A popup that arrives while the bedtime popup or a question ("Were you studying?") is open waits for it.
    // Only the newest one waits, and any popup shown in the meantime replaces it.
    sealed class Waiting { public string Title, Body, Kind; public int Seconds; public string[] Buttons; public DateTime At; }
    static Waiting waiting;

    // Fullscreen check for the countdown, at most once a second.
    static bool fsValue, fsKnown;
    static int fsAt;
    static bool FullscreenNow()
    {
        int now = Environment.TickCount;
        if (!fsKnown || unchecked(now - fsAt) > 1000) { fsValue = NativeHelpers.FullscreenAppActive(); fsAt = now; fsKnown = true; }
        return fsValue;
    }

    static Font fTitle, fBody, fButton, fHint;
    static void EnsureFonts()
    {
        if (fTitle != null) return;
        fTitle = new Font("Segoe UI Semibold", 11.5f);
        fBody = new Font("Segoe UI", 10f);
        fButton = new Font("Segoe UI", 9.5f);
        fHint = new Font("Segoe UI", 8f);
    }

    readonly string kind;
    string defaultId;       // "~id" button: sent when the popup closes without a button click
    bool answered;

    readonly Timer countdown = new Timer();
    readonly float s;
    readonly Palette p;
    readonly Panel progress;
    readonly int totalMs, barLeft, barWidth;
    int remainingMs, shownAt;

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* NOACTIVATE */ | 0x00000080 /* TOOLWINDOW */ | 0x00000008 /* TOPMOST */;
            cp.ClassStyle |= 0x00020000; // drop shadow
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Dwm.Round(Handle); }

    public static QuietPopup Pop(string title, string body, int seconds, string kind, string[] buttons)
    {
        if (current != null && !current.IsDisposed && ShouldQueue(current.kind, kind))
        {
            waiting = new Waiting { Title = title, Body = body, Seconds = seconds, Kind = kind, Buttons = buttons, At = DateTime.Now };
            return null;
        }
        waiting = null;   // this one is newer
        Dismiss();
        QuietPopup pop = new QuietPopup(title, body, seconds, kind, buttons);
        current = pop;
        pop.Show();
        return pop;
    }

    // True when a new popup of this kind must wait for the one on screen:
    // the bedtime popup and questions are not replaced by other popups.
    public static bool ShouldQueue(string currentKind, string newKind)
    {
        return (currentKind == "night" || currentKind == "ask") && newKind != currentKind;
    }

    // The countdown waits until there has been keyboard or mouse input since the popup appeared,
    // so a popup that arrives while you work on paper is still there when you look up.
    public static bool ShouldHold(double idleMs, double shownForMs)
    {
        return idleMs >= shownForMs;
    }

    // ... except over a fullscreen video or game: no input there means you are watching, so it times out.
    public static bool ShouldHold(double idleMs, double shownForMs, bool fullscreen)
    {
        return !fullscreen && ShouldHold(idleMs, shownForMs);
    }

    // Closes the popup on screen if it is of this kind (the bedtime popup once the night is over).
    public static void DismissKind(string kind)
    {
        if (current != null && !current.IsDisposed && current.kind == kind) Dismiss();
    }

    public static string CurrentKind { get { return current == null || current.IsDisposed ? null : current.kind; } }

    static void Later(Action a)
    {
        Timer t = new Timer();
        t.Interval = 60;
        t.Tick += delegate { t.Stop(); t.Dispose(); try { a(); } catch (Exception) { } };
        t.Start();
    }

    static void ShowWaiting()
    {
        Waiting w = waiting;
        waiting = null;
        if (w == null || (DateTime.Now - w.At).TotalMinutes > 10) return;
        Pop(w.Title, w.Body, w.Seconds, w.Kind, w.Buttons);
    }

    // Builds a popup without showing it (used by tests).
    public static QuietPopup Build(string title, string body, int seconds, string kind, string[] buttons)
    {
        return new QuietPopup(title, body, seconds, kind, buttons);
    }

    public static string DefaultId { get { return current == null ? null : current.defaultId; } }

    public static void Dismiss()
    {
        QuietPopup old = current;
        current = null;
        if (old != null && !old.IsDisposed) old.Close();
    }

    int Px(float v) { return (int)Math.Round(v * s); }

    static string Lines(string text)
    {
        if (text == null) return "";
        return text.Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    Label MakeLabel(string text, Font font, Color color, int maxWidth)
    {
        Label l = new Label();
        l.UseCompatibleTextRendering = false;
        l.AutoSize = true;
        l.MaximumSize = new Size(maxWidth, 0);
        l.Font = font;
        l.ForeColor = color;
        l.BackColor = Color.Transparent;
        l.Text = Lines(text);
        l.Cursor = Cursors.Hand;
        return l;
    }

    QuietPopup(string title, string body, int seconds, string kind, string[] buttons)
    {
        EnsureFonts();
        this.kind = kind ?? "info";
        s = NativeHelpers.Scale();
        p = Theme.Current;
        Color accent = p.Kind(kind);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = p.Surface;
        Text = title;

        int width = Px(420), pad = Px(16), bar = Px(6), left = bar + pad, inner = width - left - pad;

        Label t = MakeLabel(title, fTitle, p.Text, inner);
        t.Location = new Point(left, pad);
        Controls.Add(t);
        int y = pad + t.PreferredSize.Height + Px(6);

        Label b = MakeLabel(body, fBody, p.TextDim, inner);
        b.Location = new Point(left, y);
        Controls.Add(b);
        y += b.PreferredSize.Height + Px(12);

        if (buttons != null && buttons.Length > 0)
        {
            int x = left, rowH = 0;
            foreach (string spec in buttons)
            {
                if (string.IsNullOrEmpty(spec)) continue;
                if (spec[0] == '~') { defaultId = spec; continue; }   // not drawn
                string[] parts = spec.Split(new char[] { '|' }, 2);
                QuietButton btn = new QuietButton(p);
                btn.Tag = parts[0];
                btn.Text = parts.Length > 1 ? parts[1] : parts[0];
                btn.Font = fButton;
                btn.Padding = new Padding(Px(9), Px(5), Px(9), Px(5));
                btn.Click += OnButtonClick;
                Controls.Add(btn);
                Size ps = btn.PreferredSize;
                if (x > left && x + ps.Width > left + inner) { x = left; y += rowH + Px(6); rowH = 0; }
                btn.Location = new Point(x, y);
                x += ps.Width + Px(8);
                rowH = Math.Max(rowH, ps.Height);
            }
            if (rowH > 0) y += rowH + Px(10);
        }

        Label hint = MakeLabel("click to dismiss", fHint, p.TextFaint, inner);
        hint.Location = new Point(left, y);
        Controls.Add(hint);
        int height = y + hint.PreferredSize.Height + pad;

        Panel accentBar = new Panel();
        accentBar.BackColor = accent;
        accentBar.Cursor = Cursors.Hand;
        accentBar.SetBounds(0, 0, bar, height);
        Controls.Add(accentBar);

        // Time-left line along the bottom; it shrinks until the popup closes by itself.
        barLeft = bar;
        barWidth = width - bar;
        progress = new Panel();
        progress.BackColor = Theme.Blend(p.Surface, accent, 0.55);
        progress.SetBounds(barLeft, height - Px(3), barWidth, Px(3));
        Controls.Add(progress);

        ClientSize = new Size(width, height);
        Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(wa.Right - width - Px(16), wa.Bottom - height - Px(16));

        EventHandler close = delegate { Close(); };
        Click += close; t.Click += close; b.Click += close; hint.Click += close; accentBar.Click += close;

        totalMs = Math.Max(3, seconds) * 1000;
        remainingMs = totalMs;
        shownAt = Environment.TickCount;
        countdown.Interval = 250;
        countdown.Tick += delegate
        {
            if (Bounds.Contains(Cursor.Position)) return; // mouse over it: keep it open
            if (ShouldHold(NativeHelpers.IdleSeconds() * 1000.0, unchecked(Environment.TickCount - shownAt), FullscreenNow())) return;
            remainingMs -= countdown.Interval;
            if (remainingMs <= 0) { countdown.Stop(); Close(); return; }
            progress.Width = (int)(barWidth * Math.Min(1.0, remainingMs / (double)totalMs));
        };
        countdown.Start();
    }

    void OnButtonClick(object sender, EventArgs e)
    {
        QuietButton btn = (QuietButton)sender;
        string id = btn.Tag as string;
        if (id == null) return;              // already used
        string result = null;
        answered = true;
        try { if (Callback != null) result = Callback(id); }
        catch (Exception) { result = null; }
        if (IsDisposed || Disposing) return;
        if (!string.IsNullOrEmpty(result))
        {
            btn.Tag = null;
            btn.Text = result;
            btn.ForeColor = p.Break;
            btn.BackColor = BackColor;
            btn.Cursor = Cursors.Default;
            btn.Invalidate();
            if (remainingMs < 5000) remainingMs = 5000;
        }
        else Close();
    }

    // Test hook: acts as if the button with this id was clicked. Returns false if there is none.
    public bool SimulateClick(string id)
    {
        foreach (Control c in Controls)
        {
            QuietButton btn = c as QuietButton;
            if (btn != null && (btn.Tag as string) == id) { OnButtonClick(btn, EventArgs.Empty); return true; }
        }
        return false;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        countdown.Stop();
        countdown.Dispose();
        bool wasCurrent = current == this;
        if (wasCurrent) current = null;
        base.OnFormClosed(e);
        if (!answered && defaultId != null && Callback != null)
        {
            string id = defaultId;
            answered = true;
            Later(delegate { Callback(id); });
        }
        if (wasCurrent && (kind == "night" || kind == "ask") && waiting != null) Later(ShowWaiting);
    }
}

// Plain window for error text. Unlike MessageBox it never plays a sound.
public class InfoWindow : Form
{
    public static void DisplayModal(string title, string text)
    {
        using (InfoWindow w = new InfoWindow(title, text)) { w.ShowDialog(); }
    }

    InfoWindow(string title, string text)
    {
        float s = NativeHelpers.Scale();
        Palette p = Theme.Current;
        AutoScaleMode = AutoScaleMode.None;
        Text = title;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        BackColor = p.Back;

        TextBox box = new TextBox();
        box.Multiline = true; box.ReadOnly = true; box.WordWrap = true;
        box.BorderStyle = BorderStyle.None; box.ScrollBars = ScrollBars.Vertical;
        box.Font = new Font("Segoe UI", 10f);
        box.BackColor = p.Back; box.ForeColor = p.Text;
        box.Dock = DockStyle.Fill; box.TabStop = false;
        box.Text = (text ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
        Panel holder = new Panel();
        holder.Dock = DockStyle.Fill;
        holder.Padding = new Padding((int)(18 * s));
        holder.Controls.Add(box);

        Button close = new Button();
        close.Text = "Close";
        close.Dock = DockStyle.Bottom;
        close.Height = (int)(38 * s);
        close.FlatStyle = FlatStyle.Flat;
        close.FlatAppearance.BorderSize = 0;
        close.BackColor = p.Surface2;
        close.ForeColor = p.Text;
        close.Click += delegate { Close(); };

        Controls.Add(holder);
        Controls.Add(close);
        AcceptButton = close;
        CancelButton = close;
        ClientSize = new Size((int)(520 * s), (int)(300 * s));
        Shown += delegate { close.Focus(); };
    }
}

// ============================================================ dashboard

public class Hit
{
    public Rectangle Rect; public string Id, Action, Arg;
    public Hit(Rectangle r, string id, string action, string arg) { Rect = r; Id = id; Action = action; Arg = arg; }
}

public class Tip
{
    public Rectangle Rect; public string Text;
    public Tip(Rectangle r, string text) { Rect = r; Text = text; }
}

// Draws the whole dashboard (one page, or the settings page) and records clickable areas.
public class DashPainter : IDisposable
{
    public const int W = 980, H = 736;
    public const string AppName = "Study Tracker";
    public DashState St;
    public float S = 1f;
    public bool SettingsView;
    public bool CoursesView;
    public bool SkipTooltip;      // the window draws the tooltip on its own, over a cached frame
    public bool PreviewText;      // tests and previews: draw the text box contents (the window uses real TextBoxes)
    public string HoverId;
    public string ExamHint;       // shown next to the exam Add button (bad date, missing name)
    public string RenameFrom;     // the subject being renamed (the add box asks for its new name)
    public RectangleF NoteBox, SubjectBox, ExamNameBox, ExamDateBox;   // where the window puts its TextBoxes
    public RectangleF TimeBar;                                         // today's timeline bar (empty in settings)
    public DateTime BarStart, BarEnd;                                  // the times at its left and right ends
    public DateTime SelFrom = DateTime.MinValue, SelTo = DateTime.MinValue;   // span picked on the timeline
    public Point Mouse = new Point(-10000, -10000);
    public readonly List<Hit> Hits = new List<Hit>();
    public readonly List<Tip> Tips = new List<Tip>();

    Palette p;
    DateTime now;
    Graphics g;
    Font fTitle, fSection, fLabel, fSmall, fTiny, fValue, fValue2, fTime, fPhase, fButton, fSetting, fTinyBold;
    float fontScale = -1;

    const TextFormatFlags L = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
    const TextFormatFlags C = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
    const TextFormatFlags RT = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;

    static CultureInfo Inv { get { return CultureInfo.InvariantCulture; } }
    static string Dur(double m) { return DashState.Dur(m); }

    float X(float v) { return v * S; }
    RectangleF R(float x, float y, float w, float h) { return new RectangleF(x * S, y * S, w * S, h * S); }

    Font MakeFont(string family, float pt) { return new Font(family, pt * S * 96f / 72f, FontStyle.Regular, GraphicsUnit.Pixel); }

    Font[] AllFonts() { return new Font[] { fTitle, fSection, fLabel, fSmall, fTiny, fTinyBold, fValue, fValue2, fTime, fPhase, fButton, fSetting }; }

    void FreeFonts() { foreach (Font f in AllFonts()) if (f != null) f.Dispose(); }

    public void Dispose() { FreeFonts(); fTitle = null; fontScale = -1; }

    void EnsureFonts()
    {
        if (fontScale == S) return;
        FreeFonts();
        fontScale = S;
        fTitle = MakeFont("Segoe UI Semibold", 15f);
        fSection = MakeFont("Segoe UI Semibold", 8.5f);
        fLabel = MakeFont("Segoe UI", 10f);
        fSmall = MakeFont("Segoe UI", 9f);
        fTiny = MakeFont("Segoe UI", 8f);
        fTinyBold = MakeFont("Segoe UI Semibold", 8f);
        fValue = MakeFont("Segoe UI Semibold", 18f);
        fValue2 = MakeFont("Segoe UI Semibold", 14f);
        fTime = MakeFont("Segoe UI Light", 34f);
        fPhase = MakeFont("Segoe UI Semibold", 10f);
        fButton = MakeFont("Segoe UI Semibold", 9.5f);
        fSetting = MakeFont("Segoe UI Semibold", 10.5f);
    }

    public Hit HitAt(Point pt)
    {
        for (int i = Hits.Count - 1; i >= 0; i--) if (Hits[i].Rect.Contains(pt)) return Hits[i];
        return null;
    }

    public Tip TipAt(Point pt)
    {
        for (int i = Tips.Count - 1; i >= 0; i--) if (Tips[i].Rect.Contains(pt)) return Tips[i];
        return null;
    }

    // For tests and previews: draws the dashboard into a bitmap.
    public static Bitmap Render(DashState st, bool settings, float scale, Point mouse, string hover)
    {
        return Render(st, settings, scale, mouse, hover, null);
    }

    public static Bitmap RenderCourses(DashState st, float scale, Point mouse, string hover, DateTime day)
    {
        using (DashPainter dp = new DashPainter())
        {
            dp.St = st; dp.S = scale; dp.CoursesView = true; dp.Mouse = mouse; dp.HoverId = hover; dp.PreviewText = true;
            if (day != DateTime.MinValue) dp.PickDay(day);
            Size size = new Size((int)Math.Round(W * scale), (int)Math.Round(H * scale));
            return Offscreen.Paint(size, delegate(Graphics gr) { dp.Draw(gr, size); });
        }
    }

    public static Bitmap Render(DashState st, bool settings, float scale, Point mouse, string hover, string examHint)
    {
        using (DashPainter dp = new DashPainter())
        {
            dp.St = st; dp.S = scale; dp.SettingsView = settings; dp.Mouse = mouse; dp.HoverId = hover;
            dp.PreviewText = true; dp.ExamHint = examHint;
            Size size = new Size((int)Math.Round(W * scale), (int)Math.Round(H * scale));
            return Offscreen.Paint(size, delegate(Graphics gr) { dp.Draw(gr, size); });
        }
    }

    void Txt(string t, Font f, Color c, RectangleF r, TextFormatFlags fl) { Gfx.Text(g, t, f, c, r, fl); }
    void Section(string t, float x, float y) { Txt(t, fSection, p.TextFaint, R(x, y, 300, 16), L); }
    void AddHit(RectangleF r, string id, string action, string arg) { Hits.Add(new Hit(Rectangle.Round(r), id, action, arg)); }
    void AddTip(RectangleF r, string text) { Tips.Add(new Tip(Rectangle.Round(r), text)); }

    public void Draw(Graphics graphics, Size size)
    {
        g = graphics;
        p = Theme.Current;
        EnsureFonts();
        Hits.Clear();
        Tips.Clear();
        NoteBox = SubjectBox = ExamNameBox = ExamDateBox = TimeBar = RectangleF.Empty;
        now = (St == null) ? DateTime.Now : St.Clock();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(p.Back);
        if (St == null) return;
        DrawHeader();
        if (SettingsView) DrawSettings();
        else if (CoursesView) DrawCourses();
        else
        {
            DrawTimerCard();
            DrawToday();
            DrawTimeline();
            DrawInsights();
            DrawWeek();
            DrawHeatmap();
            DrawNoteStrip();
        }
        if (!SkipTooltip) DrawTooltip(size);
    }

    // The window keeps the last full drawing and puts only the tooltip on top while the mouse moves.
    public void DrawTooltipOn(Graphics graphics, Size size)
    {
        if (St == null || fTitle == null) return;
        g = graphics;
        p = Theme.Current;
        DrawTooltip(size);
    }

    // ---------------------------------------------------- header
    void DrawHeader()
    {
        Txt(AppName, fTitle, p.Text, R(24, 14, 400, 34), L);
        float titleRight = X(24) + Gfx.Measure(g, AppName, fTitle).Width;
        RectangleF gear = R(W - 24 - 38, 14, 38, 34);
        bool hov = HoverId == "gear";
        Color under = (hov || SettingsView) ? p.Surface2 : p.Back;
        if (hov || SettingsView) Gfx.Fill(g, p.Surface2, gear, X(8));
        float gs = X(18);
        Gfx.Gear(g, SettingsView ? p.Focus : p.TextDim, new RectangleF(gear.X + (gear.Width - gs) / 2, gear.Y + (gear.Height - gs) / 2, gs, gs), under);
        AddHit(gear, "gear", "ui:settings", "");
        AddTip(gear, SettingsView ? "Back to the dashboard" : "Settings");
        if (SettingsView) return;

        float right = gear.X - X(10);

        // Courses: month table and every day per course (a second page of the dashboard).
        {
            string ct = "Courses";
            Size cs = Gfx.Measure(g, ct, fSmall);
            float cw = cs.Width + X(24);
            RectangleF cr = new RectangleF(right - cw, X(18), cw, X(26));
            bool chov = HoverId == "courses";
            Color cbg = CoursesView ? Theme.Blend(p.Surface2, p.Focus, p.Dark ? 0.35 : 0.18) : p.Surface2;
            if (chov) cbg = Theme.Blend(cbg, p.Text, 0.08);
            Gfx.Fill(g, cbg, cr, cr.Height / 2);
            Txt(ct, fSmall, CoursesView ? p.Text : p.TextDim, cr, C);
            AddHit(cr, "courses", "ui:courses", "");
            AddTip(cr, CoursesView ? "Back to the dashboard" : "Time per course: this month and every day");
            right = cr.X - X(8);
        }

        string pill = St.PresetShort ?? "";
        if (pill.Length > 0)
        {
            Size ts = Gfx.Measure(g, pill, fSmall);
            float pw = ts.Width + X(24);
            RectangleF pr = new RectangleF(right - pw, X(18), pw, X(26));
            bool ph = HoverId == "pill";
            Gfx.Fill(g, ph ? Theme.Blend(p.Surface2, p.Text, 0.08) : p.Surface2, pr, pr.Height / 2);
            Txt(pill, fSmall, p.TextDim, pr, C);
            AddHit(pr, "pill", "ui:settings", "");
            AddTip(pr, "Cycle - change it in Settings");
            right = pr.X - X(8);
        }

        // Subject pill with a small arrow: opens the subject menu.
        bool hasSubjects = St.Subjects != null && St.Subjects.Length > 0;
        string subj = !string.IsNullOrEmpty(St.Subject) ? St.Subject : (hasSubjects ? "No subject" : "Add a subject");
        Size ss = Gfx.Measure(g, subj, fSmall);
        float sw = ss.Width + X(38);
        RectangleF sr = new RectangleF(right - sw, X(18), sw, X(26));
        bool sh = HoverId == "subj";
        Gfx.Fill(g, sh ? Theme.Blend(p.Surface2, p.Text, 0.08) : p.Surface2, sr, sr.Height / 2);
        Txt(subj, fSmall, string.IsNullOrEmpty(St.Subject) ? p.TextFaint : p.Text, new RectangleF(sr.X + X(12), sr.Y, ss.Width + X(2), sr.Height), L);
        Chevron(new PointF(sr.Right - X(14), sr.Y + sr.Height / 2), p.TextDim);
        AddHit(sr, "subj", hasSubjects ? "ui:subjectmenu" : "ui:settings", "");
        AddTip(sr, hasSubjects ? "Subject for your focus time" : "Add subjects in Settings to see time per subject");

        // Exam countdown after the title.
        if (St.ExamNames != null && St.ExamNames.Length > 0 && St.ExamDates != null && St.ExamDates.Length == St.ExamNames.Length)
        {
            int days = (int)Math.Round((St.ExamDates[0].Date - St.DayStart.Date).TotalDays);
            string when = days <= 0 ? "today" : (days == 1 ? "tomorrow" : "in " + days.ToString(Inv) + " days");
            string et = St.ExamNames[0] + " " + when;
            float maxW = sr.X - X(16) - (titleRight + X(16));
            Size es = Gfx.Measure(g, et, fSmall);
            float ew = Math.Min(maxW, es.Width + X(36));
            if (ew > X(80))
            {
                RectangleF er = new RectangleF(titleRight + X(16), X(18), ew, X(26));
                bool soon = days <= 7;
                Gfx.Fill(g, soon ? Theme.Blend(p.Back, p.Nudge, p.Dark ? 0.22 : 0.16) : p.Surface2, er, er.Height / 2);
                using (SolidBrush db = new SolidBrush(soon ? p.Nudge : p.TextFaint)) { g.FillEllipse(db, er.X + X(11), er.Y + er.Height / 2 - X(3.5f), X(7), X(7)); }
                Txt(et, fSmall, p.Text, new RectangleF(er.X + X(24), er.Y, er.Width - X(30), er.Height), L);
                List<string> lines = new List<string>();
                for (int i = 0; i < St.ExamNames.Length && i < 8; i++)
                {
                    int d = (int)Math.Round((St.ExamDates[i].Date - St.DayStart.Date).TotalDays);
                    lines.Add(string.Format(Inv, "{0}  {1:ddd d MMM}  ({2})", St.ExamNames[i], St.ExamDates[i],
                        d <= 0 ? "today" : (d == 1 ? "tomorrow" : d.ToString(Inv) + " days")));
                }
                AddTip(er, string.Join("\n", lines.ToArray()));
            }
        }
    }

    void Chevron(PointF c, Color color)
    {
        using (Pen pen = new Pen(color, X(1.5f)))
        {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            float w = X(4);
            g.DrawLines(pen, new PointF[] { new PointF(c.X - w, c.Y - w / 2), new PointF(c.X, c.Y + w / 2), new PointF(c.X + w, c.Y - w / 2) });
        }
    }

    // ---------------------------------------------------- timer ring
    void Btn(string id, string action, string arg, RectangleF r, string text, bool primary, Color accent, string tip)
    {
        bool hov = HoverId == id;
        Color bg = primary ? (hov ? Theme.Blend(accent, Color.White, 0.14) : accent)
                           : (hov ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2);
        Gfx.Fill(g, bg, r, X(8));
        if (!primary) Gfx.Stroke(g, p.Border, r, X(8), 1f);
        Txt(text, fButton, primary ? Color.White : p.Text, r, C);
        AddHit(r, id, action, arg);
        if (!string.IsNullOrEmpty(tip)) AddTip(r, tip);
    }

    void DrawTimerCard()
    {
        RectangleF card = R(24, 72, 320, 360);
        Gfx.Fill(g, p.Surface, card, X(14));
        string ph = St.Phase;
        Color c = p.Kind(ph);
        bool idle = ph == "away" || ph == "off" || ph == "paused";
        float cx = X(184), cy = X(208), rad = X(100), thick = X(13);
        RectangleF rr = new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2);
        using (Pen track = new Pen(p.Track, thick)) { g.DrawEllipse(track, rr); }

        double frac = St.RemainingFraction(now);
        if (ph == "away" || ph == "off" || (ph == "paused" && St.PhaseEnd <= St.PhaseStart)) frac = 1;
        Color arcColor = idle ? Theme.Blend(p.Track, c, 0.75) : c;
        if (frac > 0.0005)
        {
            using (Pen arc = new Pen(arcColor, thick))
            {
                arc.StartCap = LineCap.Round; arc.EndCap = LineCap.Round;
                float sweep = (float)(360 * frac);
                if (sweep >= 359.9f) g.DrawEllipse(arc, rr); else g.DrawArc(arc, rr, -90f, sweep);
            }
            if (frac < 0.999 && !idle)
            {
                double ang = (-90 + 360 * frac) * Math.PI / 180;
                float kx = cx + (float)(rad * Math.Cos(ang)), ky = cy + (float)(rad * Math.Sin(ang)), kr = thick * 0.3f;
                using (SolidBrush kb = new SolidBrush(p.Surface)) { g.FillEllipse(kb, kx - kr, ky - kr, kr * 2, kr * 2); }
            }
        }
        Txt(St.PhaseLabel(), fPhase, c, new RectangleF(cx - rad, cy - X(56), rad * 2, X(20)), C);
        Txt(St.TimeText(now), fTime, p.Text, new RectangleF(cx - rad, cy - X(36), rad * 2, X(54)), C);
        Txt(St.SubText, fSmall, p.TextDim, new RectangleF(cx - rad + X(14), cy + X(22), rad * 2 - X(28), X(18)), C);

        Txt(St.Title, fLabel, p.Text, R(24, 322, 320, 20), C);
        if (St.BlocksPerSet > 0 && St.BlocksPerSet <= 12 && (ph == "focus" || ph == "break" || ph == "longbreak"))
        {
            float dot = X(8), gap = X(7);
            float total = St.BlocksPerSet * dot + (St.BlocksPerSet - 1) * gap;
            float dx = cx - total / 2, dy = X(347);
            for (int i = 0; i < St.BlocksPerSet; i++)
            {
                RectangleF dr = new RectangleF(dx + i * (dot + gap), dy, dot, dot);
                bool done = i < St.BlockIndex - 1 || (i == St.BlockIndex - 1 && ph != "focus");
                bool cur = i == St.BlockIndex - 1 && ph == "focus";
                Color dc = done ? p.Focus : (cur ? Theme.Blend(p.Track, p.Focus, 0.4) : p.Track);
                using (SolidBrush b = new SolidBrush(dc)) { g.FillEllipse(b, dr); }
                if (cur) using (Pen pen = new Pen(p.Focus, X(1.5f))) { g.DrawEllipse(pen, dr); }
            }
            AddTip(new RectangleF(dx - X(4), dy - X(4), total + X(8), dot + X(8)), string.Format(Inv, "Long break after block {0}", St.BlocksPerSet));
        }

        float by = 372, bh = 36;
        if (ph == "paused")
        {
            Btn("resume", "resume", "", R(40, by, 288, bh), "Resume", true, p.Focus, "Restart the cycle now");
        }
        else
        {
            bool inFocus = ph == "focus" || ph == "away";
            string text = inFocus ? "Take break now" : (ph == "intervals" ? "Restart timers" : "Start focus now");
            string action = inFocus ? "breaknow" : "focusnow";
            Color pc = inFocus ? p.Break : p.Focus;
            Btn("primary", action, "", R(40, by, 144, bh), text, true, pc, null);
            if (St.CanExtend)
                Btn("extend", "extend", "", R(192, by, 64, bh), "+5 min", false, pc, inFocus ? "Add 5 minutes to this block" : "Add 5 minutes to this break");
            Btn("pause", "ui:pausemenu", "", R(264, by, 64, bh), "Pause", false, pc, "Pause all reminders");
        }
        Txt("Leaving the desk? Win+L counts as a break", fTiny, p.TextFaint, R(24, 412, 320, 14), C);
    }

    // ---------------------------------------------------- today cards
    void Bar(RectangleF r, double frac, Color c)
    {
        Gfx.Fill(g, p.Track, r, r.Height / 2);
        frac = Math.Max(0, Math.Min(1, frac));
        if (frac > 0) Gfx.Fill(g, frac >= 1 ? p.Break : c, new RectangleF(r.X, r.Y, Math.Max(r.Height, (float)(r.Width * frac)), r.Height), r.Height / 2);
    }

    void DrawGlass(RectangleF r, bool full, bool hover)
    {
        PointF[] pts = {
            new PointF(r.Left, r.Top), new PointF(r.Right, r.Top),
            new PointF(r.Right - r.Width * 0.18f, r.Bottom), new PointF(r.Left + r.Width * 0.18f, r.Bottom) };
        Color c = full ? (hover ? Theme.Blend(p.Water, Color.White, 0.25) : p.Water)
                       : (hover ? Theme.Blend(p.Track, p.Water, 0.4) : p.Track);
        using (SolidBrush b = new SolidBrush(c)) { g.FillPolygon(b, pts); }
    }

    void DrawToday()
    {
        float x0 = 364, w = 592, cy = 96, ch = 100;
        Section("TODAY", x0, 74);
        Txt(St.DateText, fSmall, p.TextDim, R(x0, 72, w, 18), RT);
        float cw = (w - 24) / 3f;

        // Focus
        RectangleF c1 = R(x0, cy, cw, ch);
        Gfx.Fill(g, p.Surface, c1, X(12));
        Txt("Focus", fSmall, p.TextDim, R(x0 + 16, cy + 10, cw - 32, 18), L);
        Txt(Dur(St.TodayFocusMin), fValue, p.Text, R(x0 + 16, cy + 28, cw - 32, 34), L);
        double gf = St.FocusGoalMin > 0 ? St.TodayFocusMin / St.FocusGoalMin : 0;
        Bar(R(x0 + 16, cy + 68, cw - 32, 6), gf, p.Focus);
        if (gf >= 1) Txt("Daily goal reached", fTinyBold, p.Break, R(x0 + 16, cy + 79, cw - 32, 15), L);
        else Txt(string.Format(Inv, "{0:0}% of {1} goal", gf * 100, Dur(St.FocusGoalMin)), fTiny, p.TextFaint, R(x0 + 16, cy + 79, cw - 32, 15), L);
        AddTip(c1, string.Format(Inv, "{0} of focus today, goal {1}", Dur(St.TodayFocusMin), Dur(St.FocusGoalMin)));

        // Blocks
        float x2 = x0 + cw + 12;
        RectangleF c2 = R(x2, cy, cw, ch);
        Gfx.Fill(g, p.Surface, c2, X(12));
        Txt("Blocks", fSmall, p.TextDim, R(x2 + 16, cy + 10, cw - 32, 18), L);
        Txt(St.TodayBlocks.ToString(Inv), fValue, p.Text, R(x2 + 16, cy + 28, cw - 32, 34), L);
        int target = Math.Max(1, (int)Math.Ceiling(St.FocusGoalMin / Math.Max(1, St.FocusMinutesPerBlock)));
        if (target > 12) target = 12;
        float dstep = target > 1 ? Math.Min(15f, (cw - 42) / (target - 1)) : 15f;
        for (int i = 0; i < target; i++)
        {
            RectangleF dr = R(x2 + 16 + i * dstep, cy + 66, 10, 10);
            using (SolidBrush b = new SolidBrush(i < St.TodayBlocks ? p.Focus : p.Track)) { g.FillEllipse(b, dr); }
        }
        string cap = St.TodayBlocks >= target ? "Enough blocks for your goal"
                   : string.Format(Inv, "{0} more for your goal", target - St.TodayBlocks);
        Txt(cap, St.TodayBlocks >= target ? fTinyBold : fTiny, St.TodayBlocks >= target ? p.Break : p.TextFaint, R(x2 + 16, cy + 79, cw - 32, 15), L);
        AddTip(c2, string.Format(Inv, "Completed focus blocks today ({0} min each)", St.FocusMinutesPerBlock));

        // Water
        float x3 = x0 + 2 * (cw + 12);
        RectangleF c3 = R(x3, cy, cw, ch);
        Gfx.Fill(g, p.Surface, c3, X(12));
        Txt("Water", fSmall, p.TextDim, R(x3 + 16, cy + 10, cw - 32, 18), L);
        Txt(string.Format(Inv, "{0} / {1}", St.Water, St.WaterGoal), fValue, p.Text, R(x3 + 16, cy + 28, cw - 60, 34), L);
        RectangleF plus = R(x3 + cw - 16 - 30, cy + 12, 30, 30);
        bool phov = HoverId == "waterplus";
        using (SolidBrush b = new SolidBrush(phov ? Theme.Blend(p.Water, Color.White, 0.18) : p.Water)) { g.FillEllipse(b, plus); }
        Gfx.Plus(g, Color.White, plus, X(2.2f), true);
        AddHit(plus, "waterplus", "water", "1");
        AddTip(plus, "Drank a glass (+1)");

        int n = Math.Min(Math.Max(St.WaterGoal, 1), 20);
        float avail = cw - 32, gw = Math.Min(11f, (avail - (n - 1) * 3f) / n), gh = gw * 1.35f;
        for (int i = 0; i < n; i++)
        {
            RectangleF gr = R(x3 + 16 + i * (gw + 3), cy + 63, gw, gh);
            string id = "glass" + i.ToString(Inv);
            DrawGlass(gr, i < St.Water, HoverId == id);
            int set = (St.Water == i + 1) ? i : i + 1;
            RectangleF hit = new RectangleF(gr.X - X(1.5f), gr.Y - X(3), gr.Width + X(3), gr.Height + X(6));
            AddHit(hit, id, "waterset", set.ToString(Inv));
            AddTip(hit, string.Format(Inv, "Set today's water to {0} glass{1}", set, set == 1 ? "" : "es"));
        }
        double liters = St.Water * St.GlassMl / 1000.0, goalL = St.WaterGoal * St.GlassMl / 1000.0;
        if (St.Water >= St.WaterGoal) Txt("Water goal reached", fTinyBold, p.Break, R(x3 + 16, cy + 82, cw - 32, 14), L);
        else Txt(string.Format(Inv, "{0:0.##} of {1:0.##} L", liters, goalL), fTiny, p.TextFaint, R(x3 + 16, cy + 82, cw - 32, 14), L);
    }

    // ---------------------------------------------------- timeline
    static DateTime FloorHour(DateTime t) { return new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0); }
    static DateTime CeilHour(DateTime t) { DateTime f = FloorHour(t); return f == t ? f : f.AddHours(1); }

    Color SegColor(string kind)
    {
        switch (kind)
        {
            case "focus": return p.Focus;
            case "break": return p.Break;
            case "away": return Theme.Blend(p.Track, p.Away, 0.7);
            default: return Theme.Blend(p.Track, p.Paused, 0.5);
        }
    }

    static string KindName(string kind)
    {
        switch (kind)
        {
            case "focus": return "Focus";
            case "break": return "Break";
            case "away": return "Away";
            case "paused": return "Paused";
            case "off": return "Off hours";
            default: return kind;
        }
    }

    void DrawTimeline()
    {
        float x0 = 364, w = 592, y = 214;
        Section("TODAY'S TIMELINE", x0, y);
        float hx = X(x0) + Gfx.Measure(g, "TODAY'S TIMELINE", fSection).Width + X(12);
        Txt("Wasn't studying? Drag over that time", fTiny, p.TextFaint, new RectangleF(hx, X(y), X(200), X(16)), L);

        // legend, right to left
        string[] names = { "Paused", "Away", "Break", "Focus" };
        string[] kinds = { "paused", "away", "break", "focus" };
        float lx = X(x0 + w);
        for (int i = 0; i < names.Length; i++)
        {
            Size ts = Gfx.Measure(g, names[i], fTiny);
            lx -= ts.Width;
            Txt(names[i], fTiny, p.TextDim, new RectangleF(lx, X(y), ts.Width + X(2), X(16)), L);
            lx -= X(14);
            Gfx.Fill(g, SegColor(kinds[i]), new RectangleF(lx, X(y + 3), X(10), X(10)), X(2.5f));
            lx -= X(14);
        }

        RectangleF bar = R(x0, 244, w, 26);
        Gfx.Fill(g, p.Track, bar, X(6));

        DateTime dayStart = St.DayStart, dayEnd = St.DayStart.AddDays(1);
        DateTime first = DateTime.MaxValue;
        foreach (Segment sg in St.Segments)
            if ((sg.Kind == "focus" || sg.Kind == "break") && sg.Start < first) first = sg.Start;
        if (first == DateTime.MaxValue) first = now.AddHours(-1);
        DateTime rs = FloorHour(first.AddMinutes(-20));
        if (rs < dayStart) rs = dayStart;
        DateTime planEnd = now;
        bool planned = (St.Phase == "focus" || St.Phase == "break" || St.Phase == "longbreak") && St.PhaseEnd > now;
        if (planned) planEnd = St.PhaseEnd;
        DateTime re = CeilHour((planEnd > now.AddMinutes(40) ? planEnd : now.AddMinutes(40)));
        if ((re - rs).TotalHours < 8) re = rs.AddHours(8);
        if (re > dayEnd) re = dayEnd;
        if ((re - rs).TotalHours < 8) { rs = re.AddHours(-8); if (rs < dayStart) rs = dayStart; }
        double span = (re - rs).TotalSeconds;
        if (span <= 0) return;

        Func<DateTime, float> XAt = delegate(DateTime t) { return bar.X + (float)((t - rs).TotalSeconds / span) * bar.Width; };
        TimeBar = bar; BarStart = rs; BarEnd = re;
        AddHit(new RectangleF(bar.X, bar.Y - X(4), bar.Width, bar.Height + X(8)), "timebar", "ui:timebar", "");

        // Join back-to-back pieces of the same kind (a snoozed break, a restart of the app).
        List<Segment> segs = new List<Segment>();
        foreach (Segment sg in St.Segments)
        {
            DateTime e1 = sg.End;
            if (St.LiveClock && e1 == St.Now) e1 = now;    // the open segment runs until now
            Segment last = segs.Count > 0 ? segs[segs.Count - 1] : null;
            if (last != null && last.Kind == sg.Kind && last.Subject == (sg.Subject ?? "") && (sg.Start - last.End).TotalSeconds <= 90) { if (e1 > last.End) last.End = e1; }
            else segs.Add(new Segment(sg.Start, e1, sg.Kind, sg.Subject));
        }

        bool any = false;
        foreach (Segment sg in segs)
        {
            DateTime s0 = sg.Start, e0 = sg.End;
            if (e0 <= rs || s0 >= re) continue;
            if (s0 < rs) s0 = rs;
            if (e0 > re) e0 = re;
            float a = XAt(s0), b = XAt(e0);
            if (b - a < 1) b = a + 1;
            bool main = sg.Kind == "focus" || sg.Kind == "break";
            float hh = main ? bar.Height : bar.Height * 0.5f;
            RectangleF sr = new RectangleF(a + 0.5f, bar.Y + (bar.Height - hh) / 2, Math.Max(1, b - a - 1), hh);
            Gfx.Fill(g, SegColor(sg.Kind), sr, Math.Min(X(4), sr.Width / 2));
            string kn = KindName(sg.Kind);
            if (sg.Kind == "focus" && !string.IsNullOrEmpty(sg.Subject)) kn += " - " + sg.Subject;
            AddTip(new RectangleF(a, bar.Y, Math.Max(2, b - a), bar.Height), string.Format(Inv, "{0}  {1:HH:mm} - {2:HH:mm}  ({3})", kn, sg.Start, e0, Dur((e0 - sg.Start).TotalMinutes)));
            any = true;
        }

        if (planned)
        {
            DateTime pe = St.PhaseEnd > re ? re : St.PhaseEnd;
            float a = XAt(now), b = XAt(pe);
            if (b - a >= 1)
            {
                Color pc = Color.FromArgb(p.Dark ? 70 : 60, p.Kind(St.Phase));
                Gfx.Fill(g, pc, new RectangleF(a, bar.Y, b - a, bar.Height), Math.Min(X(4), (b - a) / 2));
                string what = St.Phase == "focus" ? "break" : "next focus block";
                AddTip(new RectangleF(a, bar.Y, b - a, bar.Height), string.Format(Inv, "Planned: {0} at {1:HH:mm}", what, St.PhaseEnd));
            }
        }

        foreach (DateTime t in St.WaterTimes)
        {
            if (t < rs || t > re) continue;
            float x = XAt(t);
            RectangleF dr = new RectangleF(x - X(3.5f), bar.Y - X(13), X(7), X(10));
            Gfx.Drop(g, p.Water, dr);
            AddTip(new RectangleF(dr.X - X(2), dr.Y - X(2), dr.Width + X(4), dr.Height + X(4)), string.Format(Inv, "Water at {0:HH:mm}", t));
        }

        // the picked span; its time label goes under the bar, where the hour labels it covers are left out
        RectangleF selLabel = RectangleF.Empty;
        string selText = null;
        if (SelFrom != DateTime.MinValue && SelTo != DateTime.MinValue && SelFrom != SelTo)
        {
            DateTime a0 = SelFrom < SelTo ? SelFrom : SelTo, b0 = SelFrom < SelTo ? SelTo : SelFrom;
            float a = XAt(a0), b = XAt(b0);
            RectangleF sel = new RectangleF(a, bar.Y - X(3), Math.Max(2, b - a), bar.Height + X(6));
            Gfx.Fill(g, Color.FromArgb(p.Dark ? 110 : 90, p.Nudge), sel, X(4));
            Gfx.Stroke(g, p.Nudge, sel, X(4), X(1.5f));
            selText = string.Format(Inv, "{0:HH:mm} - {1:HH:mm}", a0, b0);
            Size ls = Gfx.Measure(g, selText, fTinyBold);
            float slx = Math.Max(bar.X, Math.Min(bar.Right - ls.Width - X(10), (a + b) / 2 - ls.Width / 2 - X(5)));
            selLabel = new RectangleF(slx, bar.Bottom + X(4), ls.Width + X(10), X(16));
        }

        if (now >= rs && now <= re)
        {
            float nx = XAt(now);
            using (Pen np = new Pen(p.Text, X(2))) { g.DrawLine(np, nx, bar.Y - X(3), nx, bar.Bottom + X(3)); }
        }

        int step = (re - rs).TotalHours > 12 ? 2 : 1;
        for (DateTime t = rs; t <= re; t = t.AddHours(step))
        {
            float x = XAt(t);
            RectangleF lr = new RectangleF(x - X(14), bar.Bottom + X(5), X(28), X(14));
            if (lr.X < bar.X) lr.X = bar.X;
            if (lr.Right > bar.Right) lr.X = bar.Right - lr.Width;
            TextFormatFlags al = t == rs ? L : (t == re ? RT : C);
            Size hs = Gfx.Measure(g, "00", fTiny);
            float hlx = al == L ? lr.X : (al == RT ? lr.Right - hs.Width : x - hs.Width / 2f);
            if (selText != null && new RectangleF(hlx - X(3), lr.Y, hs.Width + X(6), lr.Height).IntersectsWith(selLabel)) continue;
            Txt(t.ToString("HH", Inv), fTiny, p.TextFaint, lr, al);
        }
        if (selText != null)
        {
            Gfx.Fill(g, p.Nudge, selLabel, X(4));
            Txt(selText, fTinyBold, Color.White, selLabel, C);
        }

        if (!any && !planned) Txt("Your day will appear here", fSmall, p.TextFaint, bar, C);
    }

    // ---------------------------------------------------- insights
    int CurrentStreak()
    {
        List<DayStat> h = St.History;
        int i = h.Count - 1, n = 0;
        if (i < 0) return 0;
        if (!h[i].Active) i--;
        while (i >= 0 && h[i].Active) { n++; i--; }
        return n;
    }

    int BestStreak()
    {
        int best = 0, cur = 0;
        foreach (DayStat d in St.History) { if (d.Active) { cur++; if (cur > best) best = cur; } else cur = 0; }
        return best;
    }

    void Tile(int i, float tw, string label, string value, string sub, string tip)
    {
        float x = 364 + i * (tw + 12);
        RectangleF r = R(x, 330, tw, 102);
        Gfx.Fill(g, p.Surface, r, X(12));
        Txt(label, fSmall, p.TextDim, R(x + 14, 342, tw - 28, 18), L);
        Txt(value, fValue2, p.Text, R(x + 14, 364, tw - 28, 30), L);
        Txt(sub, fTiny, p.TextFaint, R(x + 14, 402, tw - 28, 16), L);
        if (!string.IsNullOrEmpty(tip)) AddTip(r, tip);
    }

    void DrawInsights()
    {
        float x0 = 364, w = 592;
        if (!string.IsNullOrEmpty(St.UpNext))
        {
            Txt("UP NEXT", fSection, p.TextFaint, R(x0, 294, 70, 18), L);
            Txt(St.UpNext, fSmall, p.TextDim, R(x0 + 66, 294, w - 66, 18), L);
        }
        List<DayStat> h = St.History;
        int n = h.Count, studyDays = 0;
        double week = 0, prev = 0, best = 0;
        DateTime bestDate = DateTime.MinValue;
        for (int i = 0; i < n; i++)
        {
            DayStat d = h[i];
            if (i >= n - 7) { week += d.FocusMin; if (d.FocusMin >= 1) studyDays++; }
            else if (i >= n - 14) prev += d.FocusMin;
            if (d.FocusMin > best) { best = d.FocusMin; bestDate = d.Date; }
        }
        double avg = studyDays > 0 ? week / studyDays : 0;
        int streak = CurrentStreak();
        float tw = (w - 36) / 4f;
        Tile(0, tw, "Streak", streak == 1 ? "1 day" : streak.ToString(Inv) + " days", "in a row with focus", "Days in a row with at least one focus block");
        DrawWeekTile(1, tw);
        Tile(2, tw, "7-day average", Dur(avg), studyDays.ToString(Inv) + (studyDays == 1 ? " study day" : " study days") + " of 7",
            "Average focus on the days you studied in the last 7 days\n(This week counts from Monday)");
        Tile(3, tw, "Best day", best > 0 ? Dur(best) : "-", best > 0 ? bestDate.ToString("ddd d MMM", Inv) : "no data yet", "Most focus in one day (last 16 weeks)");
    }

    // Monday to Sunday by study date, against the weekly goal.
    void DrawWeekTile(int i, float tw)
    {
        DateTime today = St.DayStart.Date;
        DateTime monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        double thisWeek = 0, lastWeek = 0;
        foreach (DayStat d in St.History)
        {
            DateTime dd = d.Date.Date;
            if (dd >= monday && dd <= today) thisWeek += d.FocusMin;
            else if (dd >= monday.AddDays(-7) && dd < monday) lastWeek += d.FocusMin;
        }
        double goal = Math.Max(1, St.WeeklyGoalMin);
        float x = 364 + i * (tw + 12);
        RectangleF r = R(x, 330, tw, 102);
        Gfx.Fill(g, p.Surface, r, X(12));
        Txt("This week", fSmall, p.TextDim, R(x + 14, 342, tw - 28, 18), L);
        Txt(Dur(thisWeek), fValue2, p.Text, R(x + 14, 362, tw - 28, 28), L);
        Bar(R(x + 14, 394, tw - 28, 5), thisWeek / goal, p.Focus);
        // the caption gets shorter when it doesn't fit (a long last-week total at a large text size)
        RectangleF capR = R(x + 14, 405, tw - 28, 16);
        string dot = " " + (char)0x00B7 + " ";
        string cap = "of " + Dur(goal) + dot + "last week " + Dur(lastWeek);
        if (Gfx.Measure(g, cap, fTiny).Width > capR.Width) cap = "of " + Dur(goal) + dot + "last wk " + Dur(lastWeek);
        if (Gfx.Measure(g, cap, fTiny).Width > capR.Width) cap = "last week " + Dur(lastWeek);
        Txt(cap, fTiny, p.TextFaint, capR, L);
        AddTip(r, string.Format(Inv, "Focus since Monday: {0} of your {1} weekly goal ({2:0}%). Last week: {3}", Dur(thisWeek), Dur(goal), 100 * thisWeek / goal, Dur(lastWeek)));
    }

    // ---------------------------------------------------- last 7 days chart
    // Subject colors: categorical slots 2-8 of the validated palette, in the order of the subject list
    // (so a subject keeps its color). Focus time without a subject keeps the focus blue (slot 1).
    static readonly Color[] SubjLight = { Hex(0xf47230), Hex(0x00b894), Hex(0xf2a600), Hex(0xee7fac), Hex(0x008a17), Hex(0x6a4ce2), Hex(0xec4647) };
    static readonly Color[] SubjDark = { Hex(0xe76624), Hex(0x00a888), Hex(0xd28e05), Hex(0xe24d8b), Hex(0x0aac23), Hex(0x9887ef), Hex(0xeb6263) };
    static Color Hex(int v) { return Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255); }

    public Color SubjectColor(string name)
    {
        if (string.IsNullOrEmpty(name)) return p.Focus;
        int i = St.Subjects == null ? -1 : Array.IndexOf(St.Subjects, name);
        if (i < 0 || i >= SubjLight.Length) return p.Away;   // removed subject or past the 7th: "other"
        return p.Dark ? SubjDark[i] : SubjLight[i];
    }

    // Focus minutes of a day split by subject, scaled so they add up to the day's focus total.
    // Order from the bottom: no subject, then the subject list order, then others.
    List<KeyValuePair<string, double>> Split(DayStat d)
    {
        List<KeyValuePair<string, double>> parts = new List<KeyValuePair<string, double>>();
        double total = 0;
        if (d.SubjectNames != null && d.SubjectMinutes != null)
            for (int i = 0; i < d.SubjectNames.Length && i < d.SubjectMinutes.Length; i++) total += Math.Max(0, d.SubjectMinutes[i]);
        bool anyNamed = false;
        if (d.SubjectNames != null) foreach (string n in d.SubjectNames) if (!string.IsNullOrEmpty(n)) anyNamed = true;
        if (total <= 0 || !anyNamed) { parts.Add(new KeyValuePair<string, double>("", d.FocusMin)); return parts; }
        double k = d.FocusMin / total;
        List<int> idx = new List<int>();
        for (int i = 0; i < d.SubjectNames.Length && i < d.SubjectMinutes.Length; i++) if (d.SubjectMinutes[i] > 0) idx.Add(i);
        idx.Sort(delegate(int a, int b) { return Rank(d.SubjectNames[a]).CompareTo(Rank(d.SubjectNames[b])); });
        foreach (int i in idx) parts.Add(new KeyValuePair<string, double>(d.SubjectNames[i] ?? "", d.SubjectMinutes[i] * k));
        return parts;
    }

    int Rank(string name)
    {
        if (string.IsNullOrEmpty(name)) return -1;
        int i = St.Subjects == null ? -1 : Array.IndexOf(St.Subjects, name);
        return i < 0 ? 1000 : i;
    }

    int DayStartMin { get { return (int)St.DayStart.TimeOfDay.TotalMinutes; } }

    static int ParseHm(string hhmm, int fallback)
    {
        string[] parts = (hhmm ?? "").Split(':');
        int h, m;
        if (parts.Length == 2 && int.TryParse(parts[0], NumberStyles.Integer, Inv, out h) && int.TryParse(parts[1], NumberStyles.Integer, Inv, out m)) return h * 60 + m;
        return fallback;
    }

    // Minutes after the start of the study day (so 01:00 is later than 23:00).
    int DayMinutes(DateTime t) { return (((int)t.TimeOfDay.TotalMinutes - DayStartMin) % 1440 + 1440) % 1440; }

    // On time = stopped no later than 30 minutes after the wind-down time.
    bool StoppedOnTime(DayStat d)
    {
        int wd = (ParseHm(St.BedtimeTime, 22 * 60 + 30) - DayStartMin + 1440) % 1440;
        return DayMinutes(d.StoppedAt) <= wd + 30;
    }

    string DayTip(DayStat d)
    {
        string s = string.Format(Inv, "{0:ddd d MMM}:  {1} focus, {2} block{3}, water {4}/{5}",
            d.Date, Dur(d.FocusMin), d.Blocks, d.Blocks == 1 ? "" : "s", d.Water, St.WaterGoal);
        List<KeyValuePair<string, double>> parts = Split(d);
        if (parts.Count > 1 || (parts.Count == 1 && parts[0].Key.Length > 0))
        {
            List<string> bits = new List<string>();
            for (int i = parts.Count - 1; i >= 0; i--)
                if (parts[i].Value >= 1) bits.Add((parts[i].Key.Length > 0 ? parts[i].Key : "no subject") + " " + Dur(parts[i].Value));
            if (bits.Count > 0) s += "\n" + string.Join(",  ", bits.ToArray());
        }
        if (d.StoppedAt != DateTime.MinValue)
            s += "\n" + (St.BedtimeOn ? string.Format(Inv, "stopped {0:HH:mm} (wind-down {1})", d.StoppedAt, St.BedtimeTime) : string.Format(Inv, "stopped {0:HH:mm}", d.StoppedAt));
        return s;
    }

    void Crescent(RectangleF r, Color c)
    {
        using (SolidBrush b = new SolidBrush(c)) { g.FillEllipse(b, r); }
        using (SolidBrush cut = new SolidBrush(p.Surface)) { g.FillEllipse(cut, r.X + r.Width * 0.38f, r.Y - r.Height * 0.18f, r.Width, r.Height); }
    }

    void DrawWeek()
    {
        RectangleF card = R(24, 452, 456, 212);
        Gfx.Fill(g, p.Surface, card, X(14));
        Section("LAST 7 DAYS", 40, 464);

        List<DayStat> days = new List<DayStat>();
        int n = St.History.Count;
        for (int i = Math.Max(0, n - 7); i < n; i++) days.Add(St.History[i]);
        while (days.Count < 7) days.Insert(0, new DayStat(days.Count > 0 ? days[0].Date.AddDays(-1) : St.DayStart.Date.AddDays(-6 + days.Count), 0, 0, 0));

        // Legend (top right): subjects of these 7 days, most time first, at most 3 + "+N".
        Dictionary<string, double> totals = new Dictionary<string, double>();
        foreach (DayStat d in days)
            foreach (KeyValuePair<string, double> kv in Split(d))
            {
                double v;
                totals.TryGetValue(kv.Key, out v);
                totals[kv.Key] = v + kv.Value;
            }
        List<string> named = new List<string>();
        foreach (KeyValuePair<string, double> kv in totals) if (kv.Key.Length > 0 && kv.Value >= 1) named.Add(kv.Key);
        named.Sort(delegate(string a, string b) { return totals[b].CompareTo(totals[a]); });
        float legendLeft = X(24 + 456 - 16);
        if (named.Count > 0)
        {
            double none;
            bool hasNone = totals.TryGetValue("", out none) && none >= 1;
            int room = hasNone ? 2 : 3;
            List<string> shown = new List<string>();
            for (int i = 0; i < named.Count && i < room; i++) shown.Add(named[i]);
            if (hasNone) shown.Add("");
            float lx = legendLeft;
            if (named.Count > room)
            {
                string more = "+" + (named.Count - room).ToString(Inv);
                Size ms = Gfx.Measure(g, more, fTiny);
                lx -= ms.Width;
                Txt(more, fTiny, p.TextFaint, new RectangleF(lx, X(464), ms.Width + X(2), X(16)), L);
                List<string> rest = new List<string>();
                for (int i = room; i < named.Count; i++) rest.Add(named[i] + " " + Dur(totals[named[i]]));
                AddTip(new RectangleF(lx, X(462), ms.Width, X(20)), string.Join(",  ", rest.ToArray()));
                lx -= X(10);
            }
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                string label = shown[i].Length > 0 ? shown[i] : "no subject";
                if (label.Length > 14) label = label.Substring(0, 13) + ".";
                Size ts = Gfx.Measure(g, label, fTiny);
                lx -= ts.Width;
                Txt(label, fTiny, p.TextDim, new RectangleF(lx, X(464), ts.Width + X(2), X(16)), L);
                lx -= X(14);
                Gfx.Fill(g, SubjectColor(shown[i]), new RectangleF(lx, X(467), X(10), X(10)), X(2.5f));
                lx -= X(12);
            }
            legendLeft = lx;
        }

        // Bedtime record summary next to the title, if it fits.
        int nights = 0, onTime = 0;
        for (int i = 0; i < 6; i++) if (days[i].StoppedAt != DateTime.MinValue) { nights++; if (StoppedOnTime(days[i])) onTime++; }
        if (St.BedtimeOn && nights > 0)
        {
            string sum = string.Format(Inv, "{0} of {1} on time", onTime, nights);
            float sx = X(40) + Gfx.Measure(g, "LAST 7 DAYS", fSection).Width + X(14);
            Size sz = Gfx.Measure(g, sum, fTiny);
            if (sx + X(12) + sz.Width + X(10) < legendLeft)
            {
                Crescent(new RectangleF(sx, X(467.5f), X(9), X(9)), p.TextFaint);
                Txt(sum, fTiny, p.TextFaint, new RectangleF(sx + X(12), X(464), sz.Width + X(2), X(16)), L);
                AddTip(new RectangleF(sx, X(462), sz.Width + X(12), X(20)), string.Format(Inv, "Nights you stopped by {0} (30 min after wind-down at {1})",
                    ShiftClock(St.BedtimeTime, 30), St.BedtimeTime));
            }
        }

        double max = Math.Max(St.FocusGoalMin * 1.25, 60);
        foreach (DayStat d in days) max = Math.Max(max, d.FocusMin * 1.18);
        RectangleF plot = R(72, 494, 392, 104);
        double stepMin = max > 720 ? 240 : 120;
        using (Pen gp = new Pen(p.Track, 1f))
        {
            for (double v = stepMin; v < max; v += stepMin)
            {
                float yy = plot.Bottom - (float)(v / max) * plot.Height;
                g.DrawLine(gp, plot.X, yy, plot.Right, yy);
                Txt(string.Format(Inv, "{0}h", (int)(v / 60)), fTiny, p.TextFaint, new RectangleF(X(34), yy - X(8), X(32), X(16)), RT);
            }
        }
        using (Pen bp = new Pen(p.Border, 1f)) { g.DrawLine(bp, plot.X, plot.Bottom, plot.Right, plot.Bottom); }

        // Goal line first, so the bars that reach it cover it; its label sits at the end of the line.
        float gy = plot.Bottom - (float)(St.FocusGoalMin / max) * plot.Height;
        using (Pen dp = new Pen(p.TextDim, X(1.2f))) { dp.DashStyle = DashStyle.Dash; g.DrawLine(dp, plot.X, gy, plot.Right, gy); }
        string gl = "goal " + Dur(St.FocusGoalMin);
        Size gs = Gfx.Measure(g, gl, fTiny);
        RectangleF glr = new RectangleF(plot.Right - gs.Width - X(4), gy - X(15), gs.Width + X(6), X(13));
        Gfx.Fill(g, p.Surface, glr, X(3));
        Txt(gl, fTiny, p.TextFaint, new RectangleF(glr.X + X(3), glr.Y, gs.Width + X(2), glr.Height), L);

        float slot = plot.Width / 7f;
        for (int i = 0; i < 7; i++)
        {
            DayStat d = days[i];
            bool today = i == 6;
            float bw = slot * 0.5f, bx = plot.X + i * slot + (slot - bw) / 2;
            float bh = (float)(d.FocusMin / max) * plot.Height;
            RectangleF slotRect = new RectangleF(plot.X + i * slot, plot.Y - X(16), slot, plot.Height + X(70));
            bool hover = slotRect.Contains(Mouse);
            if (bh > 0.5f)
            {
                using (GraphicsPath shape = Gfx.RoundRect(new RectangleF(bx, plot.Bottom - bh, bw, bh + X(8)), Math.Min(X(5), bw / 2)))
                {
                    g.SetClip(new RectangleF(plot.X, plot.Y - X(20), plot.Width, plot.Height + X(20)));
                    g.SetClip(shape, CombineMode.Intersect);
                    float y = plot.Bottom;
                    List<KeyValuePair<string, double>> parts = Split(d);
                    for (int k = 0; k < parts.Count; k++)
                    {
                        float h = (float)(parts[k].Value / max) * plot.Height;
                        if (h <= 0) continue;
                        Color bc = SubjectColor(parts[k].Key);
                        if (hover) bc = Theme.Blend(bc, p.Text, 0.15);
                        bool top = k == parts.Count - 1;
                        using (SolidBrush b = new SolidBrush(bc)) { g.FillRectangle(b, bx, y - h, bw, h + (k == 0 ? X(8) : 0)); }
                        y -= h;
                        if (!top && h > X(2)) using (Pen sp = new Pen(p.Surface, X(2))) { g.DrawLine(sp, bx, y, bx + bw, y); }
                    }
                    g.ResetClip();
                }
                string vt = string.Format(Inv, "{0:0.#}h", d.FocusMin / 60);
                RectangleF vr = new RectangleF(bx - X(12), plot.Bottom - bh - X(16), bw + X(24), X(14));
                Size vs = Gfx.Measure(g, vt, fTiny);
                Gfx.Fill(g, p.Surface, new RectangleF(vr.X + (vr.Width - vs.Width) / 2 - X(3), vr.Y, vs.Width + X(6), vr.Height), X(3));
                Txt(vt, fTiny, p.TextDim, vr, C);
            }
            Txt(today ? "Today" : d.Date.ToString("ddd", Inv), today ? fTinyBold : fTiny, today ? p.Text : p.TextDim,
                new RectangleF(plot.X + i * slot, plot.Bottom + X(6), slot, X(14)), C);
            if (d.Water > 0)
            {
                string wt = d.Water.ToString(Inv);
                Size ws = Gfx.Measure(g, wt, fTiny);
                float total = X(7) + X(3) + ws.Width, sx = plot.X + i * slot + (slot - total) / 2, sy = plot.Bottom + X(23);
                Gfx.Drop(g, p.Water, new RectangleF(sx, sy + X(1), X(7), X(10)));
                Txt(wt, fTiny, p.Water, new RectangleF(sx + X(10), sy, ws.Width + X(2), X(12)), L);
            }
            if (!today && d.StoppedAt != DateTime.MinValue)
            {
                string st = d.StoppedAt.ToString("HH:mm", Inv);
                Size ws = Gfx.Measure(g, st, fTiny);
                float total = X(9) + X(3) + ws.Width, sx = plot.X + i * slot + (slot - total) / 2, sy = plot.Bottom + X(39);
                Color mc = !St.BedtimeOn ? p.TextFaint : (StoppedOnTime(d) ? p.Break : p.Nudge);
                Crescent(new RectangleF(sx, sy + X(1.5f), X(9), X(9)), mc);
                Txt(st, fTiny, p.TextDim, new RectangleF(sx + X(12), sy, ws.Width + X(2), X(12)), L);
            }
            AddTip(slotRect, DayTip(d));
        }
    }

    static string ShiftClock(string hhmm, int delta)
    {
        int t = ((ParseHm(hhmm, 22 * 60 + 30) + delta) % 1440 + 1440) % 1440;
        return string.Format(Inv, "{0:00}:{1:00}", t / 60, t % 60);
    }

    // ---------------------------------------------------- courses page: month table, day detail, every day
    // Course = subject. Time comes from the focus pieces of the timeline (St.Sessions).
    public DateTime CourseMonth = DateTime.MinValue;   // first day of the month shown (MinValue: this month)
    public DateTime CourseDay = DateTime.MinValue;     // day in the detail card (MinValue: today, or the month's last study day)

    sealed class Piece { public DateTime Day, Start, End; public string Subject; public double Min; }

    sealed class CourseRow
    {
        public string Name = "";
        public bool Listed;
        public double Min, BestMin;
        public int Days, Pieces;
        public double[] PerDay;
        public int[] PiecesPerDay;
        public DateTime Last = DateTime.MinValue, BestDay = DateTime.MinValue;
    }

    static readonly string ND = ((char)0x2013).ToString();      // en dash
    static readonly string MidDot = " " + (char)0x00B7 + " ";

    DateTime TodayDate { get { return St == null ? DateTime.Today : St.DayStart.Date; } }
    DateTime ThisMonth { get { DateTime t = TodayDate; return new DateTime(t.Year, t.Month, 1); } }

    static string CourseName(string n) { return string.IsNullOrEmpty(n) ? "No subject" : n; }
    static string Plural(int n, string word) { return n.ToString(Inv) + " " + word + (n == 1 ? "" : "s"); }

    DateTime FirstMonth()
    {
        DateTime first = ThisMonth;
        if (St != null && St.Sessions != null)
            foreach (StudySession s in St.Sessions)
            {
                DateTime m = new DateTime(s.Day.Year, s.Day.Month, 1);
                if (m < first) first = m;
            }
        return first;
    }

    DateTime ShownMonth()
    {
        DateTime m = CourseMonth == DateTime.MinValue ? ThisMonth : CourseMonth;
        if (m > ThisMonth) m = ThisMonth;
        DateTime f = FirstMonth();
        if (m < f) m = f;
        return m;
    }

    public void StepMonth(int dir)
    {
        DateTime m = dir == 0 ? ThisMonth : ShownMonth().AddMonths(dir);
        if (m > ThisMonth) m = ThisMonth;
        DateTime f = FirstMonth();
        if (m < f) m = f;
        CourseMonth = m;
        CourseDay = DateTime.MinValue;
    }

    public void PickDay(DateTime d)
    {
        d = d.Date;
        if (d > TodayDate) d = TodayDate;
        DateTime f = FirstMonth();
        if (d < f) d = f;
        CourseDay = d;
        CourseMonth = new DateTime(d.Year, d.Month, 1);
    }

    public void StepDay(int dir)
    {
        if (St == null) return;
        DateTime month = ShownMonth();
        PickDay(ShownDay(month, MonthPieces(month)).AddDays(dir));
    }

    DateTime SessEnd(StudySession s) { return (St.LiveClock && s.End == St.Now) ? DateTime.Now : s.End; }

    // The month's focus pieces in time order; back-to-back pieces of one course (a restart, a block
    // boundary) are joined into one session. Minutes are those of the pieces, not of the gaps.
    List<Piece> MonthPieces(DateTime month)
    {
        DateTime end = month.AddMonths(1);
        List<Piece> list = new List<Piece>();
        if (St.Sessions != null)
            foreach (StudySession s in St.Sessions)
            {
                if (s.Day < month || s.Day >= end) continue;
                DateTime e = SessEnd(s);
                if (e <= s.Start) continue;
                Piece pc = new Piece();
                pc.Day = s.Day; pc.Start = s.Start; pc.End = e; pc.Subject = s.Subject ?? ""; pc.Min = (e - s.Start).TotalMinutes;
                list.Add(pc);
            }
        list.Sort(delegate(Piece a, Piece b) { return a.Start.CompareTo(b.Start); });
        List<Piece> merged = new List<Piece>();
        foreach (Piece pc in list)
        {
            Piece last = merged.Count > 0 ? merged[merged.Count - 1] : null;
            if (last != null && last.Day == pc.Day && last.Subject == pc.Subject && (pc.Start - last.End).TotalSeconds <= 90)
            {
                if (pc.End > last.End) last.End = pc.End;
                last.Min += pc.Min;
            }
            else merged.Add(pc);
        }
        merged.RemoveAll(delegate(Piece pc) { return pc.Min < 1; });   // a block that has only just started
        return merged;
    }

    DateTime ShownDay(DateTime month, List<Piece> pieces)
    {
        DateTime end = month.AddMonths(1);
        if (CourseDay != DateTime.MinValue && CourseDay >= month && CourseDay < end && CourseDay <= TodayDate) return CourseDay;
        if (month == ThisMonth) return TodayDate;
        DateTime last = DateTime.MinValue;
        foreach (Piece pc in pieces) if (pc.Day > last) last = pc.Day;
        return last != DateTime.MinValue ? last : end.AddDays(-1);
    }

    static CourseRow RowFor(Dictionary<string, CourseRow> map, List<CourseRow> rows, string name, int nd)
    {
        CourseRow r;
        if (map.TryGetValue(name, out r)) return r;
        r = new CourseRow();
        r.Name = name; r.PerDay = new double[nd]; r.PiecesPerDay = new int[nd];
        map[name] = r;
        rows.Add(r);
        return r;
    }

    // One row per course: your subject list (also those with no time), then other names that have time.
    // Most time first; courses without time this month last, in the order of your list.
    List<CourseRow> BuildRows(DateTime month, List<Piece> pieces, out double total, out double[] dayTotals)
    {
        int nd = DateTime.DaysInMonth(month.Year, month.Month);
        DateTime end = month.AddMonths(1);
        Dictionary<string, CourseRow> map = new Dictionary<string, CourseRow>();
        List<CourseRow> rows = new List<CourseRow>();
        if (St.Subjects != null) foreach (string s in St.Subjects) if (!string.IsNullOrEmpty(s)) RowFor(map, rows, s, nd).Listed = true;
        total = 0;
        dayTotals = new double[nd];
        foreach (Piece pc in pieces)
        {
            int i = (pc.Day - month).Days;
            if (i < 0 || i >= nd) continue;
            CourseRow r = RowFor(map, rows, pc.Subject, nd);
            r.Min += pc.Min; r.PerDay[i] += pc.Min; r.PiecesPerDay[i]++; r.Pieces++;
            total += pc.Min; dayTotals[i] += pc.Min;
        }
        if (St.Sessions != null)
            foreach (StudySession s in St.Sessions)
            {
                CourseRow r;
                if (s.Day < end && s.Day > DateTime.MinValue && map.TryGetValue(s.Subject ?? "", out r) && s.Day > r.Last && (SessEnd(s) - s.Start).TotalMinutes >= 1) r.Last = s.Day;
            }
        foreach (CourseRow r in rows)
            for (int i = 0; i < nd; i++)
            {
                if (r.PerDay[i] >= 1) r.Days++;
                if (r.PerDay[i] > r.BestMin) { r.BestMin = r.PerDay[i]; r.BestDay = month.AddDays(i); }
            }
        List<CourseRow> withTime = new List<CourseRow>(), without = new List<CourseRow>();
        foreach (CourseRow r in rows)
        {
            if (r.Min >= 0.5) withTime.Add(r);
            else if (r.Listed) without.Add(r);
        }
        withTime.Sort(delegate(CourseRow a, CourseRow b) { return b.Min.CompareTo(a.Min); });
        withTime.AddRange(without);
        return withTime;
    }

    string LastText(CourseRow r, bool current, out bool stale)
    {
        stale = false;
        if (r.Last == DateTime.MinValue) { stale = true; return "never"; }
        int d = (TodayDate - r.Last).Days;
        if (!current) return r.Last.ToString("d MMM", Inv);
        stale = d >= 7;
        if (d <= 0) return "today";
        if (d == 1) return "yesterday";
        return d.ToString(Inv) + "d ago";
    }

    void NavArrow(RectangleF r, string id, string action, string arg, bool right, bool enabled, string tip)
    {
        bool hov = enabled && HoverId == id;
        Gfx.Fill(g, hov ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2, r, X(7));
        Color c = enabled ? p.TextDim : Theme.Blend(p.Surface2, p.TextFaint, 0.45);
        float w = X(4), cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        float dx = right ? -w / 2 : w / 2;
        using (Pen pen = new Pen(c, X(1.6f)))
        {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, new PointF[] { new PointF(cx + dx, cy - w), new PointF(cx - dx, cy), new PointF(cx + dx, cy + w) });
        }
        if (enabled) { AddHit(r, id, action, arg); AddTip(r, tip); }
    }

    static Color OnColor(Color c)
    {
        double l = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        return l > 0.62 ? Color.FromArgb(26, 26, 32) : Color.White;
    }

    void DrawCourses()
    {
        DateTime month = ShownMonth();
        int nd = DateTime.DaysInMonth(month.Year, month.Month);
        List<Piece> pieces = MonthPieces(month);
        double total;
        double[] dayTotals;
        List<CourseRow> rows = BuildRows(month, pieces, out total, out dayTotals);
        DateTime day = ShownDay(month, pieces);
        bool current = month == ThisMonth;
        int elapsed = current ? TodayDate.Day : nd;
        int studyDays = 0;
        foreach (double v in dayTotals) if (v >= 1) studyDays++;

        // month switcher and the month in one line
        NavArrow(R(24, 64, 30, 30), "cprev", "ui:cmonth", "-1", false, month > FirstMonth(), "Previous month");
        string ml = month.ToString("MMMM yyyy", Inv);
        Size mls = Gfx.Measure(g, ml, fValue2);
        Txt(ml, fValue2, p.Text, new RectangleF(X(64), X(62), mls.Width + X(4), X(34)), L);
        float ax = X(64) + mls.Width + X(12);
        NavArrow(new RectangleF(ax, X(64), X(30), X(30)), "cnext", "ui:cmonth", "1", true, !current, "Next month");
        if (!current)
        {
            string tm = "This month";
            Size ts = Gfx.Measure(g, tm, fSmall);
            RectangleF tr = new RectangleF(ax + X(40), X(66), ts.Width + X(22), X(26));
            Gfx.Fill(g, HoverId == "cthis" ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2, tr, tr.Height / 2);
            Txt(tm, fSmall, p.TextDim, tr, C);
            AddHit(tr, "cthis", "ui:cmonth", "0");
        }
        string sum = total >= 1
            ? Dur(total) + " of focus" + MidDot + "studied on " + studyDays.ToString(Inv) + " of " + Plural(elapsed, "day")
              + (studyDays > 0 ? MidDot + Dur(total / studyDays) + " per study day" : "")
            : "No study time recorded in " + month.ToString("MMMM", Inv);
        Txt(sum, fSmall, p.TextDim, R(420, 64, 536, 30), RT);

        DrawCourseTable(month, rows, total, current);
        DrawCourseDay(day, pieces, rows);
        DrawCourseGrid(month, nd, rows, dayTotals, total, day);
    }

    void DrawCourseTable(DateTime month, List<CourseRow> rows, double total, bool current)
    {
        Gfx.Fill(g, p.Surface, R(24, 108, 560, 330), X(14));
        Section("COURSES IN " + month.ToString("MMMM", Inv).ToUpperInvariant(), 40, 120);
        float hy = 144;
        Txt("TIME", fTiny, p.TextFaint, R(156, hy, 120, 14), L);
        Txt("SHARE", fTiny, p.TextFaint, R(346, hy, 48, 14), RT);
        Txt("DAYS", fTiny, p.TextFaint, R(398, hy, 40, 14), RT);
        Txt("PER DAY", fTiny, p.TextFaint, R(442, hy, 62, 14), RT);
        Txt("LAST", fTiny, p.TextFaint, R(508, hy, 62, 14), RT);
        AddTip(R(398, hy - 2, 40, 18), "Days you studied it this month");
        AddTip(R(442, hy - 2, 62, 18), "Average on the days you studied it");
        AddTip(R(508, hy - 2, 62, 18), "When you last studied it");

        if (rows.Count == 0)
        {
            Txt("No courses yet: add them in Settings (gear),", fSmall, p.TextFaint, R(40, 220, 528, 20), C);
            Txt("then pick one in the header before you study.", fSmall, p.TextFaint, R(40, 240, 528, 20), C);
            return;
        }
        double max = 1;
        foreach (CourseRow r in rows) max = Math.Max(max, r.Min);
        int cap = 8, shown = rows.Count > cap ? cap - 1 : rows.Count;
        float y = 162;
        for (int i = 0; i < shown; i++) { DrawCourseRow(rows[i], y, max, total, month, current); y += 30; }
        if (rows.Count > shown)
        {
            List<string> rest = new List<string>();
            for (int i = shown; i < rows.Count; i++) rest.Add(CourseName(rows[i].Name) + " " + (rows[i].Min >= 1 ? Dur(rows[i].Min) : "-"));
            string more = "+" + (rows.Count - shown).ToString(Inv) + " more";
            Txt(more, fSmall, p.TextDim, R(56, y, 200, 30), L);
            AddTip(R(56, y, 120, 30), string.Join("\n", rest.ToArray()));
        }

        // The courses that need time: none this month, or (this month) none for a week or more.
        List<string> warn = new List<string>();
        foreach (CourseRow r in rows)
        {
            if (!r.Listed) continue;
            if (r.Min < 1) warn.Add(r.Name + (current ? " (none this month)" : " (none)"));
            else if (current && (TodayDate - r.Last).Days >= 7) warn.Add(r.Name + " (" + (TodayDate - r.Last).Days.ToString(Inv) + " days)");
        }
        string wt;
        if (warn.Count > 0) wt = "Needs time: " + string.Join(", ", warn.ToArray());
        else wt = current ? "Every course got time in the last 7 days" : "Every course got time this month";
        RectangleF wr = R(40, 410, 528, 18);
        if (warn.Count > 0) Gfx.Fill(g, p.Nudge, new RectangleF(wr.X, wr.Y + X(5), X(8), X(8)), X(4));
        Txt(wt, fTiny, warn.Count > 0 ? p.Nudge : p.TextFaint, warn.Count > 0 ? new RectangleF(wr.X + X(14), wr.Y, wr.Width - X(14), wr.Height) : wr, L);
        if (warn.Count > 0) AddTip(wr, "Not studied this month" + (current ? ", or not for 7+ days" : "") + ":\n" + string.Join("\n", warn.ToArray()));
    }

    void DrawCourseRow(CourseRow r, float y, double max, double total, DateTime month, bool current)
    {
        RectangleF rowR = R(32, y, 544, 30);
        if (rowR.Contains(Mouse)) Gfx.Fill(g, p.Surface2, rowR, X(7));
        Color col = SubjectColor(r.Name);
        bool none = r.Min < 1;
        using (SolidBrush b = new SolidBrush(none ? Theme.Blend(p.Surface, col, 0.45) : col)) { g.FillEllipse(b, X(42), X(y + 11), X(8), X(8)); }
        Txt(CourseName(r.Name), fLabel, none ? p.TextDim : p.Text, R(56, y, 96, 30), L);
        if (none) Txt("not studied", fSmall, p.Nudge, R(156, y, 120, 30), L);
        else
        {
            Gfx.Fill(g, p.Track, R(156, y + 12, 120, 6), X(3));
            Gfx.Fill(g, col, R(156, y + 12, Math.Max(6f, 120f * (float)(r.Min / max)), 6), X(3));
        }
        Txt(none ? "-" : Dur(r.Min), fButton, none ? p.TextFaint : p.Text, R(280, y, 62, 30), RT);
        Txt(total >= 1 && !none ? string.Format(Inv, "{0:0}%", 100 * r.Min / total) : "-", fSmall, p.TextDim, R(346, y, 48, 30), RT);
        Txt(r.Days.ToString(Inv), fSmall, none ? p.TextFaint : p.TextDim, R(398, y, 40, 30), RT);
        Txt(r.Days > 0 ? Dur(r.Min / r.Days) : "-", fSmall, none ? p.TextFaint : p.TextDim, R(442, y, 62, 30), RT);
        bool stale;
        string last = LastText(r, current, out stale);
        Txt(last, fSmall, stale ? p.Nudge : p.TextDim, R(508, y, 62, 30), RT);
        // click: the same menu as the subject pills in Settings (use, rename, merge; a past name can be merged or added)
        if (r.Name.Length > 0) AddHit(rowR, "crow:" + r.Name, r.Listed ? "ui:subjectchip" : "ui:oldsubject", r.Name);

        string tip;
        if (none) tip = string.Format(Inv, "{0}: no time in {1:MMMM}", CourseName(r.Name), month);
        else
        {
            tip = string.Format(Inv, "{0} in {1:MMMM}: {2} on {3}, {4}", CourseName(r.Name), month, Dur(r.Min), Plural(r.Days, "day"), Plural(r.Pieces, "session"));
            if (r.Days > 0) tip += "\nAverage on those days: " + Dur(r.Min / r.Days);
            if (r.BestMin >= 1) tip += string.Format(Inv, "\nMost in one day: {0} on {1:ddd d MMM}", Dur(r.BestMin), r.BestDay);
        }
        if (r.Last != DateTime.MinValue) tip += string.Format(Inv, "\nLast studied: {0:ddd d MMM}", r.Last);
        if (r.Name.Length > 0) tip += r.Listed ? "\nClick to rename or merge it" : "\nNot in your course list: click to merge it into a course or add it";
        AddTip(rowR, tip);
    }

    void DrawCourseDay(DateTime day, List<Piece> pieces, List<CourseRow> rows)
    {
        float x0 = 600, w = 356, y0 = 108, h = 330;
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        DateTime today = TodayDate;
        string name = day == today ? "Today" : (day == today.AddDays(-1) ? "Yesterday" : day.ToString("dddd", Inv));
        Txt(name + ", " + day.ToString("d MMMM", Inv), fSetting, p.Text, R(x0 + 16, 114, w - 100, 30), L);
        string dk = "yyyy-MM-dd";
        NavArrow(R(x0 + w - 16 - 60, 116, 28, 26), "cdprev", "ui:cday", day.AddDays(-1).ToString(dk, Inv), false, day > FirstMonth(), "Previous day (Left arrow key)");
        NavArrow(R(x0 + w - 16 - 28, 116, 28, 26), "cdnext", "ui:cday", day.AddDays(1).ToString(dk, Inv), true, day < today, "Next day (Right arrow key)");

        List<Piece> list = new List<Piece>();
        foreach (Piece pc in pieces) if (pc.Day == day) list.Add(pc);
        Dictionary<string, double> per = new Dictionary<string, double>();
        List<string> names = new List<string>();
        double dt = 0;
        foreach (Piece pc in list)
        {
            if (!per.ContainsKey(pc.Subject)) { per[pc.Subject] = 0; names.Add(pc.Subject); }
            per[pc.Subject] += pc.Min;
            dt += pc.Min;
        }
        names.Sort(delegate(string a, string b) { return per[b].CompareTo(per[a]); });

        string sub = dt >= 1
            ? Dur(dt) + " of focus" + MidDot + Plural(list.Count, "session") + MidDot + list[0].Start.ToString("HH:mm", Inv) + " " + ND + " " + list[list.Count - 1].End.ToString("HH:mm", Inv)
            : "No study time recorded";
        Txt(sub, fSmall, p.TextDim, R(x0 + 16, 142, w - 32, 18), L);

        float y = 170, bottom = y0 + h - 30;
        for (int k = 0; k < names.Count; k++)
        {
            string n = names[k];
            Color col = SubjectColor(n);
            // session chips, laid out first to know the height
            List<RectangleF> chips = new List<RectangleF>();
            List<string> chipText = new List<string>();
            List<Piece> mine = new List<Piece>();
            float cxl = X(x0 + 30), cxr = X(x0 + w - 16), cx = cxl, line = 0;
            foreach (Piece pc in list)
            {
                if (pc.Subject != n) continue;
                string t = pc.Start.ToString("HH:mm", Inv) + " " + ND + " " + pc.End.ToString("HH:mm", Inv) + "   " + Dur(pc.Min);
                float tw = Gfx.Measure(g, t, fTiny).Width + X(14);
                if (cx + tw > cxr && cx > cxl) { cx = cxl; line++; }
                chips.Add(new RectangleF(cx, X(y + 32 + line * 21), tw, X(17)));
                chipText.Add(t);
                mine.Add(pc);
                cx += tw + X(6);
            }
            float need = 32 + (line + 1) * 21 + 8;
            if (y + need > bottom)
            {
                List<string> rest = new List<string>();
                for (int j = k; j < names.Count; j++) rest.Add(CourseName(names[j]) + " " + Dur(per[names[j]]));
                string more = "+" + (names.Count - k).ToString(Inv) + " more: " + string.Join(", ", rest.ToArray());
                Txt(more, fSmall, p.TextDim, R(x0 + 16, y, w - 32, 20), L);
                AddTip(R(x0 + 16, y, w - 32, 20), string.Join("\n", rest.ToArray()));
                y += 22;
                break;
            }
            using (SolidBrush b = new SolidBrush(col)) { g.FillEllipse(b, X(x0 + 16), X(y + 7), X(8), X(8)); }
            Txt(CourseName(n), fLabel, p.Text, R(x0 + 30, y, 180, 22), L);
            string right = Dur(per[n]);
            Size rs = Gfx.Measure(g, right, fButton);
            Txt(right, fButton, p.Text, R(x0 + w - 16 - 90, y, 90, 22), RT);
            Txt(string.Format(Inv, "{0:0}%", 100 * per[n] / Math.Max(1, dt)), fTiny, p.TextFaint,
                new RectangleF(X(x0 + w - 16) - rs.Width - X(46), X(y), X(40), X(22)), RT);
            Gfx.Fill(g, p.Track, R(x0 + 30, y + 23, w - 46, 5), X(2.5f));
            Gfx.Fill(g, col, R(x0 + 30, y + 23, Math.Max(5f, (w - 46) * (float)(per[n] / Math.Max(1, dt))), 5), X(2.5f));
            for (int j = 0; j < chips.Count; j++)
            {
                RectangleF cr = chips[j];
                bool hov = cr.Contains(Mouse);
                Gfx.Fill(g, hov ? Theme.Blend(p.Surface2, p.Text, 0.08) : p.Surface2, cr, X(5));
                Txt(chipText[j], fTiny, p.TextDim, cr, C);
                AddTip(cr, string.Format(Inv, "{0}: {1:HH:mm} - {2:HH:mm}, {3} of focus", CourseName(n), mine[j].Start, mine[j].End, Dur(mine[j].Min)));
            }
            AddTip(R(x0 + 16, y, w - 32, 30), string.Format(Inv, "{0} on {1:ddd d MMM}: {2} ({3})", CourseName(n), day, Dur(per[n]), Plural(mine.Count, "session")));
            y += need;
        }
        if (dt < 1)
        {
            Txt(day == today ? "Nothing yet today. Pick a course in the header" : "Click a day below to see another one.", fSmall, p.TextFaint, R(x0 + 16, 220, w - 32, 20), C);
            if (day == today) Txt("and the focus time goes to it.", fSmall, p.TextFaint, R(x0 + 16, 240, w - 32, 20), C);
        }

        // Your courses that got no time this day.
        List<string> missing = new List<string>();
        foreach (CourseRow r in rows) if (r.Listed && !per.ContainsKey(r.Name)) missing.Add(r.Name);
        if (missing.Count > 0 && dt >= 1)
        {
            string mt = "Not studied: " + string.Join(", ", missing.ToArray());
            Txt(mt, fTiny, p.TextFaint, R(x0 + 16, y0 + h - 28, w - 32, 18), L);
            AddTip(R(x0 + 16, y0 + h - 28, w - 32, 18), "Courses with no time on " + day.ToString("ddd d MMM", Inv) + ":\n" + string.Join("\n", missing.ToArray()));
        }
    }

    void DrawCourseGrid(DateTime month, int nd, List<CourseRow> rows, double[] dayTotals, double total, DateTime sel)
    {
        float x0 = 24, y0 = 454, w = 932, h = 262;
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        Section("EVERY DAY  " + MidDot.Trim() + "  HOURS PER COURSE", 40, 466);
        Txt("Click a day to see its sessions", fTiny, p.TextFaint, R(600, 466, 340, 16), RT);

        List<CourseRow> gr = new List<CourseRow>(rows);
        if (gr.Count > 7)
        {
            CourseRow other = new CourseRow();
            other.Name = "Other"; other.PerDay = new double[nd]; other.PiecesPerDay = new int[nd];
            for (int j = 6; j < gr.Count; j++)
            {
                other.Min += gr[j].Min;
                for (int i = 0; i < nd; i++) { other.PerDay[i] += gr[j].PerDay[i]; other.PiecesPerDay[i] += gr[j].PiecesPerDay[i]; }
            }
            gr.RemoveRange(6, gr.Count - 6);
            gr.Add(other);
        }

        float lx = 40, gx = 150, tw = 62;
        float gw = (x0 + w - 16 - tw - 6) - gx;
        float cw = gw / nd;
        float hy = 484, ry = 518, rh = 22;
        float totalY = ry + gr.Count * rh + 6;
        DateTime today = TodayDate;

        // day headers (and the column you can click)
        for (int i = 0; i < nd; i++)
        {
            DateTime d = month.AddDays(i);
            bool future = d > today, isToday = d == today;
            RectangleF col = R(gx + i * cw, hy, cw, totalY + rh - hy);
            if (!future && col.Contains(Mouse) && d != sel) Gfx.Fill(g, p.Surface2, col, X(5));
            string wd = d.ToString("ddd", Inv).Substring(0, 2);
            if (Gfx.Measure(g, wd, fTiny).Width > X(cw)) wd = wd.Substring(0, 1);
            bool weekend = d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday;
            Txt(wd, fTiny, weekend ? Theme.Blend(p.TextFaint, p.Surface, 0.35) : p.TextFaint, R(gx + i * cw, hy, cw, 14), C);
            Txt(d.Day.ToString(Inv), isToday ? fTinyBold : fTiny, future ? Theme.Blend(p.TextFaint, p.Surface, 0.4) : (isToday ? p.Focus : p.TextDim), R(gx + i * cw, hy + 14, cw, 16), C);
            if (!future)
            {
                AddHit(col, "cd" + i.ToString(Inv), "ui:cday", d.ToString("yyyy-MM-dd", Inv));
                AddTip(R(gx + i * cw, hy, cw, 30), DayBreakdown(d, i, gr, dayTotals[i]));
            }
        }
        Txt("TOTAL", fTiny, p.TextFaint, R(x0 + w - 16 - tw, hy + 14, tw, 16), RT);

        for (int j = 0; j < gr.Count; j++)
        {
            CourseRow r = gr[j];
            float y = ry + j * rh;
            Color col = SubjectColor(r.Name);
            using (SolidBrush b = new SolidBrush(col)) { g.FillEllipse(b, X(lx), X(y + 7), X(7), X(7)); }
            Txt(CourseName(r.Name), fSmall, r.Min >= 1 ? p.Text : p.TextDim, R(lx + 12, y, gx - lx - 16, rh), L);
            for (int i = 0; i < nd; i++)
            {
                DateTime d = month.AddDays(i);
                if (d > today) continue;
                RectangleF cell = R(gx + i * cw + 1.5f, y + 1, cw - 3, rh - 2);
                double m = r.PerDay[i];
                if (m < 1)
                {
                    Gfx.Fill(g, Theme.Blend(p.Surface, p.Track, 0.6), cell, X(3));
                    continue;
                }
                Color c = Theme.Blend(p.Track, col, 0.35 + 0.65 * Math.Min(1, m / 120));
                Gfx.Fill(g, c, cell, X(3));
                string t = (m / 60).ToString("0.0", Inv);
                if (m >= 6 && Gfx.Measure(g, t, fTiny).Width <= cell.Width - X(1)) Txt(t, fTiny, OnColor(c), cell, C);
                AddTip(cell, string.Format(Inv, "{0}, {1:ddd d MMM}: {2} ({3})", CourseName(r.Name), d, Dur(m), Plural(r.PiecesPerDay[i], "session")));
            }
            Txt(r.Min >= 1 ? Dur(r.Min) : "-", fSmall, r.Min >= 1 ? p.Text : p.TextFaint, R(x0 + w - 16 - tw, y, tw, rh), RT);
        }

        // total row
        using (Pen bp = new Pen(p.Border, 1f)) { g.DrawLine(bp, X(lx), X(totalY - 3), X(x0 + w - 16), X(totalY - 3)); }
        Txt("Total", fTinyBold, p.TextDim, R(lx + 12, totalY, gx - lx - 16, rh), L);
        for (int i = 0; i < nd; i++)
        {
            if (month.AddDays(i) > today || dayTotals[i] < 1) continue;
            string t = (dayTotals[i] / 60).ToString("0.0", Inv);
            RectangleF tr = R(gx + i * cw, totalY, cw, rh);
            if (Gfx.Measure(g, t, fTiny).Width <= tr.Width) Txt(t, fTinyBold, p.TextDim, tr, C);
        }
        Txt(total >= 1 ? Dur(total) : "-", fButton, p.Text, R(x0 + w - 16 - tw - 10, totalY, tw + 10, rh), RT);

        // the day shown above
        if (sel >= month && sel < month.AddDays(nd))
        {
            int i = (sel - month).Days;
            Gfx.Stroke(g, p.Focus, R(gx + i * cw, hy - 2, cw, totalY + rh - hy + 2), X(5), X(1.5f));
        }
    }

    string DayBreakdown(DateTime d, int i, List<CourseRow> rows, double dayTotal)
    {
        if (dayTotal < 1) return d.ToString("ddd d MMM", Inv) + ": no study time";
        List<string> bits = new List<string>();
        foreach (CourseRow r in rows) if (r.PerDay[i] >= 1) bits.Add(CourseName(r.Name) + " " + Dur(r.PerDay[i]));
        return d.ToString("ddd d MMM", Inv) + ": " + Dur(dayTotal) + "\n" + string.Join("\n", bits.ToArray());
    }

    // ---------------------------------------------------- note strip
    void DrawNoteStrip()
    {
        RectangleF strip = R(24, 676, 932, 40);
        Gfx.Fill(g, p.Surface, strip, X(12));
        Txt("Next time, start with:", fSmall, p.TextDim, R(40, 676, 160, 40), L);
        RectangleF box = R(196, 682, 744, 28);
        Gfx.Fill(g, p.Surface2, box, X(7));
        if (HoverId == "notebox") Gfx.Stroke(g, p.Border, box, X(7), 1f);
        NoteBox = box;
        AddHit(box, "notebox", "ui:focus", "note");
        if (PreviewText)
        {
            bool empty = string.IsNullOrEmpty(St.NoteText);
            Txt(empty ? "One line about where to continue (shown in the first focus popup of your next study day)" : St.NoteText,
                fLabel, empty ? p.TextFaint : p.Text, new RectangleF(box.X + X(10), box.Y, box.Width - X(20), box.Height), L);
        }
    }

    // ---------------------------------------------------- 16-week heatmap
    int Level(double fm)
    {
        if (fm < 1) return 0;
        double f = St.FocusGoalMin > 0 ? fm / St.FocusGoalMin : 1;
        if (f < 0.34) return 1;
        if (f < 0.67) return 2;
        if (f < 1) return 3;
        return 4;
    }

    Color LevelColor(int level)
    {
        switch (level)
        {
            case 0: return p.Track;
            case 1: return Theme.Blend(p.Track, p.Focus, 0.32);
            case 2: return Theme.Blend(p.Track, p.Focus, 0.55);
            case 3: return Theme.Blend(p.Track, p.Focus, 0.78);
            default: return p.Focus;
        }
    }

    void SmallStat(float x, float y, string label, string value)
    {
        Txt(label, fTiny, p.TextFaint, R(x, y, 84, 14), L);
        Txt(value, fValue2, p.Text, R(x, y + 14, 84, 26), L);
    }

    static bool HasFirst(DateTime weekStart) { return weekStart.Day == 1 || weekStart.AddDays(6).Month != weekStart.Month; }

    void DrawHeatmap()
    {
        float cx0 = 500;
        RectangleF card = R(cx0, 452, 456, 204);
        Gfx.Fill(g, p.Surface, card, X(14));
        Section("LAST 16 WEEKS", cx0 + 16, 464);

        // legend: less [] [] [] [] [] more
        float lr = X(cx0 + 456 - 16);
        Size ms = Gfx.Measure(g, "more", fTiny);
        lr -= ms.Width;
        Txt("more", fTiny, p.TextFaint, new RectangleF(lr, X(464), ms.Width + X(2), X(16)), L);
        lr -= X(6);
        for (int lv = 4; lv >= 0; lv--)
        {
            lr -= X(10);
            Gfx.Fill(g, LevelColor(lv), new RectangleF(lr, X(467), X(10), X(10)), X(2));
            lr -= X(3);
        }
        Size ls = Gfx.Measure(g, "less", fTiny);
        lr -= X(3) + ls.Width;
        Txt("less", fTiny, p.TextFaint, new RectangleF(lr, X(464), ls.Width + X(2), X(16)), L);

        float cell = 15, step = 19, gx = cx0 + 16 + 28, gy = 502;
        DateTime today = St.DayStart.Date;
        int dow = ((int)today.DayOfWeek + 6) % 7; // Monday = 0
        DateTime firstMonday = today.AddDays(-dow - 7 * 15);
        Dictionary<DateTime, DayStat> map = new Dictionary<DateTime, DayStat>();
        foreach (DayStat d in St.History) map[d.Date.Date] = d;

        // Month names above the weeks that contain the 1st; the first column gets one only if there is room.
        int firstStart = -1;
        for (int c = 0; c < 16 && firstStart < 0; c++) if (HasFirst(firstMonday.AddDays(7 * c))) firstStart = c;
        int lastLabel = -10;
        for (int c = 0; c < 16; c++)
        {
            DateTime colStart = firstMonday.AddDays(7 * c);
            string mon = null;
            if (HasFirst(colStart)) mon = colStart.AddDays(6).ToString("MMM", Inv);
            else if (c == 0 && (firstStart < 0 || firstStart >= 3)) mon = colStart.ToString("MMM", Inv);
            if (mon != null && c - lastLabel >= 2) { Txt(mon, fTiny, p.TextFaint, R(gx + c * step, 484, 40, 14), L); lastLabel = c; }
            for (int r = 0; r < 7; r++)
            {
                DateTime d = colStart.AddDays(r);
                if (d > today) continue;
                DayStat ds;
                map.TryGetValue(d, out ds);
                double fm = ds == null ? 0 : ds.FocusMin;
                RectangleF cr = R(gx + c * step, gy + r * step, cell, cell);
                Gfx.Fill(g, LevelColor(Level(fm)), cr, X(3));
                if (d == today) Gfx.Stroke(g, p.Text, cr, X(3), X(1.5f));
                else if (cr.Contains(Mouse)) Gfx.Stroke(g, p.TextDim, cr, X(3), 1f);
                AddTip(cr, ds == null ? d.ToString("ddd d MMM", Inv) + ":  no focus" : DayTip(ds));
            }
        }
        string[] dn = { "Mon", "", "Wed", "", "Fri", "", "" };
        for (int r = 0; r < 7; r++)
            if (dn[r].Length > 0) Txt(dn[r], fTiny, p.TextFaint, R(cx0 + 16, gy + r * step, 26, cell), L);

        double total = 0; int studyDays = 0;
        foreach (DayStat d in St.History) { total += d.FocusMin; if (d.FocusMin >= 1) studyDays++; }
        float sx = gx + 16 * step + 12;
        SmallStat(sx, 500, "Total", string.Format(Inv, "{0:0}h", total / 60));
        SmallStat(sx, 548, "Study days", studyDays.ToString(Inv));
        SmallStat(sx, 596, "Best run", BestStreak().ToString(Inv) + "d");
    }

    // ---------------------------------------------------- settings page
    void RowLabel(float y, string title, string sub)
    {
        Txt(title, fSetting, p.Text, R(48, y + 1, 340, 20), L);
        Txt(sub, fTiny, p.TextFaint, R(48, y + 21, 340, 16), L);
    }

    float Pill(float x, float y, string id, string action, string arg, string text, bool active)
    {
        Size ts = Gfx.Measure(g, text, fButton);
        float w = ts.Width / S + 30;
        RectangleF r = R(x, y, w, 34);
        bool hov = HoverId == id;
        Color bg = active ? p.Focus : (hov ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2);
        Gfx.Fill(g, bg, r, r.Height / 2);
        Txt(text, fButton, active ? Color.White : p.Text, r, C);
        if (!active) AddHit(r, id, action, arg);
        return x + w + 8;
    }

    void StepBtn(RectangleF r, string id, string action, string arg, bool isPlus, bool enabled)
    {
        bool hov = enabled && HoverId == id;
        Gfx.Fill(g, hov ? Theme.Blend(p.Surface2, p.Text, 0.12) : p.Surface2, r, X(8));
        Gfx.Plus(g, enabled ? p.Text : p.TextFaint, r, X(2f), isPlus);
        if (enabled) AddHit(r, id, action, arg);
    }

    void Stepper(float x, float y, string id, string action, string argMinus, string argPlus, string value, bool canMinus, bool canPlus)
    {
        Stepper(x, y, id, action, argMinus, argPlus, value, canMinus, canPlus, 180);
    }

    float Stepper(float x, float y, string id, string action, string argMinus, string argPlus, string value, bool canMinus, bool canPlus, float boxW)
    {
        StepBtn(R(x, y, 34, 34), id + "-", action, argMinus, false, canMinus);
        RectangleF box = R(x + 40, y, boxW, 34);
        Gfx.Fill(g, p.Surface2, box, X(8));
        Txt(value, fButton, p.Text, box, C);
        StepBtn(R(x + 46 + boxW, y, 34, 34), id + "+", action, argPlus, true, canPlus);
        return x + 80 + boxW;
    }

    // The wind-down window (wind-down time to the start of the next study day) must be 30 min to 12 h.
    // Returns the shifted time, or null if that would leave the window.
    public static string ShiftBedtime(string hhmm, int delta, int dayStartMin)
    {
        int t = ((ParseHm(hhmm, 22 * 60 + 30) + delta) % 1440 + 1440) % 1440;
        int len = ((dayStartMin - t) % 1440 + 1440) % 1440;
        if (len == 0) len = 1440;
        if (len < 30 || len > 720) return null;
        return string.Format(Inv, "{0:00}:{1:00}", t / 60, t % 60);
    }

    // Exam dates as typed: 2026-12-18, 18.12.2026, 18/12/2026 or 18.12 (this year, or next year if it has passed).
    public static string ParseExamDate(string s, DateTime today)
    {
        s = (s ?? "").Trim().TrimEnd('.');
        if (s.Length == 0) return null;
        DateTime d;
        string[] full = { "yyyy-MM-dd", "yyyy-M-d", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy" };
        if (DateTime.TryParseExact(s, full, Inv, DateTimeStyles.None, out d)) return d.ToString("yyyy-MM-dd", Inv);
        string[] noYear = { "dd.MM", "d.M", "dd/MM", "d/M" };
        if (DateTime.TryParseExact(s, noYear, Inv, DateTimeStyles.None, out d))
        {
            try
            {
                d = new DateTime(today.Year, d.Month, d.Day);
                if (d < today.Date) d = d.AddYears(1);
                return d.ToString("yyyy-MM-dd", Inv);
            }
            catch (ArgumentOutOfRangeException) { return null; }
        }
        return null;
    }

    // Why a typed exam date (as ParseExamDate returned it) can't be added, or null if it is fine.
    public static string ExamDateProblem(string iso, DateTime today)
    {
        DateTime d;
        if (iso == null || !DateTime.TryParseExact(iso, "yyyy-MM-dd", Inv, DateTimeStyles.None, out d)) return "Not a date - try 18.12";
        if (d < today.Date) return "That date has passed - check the year";
        if (d > today.Date.AddYears(3)) return "That is years away - check the year";
        return null;
    }

    // A pill with a small x. Click the pill (if selectAction is set) or the x (removes it).
    // Returns the right edge, or -1 if it does not fit before maxRight.
    float ChipX(float x, float y, string id, string text, bool active, string selectAction, string selectArg, string removeAction, string removeArg, string removeTip, float maxRight)
    {
        Size ts = Gfx.Measure(g, text, fSmall);
        float w = ts.Width / S + 44;
        if (x + w > maxRight) return -1;
        RectangleF r = R(x, y, w, 30);
        bool hov = HoverId == id;
        Color bg = active ? p.Focus : (hov && selectAction != null ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2);
        Gfx.Fill(g, bg, r, r.Height / 2);
        Txt(text, fSmall, active ? Color.White : p.Text, R(x + 14, y, ts.Width / S + 2, 30), L);
        if (selectAction != null) { AddHit(r, id, selectAction, selectArg); }
        RectangleF xr = R(x + w - 26, y + 5, 20, 20);
        bool xh = HoverId == id + "x";
        if (xh) using (SolidBrush hb = new SolidBrush(active ? Theme.Blend(p.Focus, Color.White, 0.2) : Theme.Blend(p.Surface2, p.Text, 0.14))) { g.FillEllipse(hb, xr); }
        using (Pen pen = new Pen(active ? Color.White : p.TextDim, X(1.4f)))
        {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
            float m = X(6.5f);
            g.DrawLine(pen, xr.X + m, xr.Y + m, xr.Right - m, xr.Bottom - m);
            g.DrawLine(pen, xr.Right - m, xr.Y + m, xr.X + m, xr.Bottom - m);
        }
        AddHit(xr, id + "x", removeAction, removeArg);
        AddTip(xr, removeTip);
        return x + w + 8;
    }

    // A name that is only in the timeline: an outlined pill; clicking it offers to merge it.
    float OldChip(float x, float y, string id, string text, float maxRight)
    {
        Size ts = Gfx.Measure(g, text, fSmall);
        float w = ts.Width / S + 28;
        if (x + w > maxRight) return -1;
        RectangleF r = R(x, y, w, 30);
        if (HoverId == id) Gfx.Fill(g, Theme.Blend(p.Surface, p.Text, 0.07), r, r.Height / 2);
        Gfx.Stroke(g, p.Border, r, r.Height / 2, X(1.3f));
        Txt(text, fSmall, p.TextDim, R(x + 14, y, ts.Width / S + 2, 30), L);
        AddHit(r, id, "ui:oldsubject", text);
        AddTip(r, "\"" + text + "\" is only in your timeline (a typo or a removed subject).\nClick to merge it into one of your subjects.");
        return x + w + 8;
    }

    // Box where the window puts a TextBox; previews draw the placeholder.
    RectangleF InputBox(float x, float y, float w, string placeholder, string id)
    {
        RectangleF r = R(x, y, w, 34);
        Gfx.Fill(g, p.Surface2, r, X(8));
        if (HoverId == id) Gfx.Stroke(g, p.Border, r, X(8), 1f);
        AddHit(r, id, "ui:focus", id);
        if (PreviewText) Txt(placeholder, fLabel, p.TextFaint, new RectangleF(r.X + X(10), r.Y, r.Width - X(20), r.Height), L);
        return r;
    }

    float Link(float x, float y, string id, string action, string text)
    {
        Size ts = Gfx.Measure(g, text, fLabel);
        float w = ts.Width / S + 2;
        RectangleF r = R(x, y, w, 20);
        Txt(text, fLabel, p.Focus, r, L);
        if (HoverId == id) using (Pen pen = new Pen(p.Focus, 1f)) { g.DrawLine(pen, r.X, r.Bottom - 1, r.Right, r.Bottom - 1); }
        AddHit(r, id, action, "");
        return x + w;
    }

    void DrawSettings()
    {
        RectangleF card = R(24, 72, 932, 640);
        Gfx.Fill(g, p.Surface, card, X(14));
        Txt("Settings", fValue2, p.Text, R(48, 88, 300, 30), L);
        Txt("Changes are saved right away.", fSmall, p.TextFaint, R(160, 92, 400, 24), L);
        Btn("done", "ui:settings", "", R(956 - 24 - 96, 88, 96, 32), "Done", true, p.Focus, null);

        const float rowH = 60, cx = 420, maxRight = 932;
        float y = 134;
        RowLabel(y, "Cycle", "Focus length, break length, long breaks");
        float px = cx;
        for (int i = 0; i < St.PresetKeys.Length && i < St.PresetShorts.Length; i++)
            px = Pill(px, y + 3, "preset" + i.ToString(Inv), "preset", St.PresetKeys[i], St.PresetShorts[i], St.PresetKeys[i] == St.PresetKey);

        y += rowH;
        RowLabel(y, "Focus goals", "A day (Focus card, charts) and a week (This week tile)");
        int fg = (int)Math.Round(St.FocusGoalMin);
        float gx = Stepper(cx, y + 3, "fg", "focusgoal", (fg - 30).ToString(Inv), (fg + 30).ToString(Inv), Dur(fg) + " a day", fg > 30, fg < 900, 110);
        int wk = (int)Math.Round(St.WeeklyGoalMin);
        Stepper(gx + 20, y + 3, "wk", "weeklygoal", (wk - 60).ToString(Inv), (wk + 60).ToString(Inv), Dur(wk) + " a week", wk > 60, wk < 6000, 120);

        y += rowH;
        RowLabel(y, "Water goal", string.Format(Inv, "Glasses of {0} ml", St.GlassMl));
        Stepper(cx, y + 3, "wg", "watergoal", (St.WaterGoal - 1).ToString(Inv), (St.WaterGoal + 1).ToString(Inv),
            string.Format(Inv, "{0} glasses  ({1:0.##} L)", St.WaterGoal, St.WaterGoal * St.GlassMl / 1000.0), St.WaterGoal > 1, St.WaterGoal < 30);

        y += rowH;
        string bedSub = St.BedRepeatMin > 0
            ? string.Format(Inv, "Repeats every {0} min; no water reminders after it", St.BedRepeatMin)
            : "Once at this time; no water reminders after it";
        RowLabel(y, "Bedtime reminder", bedSub);
        float bx = Pill(cx, y + 3, "bedon", "bedtime", St.BedtimeTime, "On", St.BedtimeOn);
        bx = Pill(bx, y + 3, "bedoff", "bedtime", "off", "Off", !St.BedtimeOn);
        if (St.BedtimeOn)
        {
            string earlier = ShiftBedtime(St.BedtimeTime, -30, DayStartMin), later = ShiftBedtime(St.BedtimeTime, 30, DayStartMin);
            Stepper(bx + 16, y + 3, "bt", "bedtime", earlier ?? "", later ?? "", St.BedtimeTime, earlier != null, later != null);
        }

        y += rowH;
        RowLabel(y, "Away counts as a break after", "Screen locked (Win+L) or laptop asleep this long");
        Stepper(cx, y + 3, "aw", "away", (St.AwayBreakMin - 1).ToString(Inv), (St.AwayBreakMin + 1).ToString(Inv),
            St.AwayBreakMin.ToString(Inv) + " min", St.AwayBreakMin > 1, St.AwayBreakMin < 60);

        y += rowH;
        RowLabel(y, "Appearance", "Theme; floating timer (hidden while a video or game is fullscreen)");
        float tx = Pill(cx, y + 3, "th0", "theme", "auto", "Follow Windows", St.ThemeMode == "auto");
        tx = Pill(tx, y + 3, "th1", "theme", "dark", "Dark", St.ThemeMode == "dark");
        tx = Pill(tx, y + 3, "th2", "theme", "light", "Light", St.ThemeMode == "light");
        tx = Pill(tx + 16, y + 3, "mi0", "mini", "show", "Timer on", St.MiniShow);
        Pill(tx, y + 3, "mi1", "mini", "hide", "Timer off", !St.MiniShow);

        // Subjects: add box, then the subjects (click one for its menu: use, rename, merge, remove),
        // then names that are only in the timeline (a typo, a removed subject), which can be merged.
        y += rowH;
        RowLabel(y, "Subjects", "Click one to use, rename or merge it");
        string[] subs = St.Subjects ?? new string[0];
        string[] olds = St.OldSubjects ?? new string[0];
        if (subs.Length < 8 || RenameFrom != null) SubjectBox = InputBox(cx, y + 3, 170, RenameFrom != null ? "New name for " + RenameFrom : "Add a subject, Enter", "subject");
        else Txt("8 subjects (the most)", fSmall, p.TextFaint, R(cx, y + 3, 170, 34), L);
        float sx = cx + 182, sy = y + 5;
        int shownSubs = 0, total = subs.Length + olds.Length;
        for (int i = 0; i < total; i++)
        {
            bool old = i >= subs.Length;
            string name = old ? olds[i - subs.Length] : subs[i];
            string cid = (old ? "os" : "sp") + i.ToString(Inv);
            float nx = old ? OldChip(sx, sy, cid, name, maxRight)
                           : ChipX(sx, sy, cid, name, name == St.Subject, "ui:subjectchip", name, "subjectremove", name, "Remove " + name + " (its time stays in the stats)", maxRight);
            if (nx < 0 && sy < y + 30)
            {
                sx = cx; sy += 38;
                nx = old ? OldChip(sx, sy, cid, name, maxRight)
                         : ChipX(sx, sy, cid, name, name == St.Subject, "ui:subjectchip", name, "subjectremove", name, "Remove " + name + " (its time stays in the stats)", maxRight);
            }
            if (nx < 0) break;
            sx = nx; shownSubs++;
        }
        if (total == 0) Txt("None yet", fSmall, p.TextFaint, R(sx, y + 3, 200, 34), L);
        else if (shownSubs < total) Txt("+" + (total - shownSubs).ToString(Inv), fSmall, p.TextFaint, R(sx, sy, 40, 30), L);
        if (sy > y + 30) y += 38;

        // Exams: name, date, Add; upcoming exams on the line below.
        y += rowH;
        RowLabel(y, "Exams", "Countdown in the header; date like 18.12 or 2026-12-18");
        ExamNameBox = InputBox(cx, y + 3, 170, "Exam name", "examname");
        ExamDateBox = InputBox(cx + 178, y + 3, 110, "Date", "examdate");
        Btn("examadd", "ui:examadd", "", R(cx + 296, y + 3, 64, 34), "Add", false, p.Focus, "Add this exam");
        if (!string.IsNullOrEmpty(ExamHint)) Txt(ExamHint, fTiny, p.Nudge, R(cx + 370, y + 3, maxRight - cx - 370, 34), L);
        string[] en = St.ExamNames ?? new string[0];
        DateTime[] ed = St.ExamDates ?? new DateTime[0];
        if (en.Length > 0 && ed.Length == en.Length)
        {
            float ex = cx, ey = y + 44;
            int shown = 0;
            for (int i = 0; i < en.Length; i++)
            {
                string label = en[i] + "  " + ed[i].ToString("d MMM", Inv);
                string key = en[i] + "|" + ed[i].ToString("yyyy-MM-dd", Inv);
                float nx = ChipX(ex, ey, "ex" + i.ToString(Inv), label, false, null, null, "examremove", key, "Remove this exam", maxRight - 40);
                if (nx < 0) break;
                ex = nx; shown++;
            }
            if (shown < en.Length) Txt("+" + (en.Length - shown).ToString(Inv) + " more", fSmall, p.TextFaint, R(ex, ey, 80, 30), L);
            y += 40;
        }

        y += rowH + 4;
        float lx = Link(48, y, "lk0", "openstats", "Open stats in Excel (a copy)");
        Link(lx + 28, y, "lk1", "editconfig", "Edit config.json (advanced)");
    }

    // ---------------------------------------------------- tooltip
    void DrawTooltip(Size size)
    {
        Tip t = TipAt(Mouse);
        if (t == null || string.IsNullOrEmpty(t.Text)) return;
        Size ts = Gfx.Measure(g, t.Text, fSmall);
        float pad = X(9);
        float w = ts.Width + pad * 2 + X(2), h = ts.Height + X(12);
        float x = Mouse.X + X(14), y = Mouse.Y + X(18);
        if (x + w > size.Width - 4) x = Mouse.X - w - X(6);
        if (y + h > size.Height - 4) y = Mouse.Y - h - X(8);
        if (x < 4) x = 4;
        RectangleF r = new RectangleF(x, y, w, h);
        Color bg = p.Dark ? Color.FromArgb(246, 246, 249) : Color.FromArgb(36, 36, 42);
        Gfx.Fill(g, bg, r, X(6));
        bool multi = t.Text.IndexOf('\n') >= 0;
        Txt(t.Text, fSmall, p.Dark ? Color.FromArgb(24, 24, 28) : Color.White,
            multi ? new RectangleF(r.X + pad, r.Y + X(6), r.Width - pad * 2 + X(2), r.Height - X(6)) : r,
            multi ? TextFormatFlags.Left | TextFormatFlags.Top : C);
    }
}

public class Dashboard : Form
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

    public static Icon AppIcon;
    static Dashboard instance;
    readonly DashPainter painter = new DashPainter();
    readonly Timer clock = new Timer();
    readonly ContextMenuStrip pauseMenu = new ContextMenuStrip();
    readonly ContextMenuStrip subjectMenu = new ContextMenuStrip();
    readonly Font boxFont = new Font("Segoe UI", 10f);
    readonly TextBox noteBox, subjectBox, examNameBox, examDateBox;
    // The last full drawing is kept; mouse moves only copy it and draw the tooltip on top.
    BufferedGraphicsContext baseCtx, frameCtx;
    BufferedGraphics baseBuf, frameBuf;
    Size bufSize;
    bool dirty = true;
    Tip lastTip;
    readonly ContextMenuStrip timeMenu = new ContextMenuStrip();
    bool selecting;
    int downX;

    public static bool IsOpen { get { return instance != null && !instance.IsDisposed; } }
    public static void Open(DashState st) { OpenView(st, false); }
    public static void OpenSettings(DashState st) { OpenView(st, true); }
    public static void OpenCourses(DashState st) { OpenView(st, false, true); }

    static void OpenView(DashState st, bool settings) { OpenView(st, settings, false); }

    static void OpenView(DashState st, bool settings, bool courses)
    {
        if (!IsOpen)
        {
            instance = new Dashboard(st);
            instance.painter.SettingsView = settings;
            instance.painter.CoursesView = courses;
            instance.Show();
        }
        else
        {
            instance.painter.St = st;
            if (settings) { instance.painter.SettingsView = true; instance.painter.CoursesView = false; }
            if (courses)
            {
                instance.painter.SettingsView = false;
                instance.painter.CoursesView = true;
                instance.painter.CourseMonth = instance.painter.CourseDay = DateTime.MinValue;
            }
            if (instance.WindowState == FormWindowState.Minimized) instance.WindowState = FormWindowState.Normal;
            instance.ApplyTheme();
            instance.SyncTexts();
            instance.Redraw();
        }
        instance.Activate();
    }

    public static void Push(DashState st)
    {
        if (!IsOpen || st == null) return;
        instance.painter.St = st;
        instance.ApplyTheme();
        instance.SyncTexts();
        instance.Redraw();
    }

    // Puts the cursor in the "Next time, start with" box (bedtime popup button).
    public static void FocusNote()
    {
        if (!IsOpen) return;
        Dashboard d = instance;
        d.painter.SettingsView = false;
        d.painter.CoursesView = false;
        d.Redraw();
        d.Update();          // paints now, which places and shows the box
        d.noteBox.Focus();
        d.noteBox.SelectAll();
    }

    Dashboard(DashState st)
    {
        painter.St = st;
        painter.S = NativeHelpers.Scale();
        painter.SkipTooltip = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, false);
        // Without this, the second of two quick clicks is a double-click and OnMouseClick never sees it.
        SetStyle(ControlStyles.StandardDoubleClick, false);
        AutoScaleMode = AutoScaleMode.None;
        Text = DashPainter.AppName;
        if (AppIcon != null) Icon = AppIcon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size((int)Math.Round(DashPainter.W * painter.S), (int)Math.Round(DashPainter.H * painter.S));
        KeyPreview = true;
        KeyDown += OnKey;
        noteBox = MakeBox("One line about where to continue (shown in the first focus popup of your next study day)", 200);
        subjectBox = MakeBox("Add a subject, Enter", 30);
        examNameBox = MakeBox("Exam name", 40);
        examDateBox = MakeBox("Date", 12);
        noteBox.Leave += delegate { SaveNote(); };
        subjectBox.Leave += delegate { EndRename(); };   // a rename needs Enter; clicking away cancels it
        SyncTexts();
        clock.Interval = 1000;
        clock.Tick += delegate
        {
            if (WindowState == FormWindowState.Minimized || !Visible) return;   // nothing to see
            Redraw();
        };
        clock.Start();
        AddPause("30 minutes", "30");
        AddPause("1 hour", "60");
        AddPause("2 hours", "120");
        AddPause("Until I resume", "0");
        timeMenu.Closed += delegate { painter.SelFrom = painter.SelTo = DateTime.MinValue; Redraw(); };
    }

    // ---- "I wasn't studying": pick a span on today's timeline
    static CultureInfo Inv { get { return CultureInfo.InvariantCulture; } }

    DateTime Now() { return painter.St == null ? DateTime.Now : painter.St.Clock(); }

    DateTime TimeAt(int x)
    {
        RectangleF b = painter.TimeBar;
        double f = Math.Max(0, Math.Min(1, (x - b.X) / Math.Max(1f, b.Width)));
        DateTime t = painter.BarStart.AddSeconds((painter.BarEnd - painter.BarStart).TotalSeconds * f);
        DateTime now = Now();
        if (t > now) t = now;
        if (painter.St != null && t < painter.St.DayStart) t = painter.St.DayStart;
        return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0).AddMinutes(t.Second >= 30 ? 1 : 0);
    }

    double FocusIn(DateTime a, DateTime b)
    {
        double m = 0;
        DateTime now = Now();
        foreach (Segment sg in painter.St.Segments)
        {
            if (sg.Kind != "focus") continue;
            DateTime e0 = (painter.St.LiveClock && sg.End == painter.St.Now) ? now : sg.End;
            DateTime s = sg.Start > a ? sg.Start : a, e = e0 < b ? e0 : b;
            if (e > s) m += (e - s).TotalMinutes;
        }
        return m;
    }

    void AddRemoveItem(string text, DateTime a, DateTime b)
    {
        if (b > Now()) b = Now();
        double f = FocusIn(a, b);
        string label = text + (f >= 1 ? "  (removes " + DashState.Dur(f) + " of focus)" : "");
        ToolStripMenuItem item = new ToolStripMenuItem(label, null, delegate
        {
            Ui.Raise("removetime", a.ToString("s", Inv) + "|" + b.ToString("s", Inv));
        });
        item.MouseEnter += delegate { painter.SelFrom = a; painter.SelTo = b; Redraw(); };
        timeMenu.Items.Add(item);
    }

    // "I was studying": the part of the span that is not focus yet becomes focus.
    void AddStudyItem(string text, DateTime a, DateTime b)
    {
        if (b > Now()) b = Now();
        double add = (b - a).TotalMinutes - FocusIn(a, b);
        if (add < 1) return;
        ToolStripMenuItem item = new ToolStripMenuItem(text + "  (adds " + DashState.Dur(add) + " of focus)", null, delegate
        {
            Ui.Raise("addtime", a.ToString("s", Inv) + "|" + b.ToString("s", Inv));
        });
        item.MouseEnter += delegate { painter.SelFrom = a; painter.SelTo = b; Redraw(); };
        timeMenu.Items.Add(item);
    }

    // Today's segments with back-to-back pieces of the same kind joined (subject changes, restarts, snoozes).
    List<Segment> Parts()
    {
        List<Segment> list = new List<Segment>();
        DateTime now = Now();
        foreach (Segment sg in painter.St.Segments)
        {
            DateTime e0 = (painter.St.LiveClock && sg.End == painter.St.Now) ? now : sg.End;
            Segment last = list.Count > 0 ? list[list.Count - 1] : null;
            if (last != null && last.Kind == sg.Kind && (sg.Start - last.End).TotalSeconds <= 90 && sg.Start >= last.Start) { if (e0 > last.End) last.End = e0; }
            else list.Add(new Segment(sg.Start, e0, sg.Kind));
        }
        return list;
    }

    void ShowTimeMenu(DateTime a, DateTime b, bool dragged, Point at)
    {
        ClearMenu(timeMenu);
        DateTime now = Now();
        if (dragged)
        {
            if (a > b) { DateTime x = a; a = b; b = x; }
            if ((b - a).TotalMinutes < 1) return;
            painter.SelFrom = a; painter.SelTo = b;
            AddRemoveItem(string.Format(Inv, "I wasn't studying {0:HH:mm} - {1:HH:mm}", a, b), a, b);
            AddStudyItem(string.Format(Inv, "I was studying {0:HH:mm} - {1:HH:mm}", a, b), a, b);
        }
        else
        {
            List<Segment> parts = Parts();
            parts.Sort(delegate(Segment p1, Segment p2) { return p1.Start.CompareTo(p2.Start); });
            foreach (Segment sg in parts)
            {
                if (a < sg.Start.AddSeconds(-30) || a > sg.End.AddSeconds(30)) continue;
                if (sg.Kind == "focus")
                    AddRemoveItem(string.Format(Inv, "I wasn't studying in this part ({0:HH:mm} - {1:HH:mm})", sg.Start, sg.End), sg.Start, sg.End);
                else
                    AddStudyItem(string.Format(Inv, "I was studying in this part ({0:HH:mm} - {1:HH:mm}, {2})", sg.Start, sg.End, KindWord(sg.Kind)), sg.Start, sg.End);
                if (timeMenu.Items.Count > 0) { painter.SelFrom = sg.Start; painter.SelTo = sg.End; }
                break;
            }
            if ((now - a).TotalMinutes >= 1) AddRemoveItem(string.Format(Inv, "I wasn't studying from {0:HH:mm} until now", a), a, now);
        }
        if (timeMenu.Items.Count > 0) timeMenu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem tip = new ToolStripMenuItem(dragged ? "Cancel" : "Tip: drag over the bar to pick any span");
        tip.Enabled = dragged;
        timeMenu.Items.Add(tip);
        Redraw();
        timeMenu.Show(this, at);
    }

    static string KindWord(string kind)
    {
        switch (kind)
        {
            case "break": case "longbreak": return "break";
            case "away": return "away";
            case "paused": return "paused";
            case "off": return "off hours";
            default: return kind;
        }
    }

    TextBox MakeBox(string cue, int maxLength)
    {
        TextBox tb = new TextBox();
        tb.BorderStyle = BorderStyle.None;
        tb.Font = boxFont;
        tb.MaxLength = maxLength;
        tb.Visible = false;
        // Not in the Tab order: otherwise Windows puts the cursor in the first box each time the window
        // is activated, and Esc then only leaves the box instead of closing the window.
        tb.TabStop = false;
        tb.Tag = cue;
        tb.HandleCreated += delegate { SendMessage(tb.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, (string)tb.Tag); };
        Controls.Add(tb);
        return tb;
    }

    void SetCue(TextBox tb, string cue)
    {
        tb.Tag = cue;
        if (tb.IsHandleCreated) SendMessage(tb.Handle, 0x1501, (IntPtr)1, cue);
    }

    // ---- subject chips in Settings: use, rename, merge, remove
    string renameFrom;

    void StartRename(string name)
    {
        renameFrom = name;
        painter.RenameFrom = name;
        painter.SettingsView = true;
        Redraw();
        Update();            // paints now, which places and shows the box
        SetCue(subjectBox, "New name for " + name + ", Enter");
        subjectBox.Text = name;
        subjectBox.Focus();
        subjectBox.SelectAll();
    }

    void EndRename()
    {
        if (renameFrom == null) return;
        renameFrom = null;
        painter.RenameFrom = null;
        SetCue(subjectBox, "Add a subject, Enter");
        subjectBox.Text = "";
        Redraw();
    }

    void ShowSubjectChipMenu(Rectangle at, string name, bool old)
    {
        ClearMenu(subjectMenu);
        DashState st = painter.St;
        string[] subs = st.Subjects ?? new string[0];
        if (!old)
        {
            if (name != st.Subject) subjectMenu.Items.Add("Use for focus time now", null, delegate { Ui.Raise("subject", name); });
            // after the menu has closed, so the box keeps the cursor
            subjectMenu.Items.Add("Rename...", null, delegate { BeginInvoke((MethodInvoker)delegate { StartRename(name); }); });
        }
        ToolStripMenuItem merge = new ToolStripMenuItem(old ? "Merge into" : "Merge into another subject");
        foreach (string s in subs)
        {
            if (s == name) continue;
            string target = s;
            merge.DropDownItems.Add(target, null, delegate { Ui.Raise("subjectrename", name + "|" + target); });
        }
        if (merge.DropDownItems.Count > 0) subjectMenu.Items.Add(merge); else merge.Dispose();
        if (old)
        {
            if (subs.Length < 8) subjectMenu.Items.Add("Add it as a subject", null, delegate { Ui.Raise("subjectadd", name); });
            subjectMenu.Items.Add("Remove the name (its time becomes No subject)", null, delegate { Ui.Raise("subjectrename", name + "|"); });
        }
        else
        {
            subjectMenu.Items.Add(new ToolStripSeparator());
            subjectMenu.Items.Add("Remove " + name + " (its time stays)", null, delegate { Ui.Raise("subjectremove", name); });
        }
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    void Redraw() { dirty = true; Invalidate(); }

    void SyncTexts()
    {
        string note = painter.St == null ? "" : (painter.St.NoteText ?? "");
        if (!noteBox.Focused && noteBox.Text != note) noteBox.Text = note;
    }

    // Places the TextBoxes in the boxes the painter drew (and hides those of the other view).
    void SyncBoxes()
    {
        Place(noteBox, painter.NoteBox);
        Place(subjectBox, painter.SubjectBox);
        Place(examNameBox, painter.ExamNameBox);
        Place(examDateBox, painter.ExamDateBox);
    }

    void Place(TextBox tb, RectangleF box)
    {
        if (box.IsEmpty)
        {
            if (tb.Visible) { if (tb.Focused) ActiveControl = null; tb.Visible = false; }
            return;
        }
        int pad = (int)Math.Round(10 * painter.S);
        Rectangle r = new Rectangle((int)box.X + pad, (int)(box.Y + (box.Height - tb.Height) / 2), (int)box.Width - 2 * pad, tb.Height);
        if (tb.Bounds != r) tb.Bounds = r;
        if (!tb.Visible) tb.Visible = true;
    }

    void SaveNote()
    {
        if (painter.St == null) return;
        string text = noteBox.Text.Trim();
        if (text != (painter.St.NoteText ?? "").Trim()) Ui.Raise("note", text);
    }

    void Defocus()
    {
        if (ActiveControl is TextBox) ActiveControl = null;
    }

    void TryAddExam()
    {
        string name = examNameBox.Text.Trim().Replace('|', '/');
        DateTime today = painter.St == null ? DateTime.Today : painter.St.DayStart.Date;
        string date = DashPainter.ParseExamDate(examDateBox.Text, today);
        string problem = DashPainter.ExamDateProblem(date, today);
        if (name.Length == 0) { painter.ExamHint = "Type the exam name first"; examNameBox.Focus(); }
        else if (problem != null) { painter.ExamHint = problem; examDateBox.Focus(); examDateBox.SelectAll(); }
        else
        {
            painter.ExamHint = null;
            examNameBox.Text = ""; examDateBox.Text = "";
            Defocus();
            Ui.Raise("examadd", name + "|" + date);
        }
        Redraw();
    }

    void AddPause(string text, string arg) { pauseMenu.Items.Add(text, null, delegate { Ui.Raise("pause", arg); }); }

    void OnKey(object sender, KeyEventArgs e)
    {
        TextBox tb = ActiveControl as TextBox;
        if (tb != null)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true; e.SuppressKeyPress = true;   // no "ding"
                if (tb == noteBox) { SaveNote(); Defocus(); }
                else if (tb == subjectBox)
                {
                    string s = subjectBox.Text.Trim();
                    string from = renameFrom;
                    subjectBox.Text = "";
                    if (from != null)
                    {
                        EndRename();
                        Defocus();
                        if (s.Length > 0 && s != from) Ui.Raise("subjectrename", from + "|" + s);
                    }
                    else if (s.Length > 0) Ui.Raise("subjectadd", s);
                }
                else TryAddExam();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true; e.SuppressKeyPress = true;
                if (tb == noteBox) noteBox.Text = painter.St == null ? "" : (painter.St.NoteText ?? "");
                else tb.Text = "";
                if (tb == subjectBox) EndRename();
                Defocus();
            }
            return;
        }
        if (painter.CoursesView && !painter.SettingsView && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right))
        {
            e.Handled = true;
            painter.StepDay(e.KeyCode == Keys.Left ? -1 : 1);
            Redraw();
            return;
        }
        if (e.KeyCode != Keys.Escape) return;
        if (painter.SettingsView) { painter.SettingsView = false; painter.ExamHint = null; Redraw(); }
        else if (painter.CoursesView) { painter.CoursesView = false; Redraw(); }
        else Close();
    }

    void ApplyTheme()
    {
        Palette p = Theme.Current;
        BackColor = p.Back;
        foreach (TextBox tb in new TextBox[] { noteBox, subjectBox, examNameBox, examDateBox })
        {
            if (tb == null) continue;
            if (tb.BackColor != p.Surface2) tb.BackColor = p.Surface2;
            if (tb.ForeColor != p.Text) tb.ForeColor = p.Text;
        }
        if (IsHandleCreated) Dwm.DarkTitle(Handle, p.Dark);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyTheme(); }

    void FreeBuffers()
    {
        if (baseBuf != null) { baseBuf.Dispose(); baseBuf = null; }
        if (frameBuf != null) { frameBuf.Dispose(); frameBuf = null; }
        if (baseCtx != null) { baseCtx.Dispose(); baseCtx = null; }
        if (frameCtx != null) { frameCtx.Dispose(); frameCtx = null; }
    }

    void EnsureBuffers(Size size)
    {
        if (baseBuf != null && bufSize == size) return;
        FreeBuffers();
        bufSize = size;
        Rectangle all = new Rectangle(Point.Empty, size);
        baseCtx = new BufferedGraphicsContext();
        frameCtx = new BufferedGraphicsContext();
        baseCtx.MaximumBuffer = frameCtx.MaximumBuffer = new Size(size.Width + 1, size.Height + 1);
        using (Graphics tg = CreateGraphics())
        {
            baseBuf = baseCtx.Allocate(tg, all);
            frameBuf = frameCtx.Allocate(tg, all);
        }
        dirty = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Size size = ClientSize;
        if (size.Width <= 0 || size.Height <= 0) return;
        EnsureBuffers(size);
        if (dirty)
        {
            painter.Draw(baseBuf.Graphics, size);
            dirty = false;
            SyncBoxes();
        }
        baseBuf.Render(frameBuf.Graphics);
        painter.DrawTooltipOn(frameBuf.Graphics, size);
        frameBuf.Render(e.Graphics);
    }

    static bool SameTip(Tip a, Tip b)
    {
        if (a == null || b == null) return a == b;
        return a.Rect == b.Rect && a.Text == b.Text;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (selecting)
        {
            painter.SelTo = TimeAt(e.X);
            Redraw();
            return;
        }
        painter.Mouse = e.Location;
        Hit h = painter.HitAt(e.Location);
        Tip t = painter.TipAt(e.Location);
        string id = h == null ? null : h.Id;
        Cursor = h == null ? Cursors.Default : (h.Action == "ui:focus" ? Cursors.IBeam : (h.Action == "ui:timebar" ? Cursors.SizeWE : Cursors.Hand));
        bool changed = id != painter.HoverId || !SameTip(t, lastTip);
        bool hadTip = lastTip != null;
        painter.HoverId = id;
        lastTip = t;
        if (changed) Redraw();                 // hover highlight moved: draw everything again
        else if (t != null || hadTip) Invalidate();   // same item: only the tooltip follows the mouse
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        painter.Mouse = new Point(-10000, -10000);
        painter.HoverId = null;
        lastTip = null;
        Redraw();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Hit h = painter.HitAt(e.Location);
        if (h == null || h.Action != "ui:focus") Defocus();   // clicking elsewhere saves the note
        if (e.Button == MouseButtons.Left && h != null && h.Action == "ui:timebar" && !painter.SettingsView && painter.St != null)
        {
            selecting = true;
            downX = e.X;
            painter.SelFrom = painter.SelTo = TimeAt(e.X);
            lastTip = null;
            painter.Mouse = new Point(-10000, -10000);   // no tooltip while dragging (it would stay where the drag began)
            painter.HoverId = null;
            Redraw();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!selecting) return;
        selecting = false;
        bool dragged = Math.Abs(e.X - downX) >= 4;
        DateTime a = painter.SelFrom, b = TimeAt(e.X);
        painter.SelFrom = painter.SelTo = DateTime.MinValue;
        ShowTimeMenu(a, b, dragged, new Point(e.X, (int)painter.TimeBar.Bottom + 22));
    }

    TextBox BoxFor(string name)
    {
        switch (name)
        {
            case "note": return noteBox;
            case "subject": return subjectBox;
            case "examname": return examNameBox;
            case "examdate": return examDateBox;
            default: return null;
        }
    }

    static void ClearMenu(ContextMenuStrip m)
    {
        List<ToolStripItem> old = new List<ToolStripItem>();
        foreach (ToolStripItem i in m.Items) old.Add(i);
        m.Items.Clear();
        foreach (ToolStripItem i in old) i.Dispose();
    }

    void ShowSubjectMenu(Rectangle at)
    {
        ClearMenu(subjectMenu);
        DashState st = painter.St;
        foreach (string s in st.Subjects ?? new string[0])
        {
            string name = s;
            ToolStripMenuItem item = new ToolStripMenuItem(name, null, delegate { Ui.Raise("subject", name); });
            item.Checked = name == st.Subject;
            subjectMenu.Items.Add(item);
        }
        ToolStripMenuItem none = new ToolStripMenuItem("No subject", null, delegate { Ui.Raise("subject", ""); });
        none.Checked = string.IsNullOrEmpty(st.Subject);
        subjectMenu.Items.Add(none);
        subjectMenu.Items.Add(new ToolStripSeparator());
        subjectMenu.Items.Add("Edit subjects...", null, delegate { painter.SettingsView = true; painter.CoursesView = false; painter.HoverId = null; Redraw(); });
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        Hit h = painter.HitAt(e.Location);
        if (h == null) return;
        switch (h.Action)
        {
            case "ui:settings":
                Defocus();
                EndRename();
                painter.SettingsView = !painter.SettingsView; painter.HoverId = null; painter.ExamHint = null;
                if (painter.SettingsView) painter.CoursesView = false;
                Redraw();
                return;
            case "ui:courses":
                Defocus();
                EndRename();
                painter.CoursesView = !painter.CoursesView; painter.SettingsView = false; painter.HoverId = null;
                if (painter.CoursesView) painter.CourseMonth = painter.CourseDay = DateTime.MinValue;   // opens on today
                Redraw();
                return;
            case "ui:cmonth": painter.StepMonth(int.Parse(h.Arg, Inv)); Redraw(); return;
            case "ui:cday":
                painter.PickDay(DateTime.ParseExact(h.Arg, "yyyy-MM-dd", Inv));
                Redraw();
                return;
            case "ui:pausemenu": pauseMenu.Show(this, new Point(h.Rect.Left, h.Rect.Bottom + 2)); return;
            case "ui:subjectmenu": ShowSubjectMenu(h.Rect); return;
            case "ui:subjectchip": ShowSubjectChipMenu(h.Rect, h.Arg, false); return;
            case "ui:oldsubject": ShowSubjectChipMenu(h.Rect, h.Arg, true); return;
            case "ui:examadd": TryAddExam(); return;
            case "ui:timebar": return;   // handled on mouse up
            case "ui:focus":
                TextBox tb = BoxFor(h.Arg);
                if (tb != null && tb.Visible) tb.Focus();
                return;
        }
        Ui.Raise(h.Action, h.Arg);
        Redraw();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (noteBox.Focused || ActiveControl == noteBox) SaveNote();
        base.OnFormClosing(e);
    }

    // Switching to another window saves the note too (the box keeps the cursor, so Leave doesn't fire).
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (ActiveControl == noteBox) SaveNote();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        clock.Stop();
        clock.Dispose();
        ClearMenu(subjectMenu);
        subjectMenu.Dispose();
        ClearMenu(timeMenu);
        timeMenu.Dispose();
        pauseMenu.Dispose();
        FreeBuffers();
        painter.Dispose();
        if (instance == this) instance = null;
        base.OnFormClosed(e);
        boxFont.Dispose();
    }
}

// ============================================================ floating timer

public class MiniTimer : Form
{
    public static readonly Size LogicalSize = new Size(152, 48);
    static MiniTimer instance;
    DashState st;
    readonly float s;
    readonly Timer clock = new Timer();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    bool down, moved;
    Point downAt, startLoc;

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* NOACTIVATE */ | 0x00000080 /* TOOLWINDOW */ | 0x00000008 /* TOPMOST */;
            cp.ClassStyle |= 0x00020000; // drop shadow
            return cp;
        }
    }

    public static bool IsShown { get { return instance != null && !instance.IsDisposed && instance.Visible; } }
    // Turned on (it may be hidden for a moment while an app is fullscreen).
    public static bool IsOpen { get { return instance != null && !instance.IsDisposed; } }
    public static bool HideInFullscreen = true;
    static Font fLabel, fTime;
    static float fontScale = -1;
    readonly ToolStripMenuItem subjectItem = new ToolStripMenuItem("Subject");

    public static void ShowAt(DashState state, int x, int y)
    {
        if (instance == null || instance.IsDisposed) instance = new MiniTimer();
        instance.st = state;
        instance.Place(x, y);
        if (!instance.Visible) instance.Show();
        instance.Invalidate();
    }

    public static void HideTimer()
    {
        if (instance != null && !instance.IsDisposed) instance.Close();
        instance = null;
    }

    public static void Push(DashState state)
    {
        if (!IsOpen || state == null) return;
        instance.st = state;
        if (instance.Visible) instance.Invalidate();
    }

    // For tests and previews.
    public static Bitmap Render(DashState state, float scale)
    {
        Size size = new Size((int)Math.Round(LogicalSize.Width * scale), (int)Math.Round(LogicalSize.Height * scale));
        return Offscreen.Paint(size, delegate(Graphics g) { PaintTo(g, size, state, scale); });
    }

    MiniTimer()
    {
        s = NativeHelpers.Scale();
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = DashPainter.AppName + " timer";
        Size = new Size((int)Math.Round(LogicalSize.Width * s), (int)Math.Round(LogicalSize.Height * s));
        Opacity = 0.93;
        clock.Interval = 1000;
        clock.Tick += delegate
        {
            if (HideInFullscreen && NativeHelpers.FullscreenAppActive()) { if (Visible) Hide(); return; }
            if (!Visible) Show();
            Invalidate();
        };
        clock.Start();
        menu.Items.Add("Open dashboard", null, delegate { Later("opendash", ""); });
        menu.Items.Add("Take my break now", null, delegate { Later("breaknow", ""); });
        menu.Items.Add("Start a focus block now", null, delegate { Later("focusnow", ""); });
        menu.Items.Add("+5 min", null, delegate { Later("extend", ""); });
        menu.Items.Add(subjectItem);
        menu.Opening += delegate { BuildSubjectMenu(); };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Hide floating timer", null, delegate { Later("mini", "hide"); });
    }

    void BuildSubjectMenu()
    {
        List<ToolStripItem> old = new List<ToolStripItem>();
        foreach (ToolStripItem i in subjectItem.DropDownItems) old.Add(i);
        subjectItem.DropDownItems.Clear();
        foreach (ToolStripItem i in old) i.Dispose();
        string[] subs = st == null || st.Subjects == null ? new string[0] : st.Subjects;
        string cur = st == null ? "" : (st.Subject ?? "");
        foreach (string s in subs)
        {
            string name = s;
            ToolStripMenuItem item = new ToolStripMenuItem(name, null, delegate { Later("subject", name); });
            item.Checked = name == cur;
            subjectItem.DropDownItems.Add(item);
        }
        if (subs.Length > 0)
        {
            ToolStripMenuItem none = new ToolStripMenuItem("No subject", null, delegate { Later("subject", ""); });
            none.Checked = cur.Length == 0;
            subjectItem.DropDownItems.Add(none);
            subjectItem.DropDownItems.Add(new ToolStripSeparator());
        }
        subjectItem.DropDownItems.Add("Add or remove subjects...", null, delegate { Later("settings", ""); });
    }

    // Runs the action after the menu has closed (hiding the timer disposes the menu itself).
    void Later(string action, string arg)
    {
        if (IsDisposed) return;
        BeginInvoke((MethodInvoker)delegate { Ui.Raise(action, arg); });
    }

    // x = int.MinValue means "no saved position": bottom-right corner, where the popups appear.
    void Place(int x, int y)
    {
        bool ok = false;
        if (x != int.MinValue && y != int.MinValue)
        {
            Point center = new Point(x + Width / 2, y + Height / 2);
            foreach (Screen sc in Screen.AllScreens) if (sc.WorkingArea.Contains(center)) { ok = true; break; }
        }
        if (!ok)
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            x = wa.Right - Width - (int)(16 * s);
            y = wa.Bottom - Height - (int)(16 * s);
        }
        Location = new Point(x, y);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Dwm.Round(Handle); }
    protected override void OnPaint(PaintEventArgs e) { PaintTo(e.Graphics, ClientSize, st, s); }

    public static void PaintTo(Graphics g, Size size, DashState st, float s)
    {
        Palette p = Theme.Current;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(p.Surface);
        using (Pen bp = new Pen(p.Border)) { g.DrawRectangle(bp, 0, 0, size.Width - 1, size.Height - 1); }
        if (st == null) return;
        DateTime now = st.Clock();
        Color c = p.Kind(st.Phase);
        float d = 26 * s, th = 4 * s;
        RectangleF ring = new RectangleF(12 * s + th / 2, (size.Height - d) / 2f + th / 2, d - th, d - th);
        using (Pen tp = new Pen(p.Track, th)) { g.DrawEllipse(tp, ring); }
        double f = st.RemainingFraction(now);
        if (st.Phase == "away" || st.Phase == "off" || (st.Phase == "paused" && st.PhaseEnd <= st.PhaseStart)) f = 1;
        if (f > 0.001)
        {
            using (Pen ap = new Pen(c, th))
            {
                ap.StartCap = LineCap.Round; ap.EndCap = LineCap.Round;
                float sweep = (float)(360 * f);
                if (sweep >= 359.9f) g.DrawEllipse(ap, ring); else g.DrawArc(ap, ring, -90f, sweep);
            }
        }
        if (fontScale != s)
        {
            if (fLabel != null) fLabel.Dispose();
            if (fTime != null) fTime.Dispose();
            fLabel = new Font("Segoe UI Semibold", 7.5f * s * 96f / 72f, FontStyle.Regular, GraphicsUnit.Pixel);
            fTime = new Font("Segoe UI Semibold", 13.5f * s * 96f / 72f, FontStyle.Regular, GraphicsUnit.Pixel);
            fontScale = s;
        }
        int tx = (int)(12 * s + d + 10 * s), tw = (int)(size.Width - tx - 8 * s);
        TextFormatFlags fl0 = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | Gfx.Base;
        TextRenderer.DrawText(g, st.ShortLabel(), fLabel, new Rectangle(tx, (int)(6 * s), tw, (int)(14 * s)), c, fl0);
        TextRenderer.DrawText(g, st.TimeText(now), fTime, new Rectangle(tx, (int)(19 * s), tw, (int)(24 * s)), p.Text, fl0);
    }

    // 0.99, not 1.0: at 1.0 WinForms removes the layered style and adds it back on every hover.
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Opacity = 0.99; }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Opacity = 0.93; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        down = true; moved = false;
        downAt = Cursor.Position;
        startLoc = Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!down) return;
        Point cur = Cursor.Position;
        int dx = cur.X - downAt.X, dy = cur.Y - downAt.Y;
        if (!moved && Math.Abs(dx) + Math.Abs(dy) < 4) return;
        moved = true;
        Location = new Point(startLoc.X + dx, startLoc.Y + dy);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { NativeHelpers.Foreground(Handle); menu.Show(this, e.Location); return; }
        if (e.Button != MouseButtons.Left || !down) return;
        down = false;
        if (moved) Ui.Raise("minimoved", Location.X.ToString(CultureInfo.InvariantCulture) + "," + Location.Y.ToString(CultureInfo.InvariantCulture));
        else Ui.Raise("opendash", "");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        clock.Stop();
        clock.Dispose();
        menu.Dispose();
        if (instance == this) instance = null;
        base.OnFormClosed(e);
    }
}
