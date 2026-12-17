// Silent popups and the plain error window.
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
            int oldWidth = btn.Width;
            btn.Text = result;
            // a longer label pushes the buttons after it on its row to the right
            int grow = btn.Width - oldWidth;
            if (grow > 0)
                foreach (Control c in Controls)
                    if (c is QuietButton && c != btn && c.Top == btn.Top && c.Left > btn.Left) c.Left += grow;
            btn.ForeColor = p.Break;
            btn.BackColor = BackColor;
            btn.Cursor = Cursors.Default;
            btn.Invalidate();
            // one answer per group: "rate:4:..." also retires "rate:1:..." to "rate:5:..." (Plus: focus rating, goal)
            int colon = id.IndexOf(':');
            if (colon > 0)
            {
                string group = id.Substring(0, colon + 1);
                foreach (Control c in Controls)
                {
                    QuietButton other = c as QuietButton;
                    string oid = other == null ? null : other.Tag as string;
                    if (oid == null || !oid.StartsWith(group, StringComparison.Ordinal)) continue;
                    other.Tag = null;
                    other.ForeColor = p.TextFaint;
                    other.BackColor = BackColor;
                    other.Cursor = Cursors.Default;
                    other.Invalidate();
                }
            }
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
