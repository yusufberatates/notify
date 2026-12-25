// The floating timer.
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
        if (App.Plus) subjectItem.Text = "Course";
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
            ToolStripMenuItem none = new ToolStripMenuItem(App.Plus ? "No course" : "No subject", null, delegate { Later("subject", ""); });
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
        // Plus: the course of the block, in its color
        string label = st.ShortLabel();
        Color lc = c;
        if (App.Plus && st.Phase == "focus" && !string.IsNullOrEmpty(st.Subject))
        {
            label = st.Subject + (st.BlocksPerSet > 0 ? "  " + st.BlockIndex.ToString(CultureInfo.InvariantCulture) + "/" + st.BlocksPerSet.ToString(CultureInfo.InvariantCulture) : "");
            lc = DashPainter.CourseColor(p, st.Subjects, st.Subject);
        }
        TextRenderer.DrawText(g, label, fLabel, new Rectangle(tx, (int)(6 * s), tw, (int)(14 * s)), lc, fl0 | TextFormatFlags.EndEllipsis);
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
