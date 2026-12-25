// Draws the dashboard: header, timer, today, timeline, charts, heatmap.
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
public partial class DashPainter : IDisposable
{
    public const int W = 980, H = 736;
    public static string AppName { get { return App.Name; } }
    public DashState St;
    public float S = 1f;
    public bool SettingsView;
    public bool CoursesView;
    public bool PlanView;         // Plus: exams, today's plan, this week per course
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

    // view: today, settings, courses or plan
    public static Bitmap RenderView(DashState st, string view, float scale, Point mouse, string hover)
    {
        using (DashPainter dp = new DashPainter())
        {
            dp.St = st; dp.S = scale; dp.Mouse = mouse; dp.HoverId = hover; dp.PreviewText = true;
            dp.SettingsView = view == "settings"; dp.CoursesView = view == "courses"; dp.PlanView = view == "plan"; dp.BlocksView = view == "blocks";
            dp.SemesterView = view == "semester";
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
        BlockGoalBox = BlockCountBox = BlockNoteBox = RectangleF.Empty;
        DlTitleBox = DlDateBox = RevTopicBox = SemNameBox = SemStartBox = SemEndBox = RectangleF.Empty;
        now = (St == null) ? DateTime.Now : St.Clock();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(p.Back);
        if (St == null) return;
        DrawHeader();
        if (SettingsView) DrawSettings();
        else if (CoursesView) DrawCourses();
        else if (PlanView && App.Plus) DrawPlan();
        else if (BlocksView && App.Plus) DrawBlocks();
        else if (SemesterView && App.Plus) DrawSemester();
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
        // "Study Tracker" and the edition (Lite in grey, Plus in violet, Pro in amber)
        const string baseName = "Study Tracker";
        Txt(baseName, fTitle, p.Text, R(24, 14, 400, 34), L);
        float titleRight = X(24) + Gfx.Measure(g, baseName, fTitle).Width;
        string ed = App.EditionName;
        Size eds = Gfx.Measure(g, ed, fTitle);
        Txt(ed, fTitle, EditionColor(), new RectangleF(titleRight + X(6), X(14), eds.Width + X(4), X(34)), L);
        titleRight += X(6) + eds.Width;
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
        if (App.Plus) titleRight = DrawTabs(titleRight + X(18));

        // Lite: Courses is one button (month table and every day per course, a second page).
        if (!App.Plus)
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
        string pillTip = "Cycle - change it in Settings";
        if (App.Plus)
        {
            // Plus has five tabs: the cycle pill shows only its numbers ("90/20"), the name is in the tooltip
            int sp = pill.LastIndexOf(' ');
            if (sp > 0 && sp < pill.Length - 1 && char.IsDigit(pill[sp + 1])) { pillTip = "Cycle: " + pill + " - change it in Settings"; pill = pill.Substring(sp + 1); }
        }
        if (pill.Length > 0)
        {
            Size ts = Gfx.Measure(g, pill, fSmall);
            float pw = ts.Width + X(24);
            RectangleF pr = new RectangleF(right - pw, X(18), pw, X(26));
            bool ph = HoverId == "pill";
            Gfx.Fill(g, ph ? Theme.Blend(p.Surface2, p.Text, 0.08) : p.Surface2, pr, pr.Height / 2);
            Txt(pill, fSmall, p.TextDim, pr, C);
            AddHit(pr, "pill", "ui:settings", "");
            AddTip(pr, pillTip);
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
        if (App.Plus) AddTip(sr, hasSubjects ? "Course your focus time counts for (click to switch)" : "Add your courses in Settings");
        else AddTip(sr, hasSubjects ? "Subject for your focus time" : "Add subjects in Settings to see time per subject");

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

    public Color EditionColor()
    {
        if (App.Edition == "pro") return p.Nudge;
        if (App.Plus) return p.Night;
        return p.TextFaint;
    }

    // Plus: Today | Blocks | Courses | Plan | Semester, as one segmented control. Returns its right edge.
    float DrawTabs(float x)
    {
        string[] names = { "Today", "Blocks", "Courses", "Plan", "Semester" };
        string[] views = { "today", "blocks", "courses", "plan", "semester" };
        string[] tips = { "Timer, today and the last weeks", "Each block: its goal, what you did, focus and distractions",
                          "Time per course: each month and every day", "Exams, today's plan and this week per course",
                          "Deadlines, topics to review, classes and archived courses" };
        string active = CoursesView ? "courses" : (PlanView ? "plan" : (BlocksView ? "blocks" : (SemesterView ? "semester" : "today")));
        float h = X(30), y = X(16), pad = X(14), inner = X(3);
        float total = 0;
        float[] ws = new float[names.Length];
        for (int i = 0; i < names.Length; i++) { ws[i] = Math.Max(Gfx.Measure(g, names[i], fSmall).Width, Gfx.Measure(g, names[i], fButton).Width) + 2 * pad; total += ws[i]; }
        RectangleF back = new RectangleF(x, y, total + 2 * inner, h);
        Gfx.Fill(g, p.Surface2, back, h / 2);
        float tx = x + inner;
        for (int i = 0; i < names.Length; i++)
        {
            RectangleF r = new RectangleF(tx, y + inner, ws[i], h - 2 * inner);
            bool on = !SettingsView && views[i] == active;
            bool hov = HoverId == "tab" + views[i];
            if (on) Gfx.Fill(g, p.Dark ? Theme.Blend(p.Surface2, p.Text, 0.16) : p.Surface, r, r.Height / 2);
            else if (hov) Gfx.Fill(g, Theme.Blend(p.Surface2, p.Text, 0.07), r, r.Height / 2);
            Txt(names[i], on ? fButton : fSmall, on ? p.Text : p.TextDim, r, C);
            AddHit(r, "tab" + views[i], "ui:view", views[i]);
            AddTip(r, tips[i]);
            tx += ws[i];
        }
        return back.Right;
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
        if (ph == "paused" && St.ClassNow.Length > 0)
            Btn("resume", "noclass", "", R(40, by, 288, bh), "I'm not in class", false, p.Focus, "The focus timer goes on, and this class is not counted");
        else if (ph == "paused")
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
        if (App.Plus && (ph == "focus" || ph == "break" || ph == "longbreak")) DrawGoalLine(ph);
        else if (St.ClassNow.Length > 0) Txt("Class time shows on the Courses page, apart from study time", fTiny, p.TextFaint, R(24, 412, 320, 14), C);
        else Txt("Leaving the desk? Win+L counts as a break", fTiny, p.TextFaint, R(24, 412, 320, 14), C);
    }

    // Plus: the goal of the block under the buttons (click to set it), or in a break a link to log the block.
    void DrawGoalLine(string ph)
    {
        bool focus = ph == "focus";
        bool hasGoal = focus && !string.IsNullOrEmpty(St.CurGoal);
        string text = focus ? (hasGoal ? "Goal: " + St.CurGoal : "+ Set a goal for this block") : "Log the last block: what you did, focus 1-5";
        Size ts = Gfx.Measure(g, text, fTiny);
        float tw = Math.Min(ts.Width / S + 4, 300);
        RectangleF r = R(24 + (320 - tw) / 2, 410, tw, 18);
        bool hov = HoverId == "goalline";
        Txt(text, hasGoal ? fTinyBold : fTiny, hasGoal ? p.Text : (hov ? p.Focus : p.TextFaint), r, C | TextFormatFlags.EndEllipsis);
        if (hov) using (Pen pen = new Pen(hasGoal ? p.TextDim : p.Focus, 1f)) { g.DrawLine(pen, r.X, r.Bottom - X(1), r.Right, r.Bottom - X(1)); }
        AddHit(r, "goalline", "ui:blockgoal", focus ? "goal" : "log");
        AddTip(r, focus ? (hasGoal ? "Click to change the goal or note what you did" : "One goal for this block: the break popup asks if you finished it")
                        : "Open the Blocks page: what you did in the last block and how well you focused");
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
        List<KeyValuePair<string, double>> todayParts = TodayByCourse();
        if (App.Plus && todayParts.Count > 0) StackBar(R(x0 + 16, cy + 68, cw - 32, 6), todayParts, Math.Max(St.FocusGoalMin, St.TodayFocusMin));
        else Bar(R(x0 + 16, cy + 68, cw - 32, 6), gf, p.Focus);
        if (gf >= 1) Txt("Daily goal reached", fTinyBold, p.Break, R(x0 + 16, cy + 79, cw - 32, 15), L);
        else Txt(string.Format(Inv, "{0:0}% of {1} goal", gf * 100, Dur(St.FocusGoalMin)), fTiny, p.TextFaint, R(x0 + 16, cy + 79, cw - 32, 15), L);
        string ftip = string.Format(Inv, "{0} of focus today, goal {1}", Dur(St.TodayFocusMin), Dur(St.FocusGoalMin));
        if (App.Plus)
            for (int i = todayParts.Count - 1; i >= 0; i--)
                if (todayParts[i].Value >= 1) ftip += "\n" + (todayParts[i].Key.Length > 0 ? todayParts[i].Key : "no course") + "  " + Dur(todayParts[i].Value);
        AddTip(c1, ftip);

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

    // Plus: today's focus per course, scaled to today's total (empty when there is no focus yet).
    List<KeyValuePair<string, double>> TodayByCourse()
    {
        List<KeyValuePair<string, double>> none = new List<KeyValuePair<string, double>>();
        if (St.History == null || St.History.Count == 0 || St.TodayFocusMin < 1) return none;
        DayStat d = St.History[St.History.Count - 1];
        if (d.Date.Date != St.DayStart.Date) return none;
        return Split(d);
    }

    // A bar of colored parts (course colors), as long as their sum is of "full".
    void StackBar(RectangleF r, List<KeyValuePair<string, double>> parts, double full)
    {
        Gfx.Fill(g, p.Track, r, r.Height / 2);
        double sum = 0;
        foreach (KeyValuePair<string, double> kv in parts) sum += Math.Max(0, kv.Value);
        if (sum <= 0 || full <= 0) return;
        float len = Math.Max(r.Height, (float)(r.Width * Math.Min(1, sum / full)));
        GraphicsState gs = g.Save();
        using (GraphicsPath clip = Gfx.RoundRect(new RectangleF(r.X, r.Y, len, r.Height), r.Height / 2))
        {
            g.SetClip(clip);
            float x = r.X;
            foreach (KeyValuePair<string, double> kv in parts)
            {
                float pw = (float)(len * Math.Max(0, kv.Value) / sum);
                using (SolidBrush b = new SolidBrush(SubjectColor(kv.Key))) { g.FillRectangle(b, x, r.Y, pw + 0.5f, r.Height); }
                x += pw;
            }
        }
        g.Restore(gs);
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
            case "class": return Theme.Blend(p.Track, p.Night, 0.6);
            default: return Theme.Blend(p.Track, p.Paused, 0.5);
        }
    }

    // Lite legend, right to left. Returns its left edge.
    float DrawKindLegend(float x0, float w, float y)
    {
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
        return lx;
    }

    // Plus legend: today's courses with their time (most first), then Break and Away, right to left.
    // Courses that don't fit become "+N" (the tooltip lists them). Returns its left edge.
    float DrawCourseLegend(float x0, float w, float y, float minLeft)
    {
        List<KeyValuePair<string, double>> parts = TodayByCourse();
        parts.Sort(delegate(KeyValuePair<string, double> a, KeyValuePair<string, double> b) { return b.Value.CompareTo(a.Value); });
        List<string> names = new List<string>();
        List<Color> colors = new List<Color>();
        List<string> all = new List<string>();
        foreach (KeyValuePair<string, double> kv in parts)
        {
            if (kv.Value < 1) continue;
            string n = (kv.Key.Length > 0 ? kv.Key : "No course") + " " + Dur(kv.Value);
            all.Add(n);
            names.Add(n); colors.Add(SubjectColor(kv.Key));
        }
        if (names.Count == 0) { names.Add("Focus"); colors.Add(p.Focus); }
        // classes today (counted apart from focus)
        double classMin = 0;
        foreach (Segment sg in St.Segments) if (sg.Kind == "class") classMin += (sg.End - sg.Start).TotalMinutes;
        int fixedItems = 2;
        if (classMin >= 1) { names.Add("Class " + Dur(classMin)); colors.Add(SegColor("class")); fixedItems = 3; }
        names.Add("Break"); colors.Add(SegColor("break"));
        names.Add("Away"); colors.Add(SegColor("away"));
        // drop courses from the end until it fits (keeping at least one), and say how many are left out
        int courses = names.Count - fixedItems, dropped = 0;
        Func<float> width = delegate
        {
            float t = 0;
            for (int i = 0; i < names.Count; i++) t += Gfx.Measure(g, names[i], fTiny).Width + X(28);
            if (dropped > 0) t += Gfx.Measure(g, "+" + dropped.ToString(Inv), fTiny).Width + X(10);
            return t;
        };
        float right = X(x0 + w), roomFor = right - minLeft;
        while (courses - dropped > 1 && width() > roomFor) { names.RemoveAt(courses - dropped - 1); colors.RemoveAt(courses - dropped - 1); dropped++; }
        float lx = right;
        for (int i = names.Count - 1; i >= 0; i--)
        {
            Size ts = Gfx.Measure(g, names[i], fTiny);
            lx -= ts.Width;
            Txt(names[i], fTiny, p.TextDim, new RectangleF(lx, X(y), ts.Width + X(2), X(16)), L);
            lx -= X(14);
            Gfx.Fill(g, colors[i], new RectangleF(lx, X(y + 3), X(10), X(10)), X(2.5f));
            lx -= X(14);
            if (dropped > 0 && i == courses - dropped)
            {
                string more = "+" + dropped.ToString(Inv);
                Size ms = Gfx.Measure(g, more, fTiny);
                lx -= ms.Width;
                RectangleF mr = new RectangleF(lx, X(y), ms.Width + X(2), X(16));
                Txt(more, fTiny, p.TextDim, mr, L);
                AddTip(mr, "Today: " + string.Join(",  ", all.ToArray()));
                lx -= X(10);
            }
        }
        return lx;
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
            case "class": return "Class";
            default: return kind;
        }
    }

    void DrawTimeline()
    {
        float x0 = 364, w = 592, y = 214;
        Section("TODAY'S TIMELINE", x0, y);
        float hx = X(x0) + Gfx.Measure(g, "TODAY'S TIMELINE", fSection).Width + X(12);
        string hint = App.Plus ? "Click or drag to fix the time" : "Wasn't studying? Drag over that time";
        float hw = Gfx.Measure(g, hint, fTiny).Width + X(10);
        float lx = App.Plus ? DrawCourseLegend(x0, w, y, hx + hw) : DrawKindLegend(x0, w, y);
        if (lx - hx >= hw) Txt(hint, fTiny, p.TextFaint, new RectangleF(hx, X(y), lx - hx - X(4), X(16)), L);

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
        bool planned = (St.Phase == "focus" || St.Phase == "break" || St.Phase == "longbreak") && St.PhaseEnd > now && !St.Flow;   // flow has no planned end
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
            Color segColor = (App.Plus && sg.Kind == "focus") ? SubjectColor(sg.Subject) : SegColor(sg.Kind);   // Plus: the course color
            Gfx.Fill(g, segColor, sr, Math.Min(X(4), sr.Width / 2));
            string kn = KindName(sg.Kind);
            if ((sg.Kind == "focus" || sg.Kind == "class") && !string.IsNullOrEmpty(sg.Subject)) kn += " - " + sg.Subject;
            AddTip(new RectangleF(a, bar.Y, Math.Max(2, b - a), bar.Height), string.Format(Inv, "{0}  {1:HH:mm} - {2:HH:mm}  ({3})", kn, sg.Start, e0, Dur((e0 - sg.Start).TotalMinutes)));
            any = true;
        }

        if (planned)
        {
            DateTime pe = St.PhaseEnd > re ? re : St.PhaseEnd;
            float a = XAt(now), b = XAt(pe);
            if (b - a >= 1)
            {
                Color pc = Color.FromArgb(p.Dark ? 70 : 60, (App.Plus && St.Phase == "focus") ? SubjectColor(St.Subject) : p.Kind(St.Phase));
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

    public Color SubjectColor(string name) { return CourseColor(p, St.Subjects, name); }

    public static Color CourseColor(Palette pal, string[] subjects, string name)
    {
        if (string.IsNullOrEmpty(name)) return pal.Focus;
        int i = subjects == null ? -1 : Array.IndexOf(subjects, name);
        if (i < 0 || i >= SubjLight.Length) return pal.Away;   // removed subject or past the 7th: "other"
        return pal.Dark ? SubjDark[i] : SubjLight[i];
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

}
