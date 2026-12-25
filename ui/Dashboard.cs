// The dashboard window: mouse, keys, menus and text boxes.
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
    readonly TextBox blockGoalBox, blockCountBox, blockNoteBox;   // Plus: the Blocks page
    readonly TextBox dlTitleBox, dlDateBox, revTopicBox, semNameBox, semStartBox, semEndBox;   // Plus: the Semester page
    string editKey;                                               // the block whose boxes are being edited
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
    public static void OpenPlan(DashState st)
    {
        OpenView(st, false, false);
        instance.painter.SettingsView = false; instance.painter.CoursesView = false; instance.painter.BlocksView = false; instance.painter.SemesterView = false; instance.painter.PlanView = true;
        instance.Redraw();
    }

    // Plus: the Blocks page with this block on the left ("" = the running or last one); focusGoal puts the cursor in its goal.
    public static void OpenBlocks(DashState st, string key, bool focusGoal)
    {
        OpenView(st, false, false);
        Dashboard d = instance;
        d.painter.SettingsView = false; d.painter.CoursesView = false; d.painter.PlanView = false; d.painter.SemesterView = false; d.painter.BlocksView = true;
        d.painter.BlockDay = DateTime.MinValue;
        d.painter.BlockSel = key ?? "";
        d.SyncTexts();
        d.Redraw();
        if (focusGoal) d.FocusBlockGoal();
    }

    void FocusBlockGoal()
    {
        Update();            // paints now, which places and shows the box
        if (!blockGoalBox.Visible) return;
        blockGoalBox.Focus();
        blockGoalBox.SelectAll();
    }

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
            if (settings) { instance.painter.SettingsView = true; instance.painter.CoursesView = false; instance.painter.BlocksView = false; instance.painter.SemesterView = false; }
            if (courses)
            {
                instance.painter.SettingsView = false;
                instance.painter.PlanView = false;
                instance.painter.BlocksView = false;
                instance.painter.SemesterView = false;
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
        d.painter.PlanView = false;
        d.painter.BlocksView = false;
        d.painter.SemesterView = false;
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
        subjectBox = MakeBox(AddCue, 30);
        examNameBox = MakeBox(App.Plus ? "Exam name, like PHYS 210" : "Exam name", 40);
        examDateBox = MakeBox(App.Plus ? "Date, like 28.12" : "Date", 12);
        blockGoalBox = MakeBox("One goal for this block, like Griffiths 4.12 - 4.15", 120);
        blockCountBox = MakeBox("How many", 4);
        blockNoteBox = MakeBox("Note, like chapter 4 problems 1-3", 200);
        foreach (TextBox tb in new TextBox[] { blockGoalBox, blockCountBox, blockNoteBox })
        {
            TextBox box = tb;
            box.Enter += delegate { BlockInfo b = painter.SelectedBlock(); editKey = b == null ? null : b.Key; if (b != null) painter.BlockSel = b.Key; };
            box.Leave += delegate { SaveBlockBox(box); };
        }
        blockCountBox.KeyPress += delegate(object o, KeyPressEventArgs e) { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
        dlTitleBox = MakeBox("Problem set 5", 60);
        dlDateBox = MakeBox("Due 19.12", 16);
        revTopicBox = MakeBox("A topic you studied, like Green functions", 80);
        semNameBox = MakeBox("Fall 2026", 30);
        semStartBox = MakeBox("Starts 15.09", 12);
        semEndBox = MakeBox("Ends 31.01", 12);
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
        string span = a.ToString("s", Inv) + "|" + b.ToString("s", Inv);
        string label = text + "  (adds " + DashState.Dur(add) + " of focus)";
        ToolStripMenuItem item;
        string[] subs = painter.St.Subjects ?? new string[0];
        if (App.Plus && subs.Length > 0)
        {
            // Plus: which course it was (the current one first)
            item = new ToolStripMenuItem(label);
            List<string> order = new List<string>();
            if (!string.IsNullOrEmpty(painter.St.Subject) && Array.IndexOf(subs, painter.St.Subject) >= 0) order.Add(painter.St.Subject);
            foreach (string s in subs) if (!order.Contains(s)) order.Add(s);
            foreach (string s in order)
            {
                string c = s;
                ToolStripMenuItem ci = new ToolStripMenuItem(c, null, delegate { Ui.Raise("addtime", span + "|" + c); });
                ci.Checked = c == painter.St.Subject;
                item.DropDownItems.Add(ci);
            }
        }
        else item = new ToolStripMenuItem(label, null, delegate { Ui.Raise("addtime", span); });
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
            AddMoveItem(string.Format(Inv, "The focus {0:HH:mm} - {1:HH:mm} was another course", a, b), a, b);
        }
        else
        {
            List<Segment> parts = Parts();
            parts.Sort(delegate(Segment p1, Segment p2) { return p1.Start.CompareTo(p2.Start); });
            foreach (Segment sg in parts)
            {
                if (a < sg.Start.AddSeconds(-30) || a > sg.End.AddSeconds(30)) continue;
                if (sg.Kind == "focus")
                {
                    AddRemoveItem(string.Format(Inv, "I wasn't studying in this part ({0:HH:mm} - {1:HH:mm})", sg.Start, sg.End), sg.Start, sg.End);
                    AddMoveItem("This part was another course", sg.Start, sg.End);
                }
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
    static string AddCue { get { return App.Plus ? "Add a course, Enter" : "Add a subject, Enter"; } }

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
        SetCue(subjectBox, AddCue);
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
            if (App.Plus) AddCourseSettingItems(name);
            // after the menu has closed, so the box keeps the cursor
            subjectMenu.Items.Add("Rename...", null, delegate { BeginInvoke((MethodInvoker)delegate { StartRename(name); }); });
        }
        ToolStripMenuItem merge = new ToolStripMenuItem(old ? "Merge into" : (App.Plus ? "Merge into another course" : "Merge into another subject"));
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

    // ---- Plus: course settings, exams, moving time
    static string Hours(double h) { return DashState.Dur(h * 60); }

    void AddWeeklyItem(ToolStripMenuItem parent, string name, double hours, string text, double current)
    {
        string arg = name + "|" + hours.ToString(Inv);
        ToolStripMenuItem it = new ToolStripMenuItem(text, null, delegate { Ui.Raise("courseweekly", arg); });
        it.Checked = Math.Abs(current - hours) < 0.01;
        parent.DropDownItems.Add(it);
    }

    // Weekly target and own cycle of a course (its menu in Settings, Courses and Plan).
    void AddCourseSettingItems(string name)
    {
        DashState st = painter.St;
        int idx = Array.IndexOf(st.Subjects ?? new string[0], name);
        if (idx < 0) return;
        double cur = (st.CourseWeeklyMin != null && idx < st.CourseWeeklyMin.Length) ? st.CourseWeeklyMin[idx] / 60.0 : 0;
        ToolStripMenuItem wk = new ToolStripMenuItem(cur > 0 ? "Weekly target: " + Hours(cur) : "Weekly target");
        AddWeeklyItem(wk, name, 0, "None", cur);
        foreach (double h in new double[] { 2, 3, 4, 5, 6, 7, 8, 10, 12, 15 }) AddWeeklyItem(wk, name, h, Hours(h) + " a week", cur);
        wk.DropDownItems.Add(new ToolStripSeparator());
        ToolStripMenuItem ects = new ToolStripMenuItem("From the course's ECTS credits");
        foreach (double e in new double[] { 3, 4, 5, 6, 7, 7.5, 8, 10 })
        {
            double h = Math.Round(e * 1.2 * 2) / 2;   // about 1.2 h of study a week for each ECTS credit
            AddWeeklyItem(ects, name, h, string.Format(Inv, "{0} ECTS: {1} a week", e, Hours(h)), -1);
        }
        wk.DropDownItems.Add(ects);
        subjectMenu.Items.Add(wk);

        string own = (st.CoursePresets != null && idx < st.CoursePresets.Length) ? (st.CoursePresets[idx] ?? "") : "";
        ToolStripMenuItem cyc = new ToolStripMenuItem("Cycle: " + (own.Length > 0 ? painter.PresetName(own) : "default"));
        ToolStripMenuItem def = new ToolStripMenuItem("Default (" + painter.PresetName(st.DefaultPreset) + ")", null, delegate { Ui.Raise("coursecycle", name + "|"); });
        def.Checked = own.Length == 0;
        cyc.DropDownItems.Add(def);
        cyc.DropDownItems.Add(new ToolStripSeparator());
        for (int i = 0; i < st.PresetKeys.Length && i < st.PresetShorts.Length; i++)
        {
            string key = st.PresetKeys[i];
            ToolStripMenuItem it = new ToolStripMenuItem(st.PresetShorts[i], null, delegate { Ui.Raise("coursecycle", name + "|" + key); });
            it.Checked = key == own;
            cyc.DropDownItems.Add(it);
        }
        ToolStripMenuItem note = new ToolStripMenuItem("(from its next block)");
        note.Enabled = false;
        cyc.DropDownItems.Add(note);
        subjectMenu.Items.Add(cyc);
    }

    // An exam on the Plan page: study target, course, remove. key = "name|yyyy-MM-dd".
    void ShowExamMenu(Rectangle at, string key)
    {
        ClearMenu(subjectMenu);
        DashState st = painter.St;
        ExamPlan e = null;
        foreach (ExamPlan x in Planner.Exams(st)) if (x.Key == key) e = x;
        if (e == null) return;
        ToolStripMenuItem head = new ToolStripMenuItem(e.Name + ", " + e.Date.ToString("dddd d MMMM", Inv));
        head.Enabled = false;
        subjectMenu.Items.Add(head);
        subjectMenu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem tgt = new ToolStripMenuItem("Study target: " + DashState.Dur(e.TargetMin));
        List<double> hours = new List<double>(new double[] { 5, 10, 15, 20, 25, 30, 40, 50, 60 });
        double defH = st.ExamDefaultMin / 60.0;
        if (!hours.Contains(defH)) { hours.Add(defH); hours.Sort(); }
        foreach (double h in hours)
        {
            bool isDef = Math.Abs(h - defH) < 0.01;
            string arg = key + "|" + (isDef ? "0" : h.ToString(Inv));
            ToolStripMenuItem it = new ToolStripMenuItem(Hours(h) + (isDef ? " (default)" : ""), null, delegate { Ui.Raise("examtarget", arg); });
            it.Checked = Math.Abs(e.TargetMin - h * 60) < 0.5;
            tgt.DropDownItems.Add(it);
        }
        subjectMenu.Items.Add(tgt);

        ToolStripMenuItem crs = new ToolStripMenuItem("Course: " + (e.Linked ? e.Course : "none"));
        string auto = Planner.MatchCourse(e.Name, st.Subjects);
        ToolStripMenuItem au = new ToolStripMenuItem("By its name" + (auto.Length > 0 ? " (" + auto + ")" : " (no course matches)"), null, delegate { Ui.Raise("examcourse", key + "|*"); });
        au.Checked = !e.CourseSet;
        crs.DropDownItems.Add(au);
        crs.DropDownItems.Add(new ToolStripSeparator());
        foreach (string s in st.Subjects ?? new string[0])
        {
            string c = s;
            ToolStripMenuItem it = new ToolStripMenuItem(c, null, delegate { Ui.Raise("examcourse", key + "|" + c); });
            it.Checked = e.CourseSet && e.Course == c;
            crs.DropDownItems.Add(it);
        }
        ToolStripMenuItem none = new ToolStripMenuItem("None (no course time counts)", null, delegate { Ui.Raise("examcourse", key + "|"); });
        none.Checked = e.CourseSet && e.Course.Length == 0;
        crs.DropDownItems.Add(none);
        subjectMenu.Items.Add(crs);
        if (e.Linked && e.DaysLeft >= 0)
        {
            ToolStripMenuItem pr = new ToolStripMenuItem("Practice exam for " + e.Course);
            AddPracticeItems(pr.DropDownItems, e.Course);
            subjectMenu.Items.Add(pr);
        }
        subjectMenu.Items.Add(new ToolStripSeparator());
        subjectMenu.Items.Add("Remove this exam", null, delegate { Ui.Raise("examremove", key); });
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    // A session on the Courses page: move its focus time to another course. arg = "start|end|course".
    void ShowSessionMenu(Rectangle at, string arg)
    {
        string[] p = arg.Split('|');
        if (p.Length < 3) return;
        DateTime a, b;
        if (!DateTime.TryParseExact(p[0], "s", Inv, DateTimeStyles.None, out a) || !DateTime.TryParseExact(p[1], "s", Inv, DateTimeStyles.None, out b)) return;
        string cur = p[2];
        ClearMenu(subjectMenu);
        ToolStripMenuItem head = new ToolStripMenuItem(string.Format(Inv, "{0:ddd d MMM, HH:mm} - {1:HH:mm}  ({2})", a, b, cur.Length > 0 ? cur : "no course"));
        head.Enabled = false;
        subjectMenu.Items.Add(head);
        subjectMenu.Items.Add(new ToolStripSeparator());
        string span = p[0] + "|" + p[1];
        foreach (string s in painter.St.Subjects ?? new string[0])
        {
            if (s == cur) continue;
            string c = s;
            subjectMenu.Items.Add("Move to " + c, null, delegate { Ui.Raise("movetime", span + "|" + c); });
        }
        if (cur.Length > 0) subjectMenu.Items.Add("Move to no course", null, delegate { Ui.Raise("movetime", span + "|"); });
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    // Plus, timeline: the focus time in a span counts for another course.
    void AddMoveItem(string text, DateTime a, DateTime b)
    {
        if (!App.Plus || painter.St.Subjects == null || painter.St.Subjects.Length == 0) return;
        if (b > Now()) b = Now();
        if (FocusIn(a, b) < 1) return;
        string span = a.ToString("s", Inv) + "|" + b.ToString("s", Inv);
        ToolStripMenuItem item = new ToolStripMenuItem(text);
        foreach (string s in painter.St.Subjects)
        {
            string c = s;
            item.DropDownItems.Add(c, null, delegate { Ui.Raise("movetime", span + "|" + c); });
        }
        item.MouseEnter += delegate { painter.SelFrom = a; painter.SelTo = b; Redraw(); };
        timeMenu.Items.Add(item);
    }

    void Redraw() { dirty = true; Invalidate(); }

    void SyncTexts()
    {
        string note = painter.St == null ? "" : (painter.St.NoteText ?? "");
        if (!noteBox.Focused && noteBox.Text != note) noteBox.Text = note;
        if (blockGoalBox == null) return;
        BlockInfo b = painter.BlocksView && painter.St != null ? painter.SelectedBlock() : null;
        SetBoxText(blockGoalBox, b == null ? "" : b.Goal);
        SetBoxText(blockNoteBox, b == null ? "" : b.Note);
        SetBoxText(blockCountBox, b == null || b.Count <= 0 ? "" : b.Count.ToString(Inv));
        string cue = BlockList.CountCueFor(b == null ? "" : b.Kind);
        if ((string)blockCountBox.Tag != cue) SetCue(blockCountBox, cue);
    }

    static void SetBoxText(TextBox tb, string v) { if (!tb.Focused && tb.Text != v) tb.Text = v; }

    // Plus: a goal, count or note typed on the Blocks page (Enter, clicking elsewhere or leaving the window saves it).
    void SaveBlockBox(TextBox tb)
    {
        if (painter.St == null) return;
        BlockInfo b = BlockList.Find(painter.St, editKey);
        if (b == null) b = painter.SelectedBlock();
        if (b == null) return;
        string text = tb.Text.Trim().Replace('\r', ' ').Replace('\n', ' ');
        if (tb == blockGoalBox) { if (text != b.Goal) Ui.Raise("blockgoal", b.Key + "|" + text); }
        else if (tb == blockNoteBox) { if (text != b.Note) Ui.Raise("blocknote", b.Key + "|" + text); }
        else if (tb == blockCountBox)
        {
            string cur = b.Count > 0 ? b.Count.ToString(Inv) : "";
            if (text != cur) Ui.Raise("blockcount", b.Key + "|" + text);
        }
    }

    bool IsBlockBox(TextBox tb) { return tb != null && (tb == blockGoalBox || tb == blockCountBox || tb == blockNoteBox); }

    // ---- Plus: the Semester page
    public static void OpenSemester(DashState st)
    {
        OpenView(st, false, false);
        Dashboard d = instance;
        d.painter.SettingsView = false; d.painter.CoursesView = false; d.painter.PlanView = false; d.painter.BlocksView = false; d.painter.SemesterView = true;
        d.Redraw();
    }

    void ShowCoursePick(Rectangle at, bool deadline)
    {
        ClearMenu(subjectMenu);
        DashState st = painter.St;
        string cur = deadline ? painter.NewDeadlineCourse : painter.NewReviewCourse;
        foreach (string s in st.Subjects ?? new string[0])
        {
            string name = s;
            ToolStripMenuItem it = new ToolStripMenuItem(name, null, delegate { if (deadline) painter.DlCourse = name; else painter.RevCourse = name; Redraw(); });
            it.Checked = name == cur;
            subjectMenu.Items.Add(it);
        }
        ToolStripMenuItem none = new ToolStripMenuItem("No course", null, delegate { if (deadline) painter.DlCourse = ""; else painter.RevCourse = ""; Redraw(); });
        none.Checked = cur.Length == 0;
        subjectMenu.Items.Add(none);
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    // "19.12", "19.12.2026", "19.12 17:00" or "2026-12-19": "yyyy-MM-dd" or "yyyy-MM-ddTHH:mm:00" (null if not a date).
    public static string ParseDue(string s, DateTime today)
    {
        s = (s ?? "").Trim();
        if (s.StartsWith("Due ", StringComparison.OrdinalIgnoreCase)) s = s.Substring(4).Trim();
        string time = null;
        int sp = s.LastIndexOf(' ');
        if (sp > 0)
        {
            DateTime t;
            if (DateTime.TryParseExact(s.Substring(sp + 1), new string[] { "H:mm", "HH:mm", "H.mm", "HH.mm" }, Inv, DateTimeStyles.None, out t)) { time = t.ToString("HH:mm", Inv); s = s.Substring(0, sp).Trim(); }
        }
        string day = DashPainter.ParseExamDate(s, today);
        if (day == null) return null;
        return time == null ? day : day + "T" + time + ":00";
    }

    void TryAddDeadline()
    {
        DateTime today = painter.St == null ? DateTime.Today : painter.St.DayStart.Date;
        string title = dlTitleBox.Text.Trim().Replace('|', '/');
        string due = ParseDue(dlDateBox.Text, today);
        string problem = due == null ? (dlDateBox.Text.Trim().Length == 0 ? "Type the due date, like 19.12" : "Not a date - try 19.12 or 19.12 17:00")
                                     : DashPainter.ExamDateProblem(due.Substring(0, 10), today);
        if (title.Length == 0) { painter.DlHint = "Type what is due first"; dlTitleBox.Focus(); }
        else if (problem != null) { painter.DlHint = problem; dlDateBox.Focus(); dlDateBox.SelectAll(); }
        else
        {
            painter.DlHint = null;
            dlTitleBox.Text = ""; dlDateBox.Text = "";
            Defocus();
            Ui.Raise("dladd", painter.NewDeadlineCourse + "|" + title + "|" + due);
        }
        Redraw();
    }

    void TryAddReview()
    {
        string topic = revTopicBox.Text.Trim().Replace('|', '/');
        if (topic.Length == 0) { painter.RevHint = "Type the topic first"; revTopicBox.Focus(); }
        else
        {
            painter.RevHint = null;
            revTopicBox.Text = "";
            Defocus();
            Ui.Raise("revadd", painter.NewReviewCourse + "|" + topic);
        }
        Redraw();
    }

    void ToggleSemesterEdit()
    {
        painter.SemEdit = !painter.SemEdit;
        painter.SemHint = null;
        if (painter.SemEdit && painter.St != null)
        {
            semNameBox.Text = painter.St.SemesterName ?? "";
            semStartBox.Text = painter.St.SemesterStart.ToString("dd.MM.yyyy", Inv);
            semEndBox.Text = painter.St.SemesterEnd.ToString("dd.MM.yyyy", Inv);
            Redraw();
            Update();            // paints now, which places and shows the boxes
            if (semNameBox.Visible) { semNameBox.Focus(); semNameBox.SelectAll(); }
            return;
        }
        Defocus();
        Redraw();
    }

    // The semester's start and end: "15.09.2026" or "15.09" (the year that puts it nearest to today).
    public static string SemesterProblem(string startText, string endText, DateTime today, out DateTime start, out DateTime end)
    {
        start = end = DateTime.MinValue;
        if (!ParseNearDate(startText, today, out start)) return "The start is not a date - try 15.09.2026";
        if (!ParseNearDate(endText, start.AddDays(120), out end)) return "The end is not a date - try 31.01.2027";
        if (end <= start) return "The end must be after the start";
        if ((end - start).TotalDays > 366) return "That is more than a year - check the years";
        return null;
    }

    static bool ParseNearDate(string s, DateTime near, out DateTime d)
    {
        s = (s ?? "").Trim().TrimEnd('.');
        foreach (string pre in new string[] { "Starts ", "Ends " }) if (s.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) s = s.Substring(pre.Length).Trim();
        string[] full = { "yyyy-MM-dd", "yyyy-M-d", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy" };
        if (DateTime.TryParseExact(s, full, Inv, DateTimeStyles.None, out d)) return true;
        string[] noYear = { "dd.MM", "d.M", "dd/MM", "d/M" };
        if (!DateTime.TryParseExact(s, noYear, Inv, DateTimeStyles.None, out d)) return false;
        DateTime best = DateTime.MinValue;
        for (int y = near.Year - 1; y <= near.Year + 1; y++)
        {
            DateTime c;
            try { c = new DateTime(y, d.Month, d.Day); } catch (ArgumentOutOfRangeException) { continue; }
            if (best == DateTime.MinValue || Math.Abs((c - near).TotalDays) < Math.Abs((best - near).TotalDays)) best = c;
        }
        d = best;
        return best != DateTime.MinValue;
    }

    void TrySaveSemester()
    {
        if (painter.St == null) return;
        DateTime s, e;
        string problem = SemesterProblem(semStartBox.Text, semEndBox.Text, painter.St.DayStart.Date, out s, out e);
        if (problem != null) { painter.SemHint = problem; Redraw(); return; }
        string name = semNameBox.Text.Trim().Replace('|', '/');
        painter.SemHint = null;
        painter.SemEdit = false;
        Defocus();
        Ui.Raise("setsemester", name + "|" + s.ToString("yyyy-MM-dd", Inv) + "|" + e.ToString("yyyy-MM-dd", Inv));
        Redraw();
    }

    // A calendar file you downloaded (no internet): the app reads it and says what it added.
    void ImportIcs()
    {
        using (OpenFileDialog dlg = new OpenFileDialog())
        {
            dlg.Title = "Import a calendar (.ics)";
            dlg.Filter = "Calendar files (*.ics, *.zip)|*.ics;*.zip|All files (*.*)|*.*";
            dlg.CheckFileExists = true;
            dlg.Multiselect = false;
            try { dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads"; } catch { }
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            Ui.Raise("icsimport", dlg.FileName);
        }
        Redraw();
    }

    void ShowDeadlineMenu(Rectangle at, string id)
    {
        DeadlineInfo d = null;
        foreach (DeadlineInfo x in painter.St.Deadlines) if (x.Id == id) d = x;
        if (d == null) return;
        ClearMenu(subjectMenu);
        ToolStripMenuItem head = new ToolStripMenuItem((d.Course.Length > 0 ? d.Course + ": " : "") + d.Title + ", due " + d.Due.ToString(d.HasTime ? "ddd d MMM HH:mm" : "ddd d MMM", Inv));
        head.Enabled = false;
        subjectMenu.Items.Add(head);
        subjectMenu.Items.Add(new ToolStripSeparator());
        string arg = d.Id + "|" + (d.IsDone ? "0" : "1");
        subjectMenu.Items.Add(d.IsDone ? "Not done after all" : "Done", null, delegate { Ui.Raise("dldone", arg); });
        subjectMenu.Items.Add("Remove", null, delegate { Ui.Raise("dlremove", id); });
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    void ShowReviewMenu(Rectangle at, string id)
    {
        ReviewInfo r = null;
        foreach (ReviewInfo x in painter.St.Reviews) if (x.Id == id) r = x;
        if (r == null) return;
        ClearMenu(subjectMenu);
        ToolStripMenuItem head = new ToolStripMenuItem((r.Course.Length > 0 ? r.Course + ": " : "") + r.Topic);
        head.Enabled = false;
        subjectMenu.Items.Add(head);
        subjectMenu.Items.Add(new ToolStripSeparator());
        int i = r.NextIndex;
        if (i >= 0) subjectMenu.Items.Add("Reviewed (day " + r.Days[i].ToString(Inv) + ")", null, delegate { Ui.Raise("revdone", id); });
        bool any = false;
        foreach (bool b in r.Done) if (b) any = true;
        if (any) subjectMenu.Items.Add("Take the last review back", null, delegate { Ui.Raise("revdone", id + "|-1"); });
        subjectMenu.Items.Add("Remove the topic", null, delegate { Ui.Raise("revremove", id); });
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    void ShowArchiveMenu(Rectangle at)
    {
        ClearMenu(subjectMenu);
        DashState st = painter.St;
        ToolStripMenuItem head = new ToolStripMenuItem("Archive a course (its time stays in the history)");
        head.Enabled = false;
        subjectMenu.Items.Add(head);
        subjectMenu.Items.Add(new ToolStripSeparator());
        string[] subs = st.Subjects ?? new string[0];
        foreach (string s in subs)
        {
            string name = s;
            subjectMenu.Items.Add(name, null, delegate { Ui.Raise("archive", name); });
        }
        if (subs.Length == 0) { ToolStripMenuItem none = new ToolStripMenuItem("No courses in your list"); none.Enabled = false; subjectMenu.Items.Add(none); }
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    void ShowUnarchiveMenu(Rectangle at, string name)
    {
        ClearMenu(subjectMenu);
        DashState st = painter.St;
        int i = Array.IndexOf(st.ArchivedCourses, name);
        string term = i >= 0 && i < st.ArchivedTerms.Length ? st.ArchivedTerms[i] : "";
        ToolStripMenuItem head = new ToolStripMenuItem(name + (term.Length > 0 ? " (archived, " + term + ")" : " (archived)"));
        head.Enabled = false;
        subjectMenu.Items.Add(head);
        subjectMenu.Items.Add(new ToolStripSeparator());
        bool full = st.Subjects != null && st.Subjects.Length >= 8;
        ToolStripMenuItem back = new ToolStripMenuItem(full ? "Bring it back (your list is full: 8 courses)" : "Bring it back to your courses", null, delegate { Ui.Raise("unarchive", name); });
        back.Enabled = !full;
        subjectMenu.Items.Add(back);
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    // Plus: a timed mock exam for a course (the current one if none is given).
    void ShowPracticeMenu(Rectangle at, string course)
    {
        ClearMenu(subjectMenu);
        string c = !string.IsNullOrEmpty(course) ? course : (painter.St.Subject ?? "");
        ToolStripMenuItem head = new ToolStripMenuItem(c.Length > 0 ? "Exam practice for " + c : "Exam practice (no course picked)");
        head.Enabled = false;
        subjectMenu.Items.Add(head);
        subjectMenu.Items.Add(new ToolStripSeparator());
        AddPracticeItems(subjectMenu.Items, c);
        subjectMenu.Show(this, new Point(at.Left, at.Bottom + 2));
    }

    static void AddPracticeItems(ToolStripItemCollection items, string course)
    {
        foreach (int m in new int[] { 60, 90, 120, 150, 180 })
        {
            string arg = m.ToString(Inv) + "|" + course;
            items.Add(DashState.Dur(m), null, delegate { Ui.Raise("practice", arg); });
        }
        ToolStripMenuItem note = new ToolStripMenuItem("No popups until it ends, then a break");
        note.Enabled = false;
        items.Add(note);
    }

    // Places the TextBoxes in the boxes the painter drew (and hides those of the other view).
    void SyncBoxes()
    {
        Place(noteBox, painter.NoteBox);
        Place(subjectBox, painter.SubjectBox);
        Place(examNameBox, painter.ExamNameBox);
        Place(examDateBox, painter.ExamDateBox);
        Place(blockGoalBox, painter.BlockGoalBox);
        Place(blockCountBox, painter.BlockCountBox);
        Place(blockNoteBox, painter.BlockNoteBox);
        Place(dlTitleBox, painter.DlTitleBox);
        Place(dlDateBox, painter.DlDateBox);
        Place(revTopicBox, painter.RevTopicBox);
        Place(semNameBox, painter.SemNameBox);
        Place(semStartBox, painter.SemStartBox);
        Place(semEndBox, painter.SemEndBox);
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
                else if (IsBlockBox(tb)) { SaveBlockBox(tb); Defocus(); }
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
                else if (tb == dlTitleBox || tb == dlDateBox) TryAddDeadline();
                else if (tb == revTopicBox) TryAddReview();
                else if (tb == semNameBox || tb == semStartBox || tb == semEndBox) TrySaveSemester();
                else TryAddExam();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true; e.SuppressKeyPress = true;
                if (tb == noteBox) noteBox.Text = painter.St == null ? "" : (painter.St.NoteText ?? "");
                else if (IsBlockBox(tb))
                {
                    BlockInfo b = BlockList.Find(painter.St, editKey);
                    if (b == null) b = painter.SelectedBlock();
                    tb.Text = b == null ? "" : (tb == blockGoalBox ? b.Goal : (tb == blockNoteBox ? b.Note : (b.Count > 0 ? b.Count.ToString(Inv) : "")));
                }
                else tb.Text = "";
                if (tb == subjectBox) EndRename();
                if (tb == semNameBox || tb == semStartBox || tb == semEndBox) { painter.SemEdit = false; painter.SemHint = null; Redraw(); }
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
        if (painter.BlocksView && !painter.SettingsView && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right))
        {
            e.Handled = true;
            painter.StepBlockDay(e.KeyCode == Keys.Left ? -1 : 1);
            SyncTexts();
            Redraw();
            return;
        }
        if (e.KeyCode != Keys.Escape) return;
        if (painter.SettingsView) { painter.SettingsView = false; painter.ExamHint = null; Redraw(); }
        else if (painter.CoursesView || painter.PlanView || painter.BlocksView || painter.SemesterView) { painter.CoursesView = false; painter.PlanView = false; painter.BlocksView = false; painter.SemesterView = false; Redraw(); }
        else Close();
    }

    void ApplyTheme()
    {
        Palette p = Theme.Current;
        BackColor = p.Back;
        foreach (TextBox tb in new TextBox[] { noteBox, subjectBox, examNameBox, examDateBox, blockGoalBox, blockCountBox, blockNoteBox,
                                               dlTitleBox, dlDateBox, revTopicBox, semNameBox, semStartBox, semEndBox })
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
            case "blockgoal": return blockGoalBox;
            case "blockcount": return blockCountBox;
            case "blocknote": return blockNoteBox;
            case "dltitle": return dlTitleBox;
            case "dldate": return dlDateBox;
            case "revtopic": return revTopicBox;
            case "semname": return semNameBox;
            case "semstart": return semStartBox;
            case "semend": return semEndBox;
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
        ToolStripMenuItem none = new ToolStripMenuItem(App.Plus ? "No course" : "No subject", null, delegate { Ui.Raise("subject", ""); });
        none.Checked = string.IsNullOrEmpty(st.Subject);
        subjectMenu.Items.Add(none);
        subjectMenu.Items.Add(new ToolStripSeparator());
        subjectMenu.Items.Add(App.Plus ? "Edit courses..." : "Edit subjects...", null, delegate { painter.SettingsView = true; painter.CoursesView = false; painter.PlanView = false; painter.BlocksView = false; painter.SemesterView = false; painter.HoverId = null; Redraw(); });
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
                if (painter.SettingsView) { painter.CoursesView = false; painter.PlanView = false; painter.BlocksView = false; painter.SemesterView = false; }
                Redraw();
                return;
            case "ui:view":
                Defocus();
                EndRename();
                painter.SettingsView = false; painter.HoverId = null; painter.ExamHint = null;
                painter.CoursesView = h.Arg == "courses";
                painter.PlanView = h.Arg == "plan";
                painter.BlocksView = h.Arg == "blocks";
                painter.SemesterView = h.Arg == "semester";
                if (painter.CoursesView) painter.CourseMonth = painter.CourseDay = DateTime.MinValue;   // opens on today
                if (painter.BlocksView) { painter.BlockDay = DateTime.MinValue; painter.BlockSel = ""; SyncTexts(); }
                Redraw();
                return;
            case "ui:bday":
                if (h.Arg == "0") { painter.BlockDay = DateTime.MinValue; painter.BlockSel = ""; }
                else painter.StepBlockDay(int.Parse(h.Arg, Inv));
                SyncTexts();
                Redraw();
                return;
            case "ui:bsel":
                painter.BlockSel = h.Arg;
                SyncTexts();
                Redraw();
                return;
            case "ui:blockgoal":
                EndRename();
                painter.SettingsView = false; painter.CoursesView = false; painter.PlanView = false; painter.SemesterView = false; painter.BlocksView = true;
                painter.BlockDay = DateTime.MinValue; painter.BlockSel = ""; painter.HoverId = null;
                SyncTexts();
                Redraw();
                if (h.Arg == "goal") FocusBlockGoal();
                return;
            case "ui:practicemenu": ShowPracticeMenu(h.Rect, ""); return;
            case "ui:dlcourse": ShowCoursePick(h.Rect, true); return;
            case "ui:revcourse": ShowCoursePick(h.Rect, false); return;
            case "ui:dladd": TryAddDeadline(); return;
            case "ui:revadd": TryAddReview(); return;
            case "ui:dlmenu": ShowDeadlineMenu(h.Rect, h.Arg); return;
            case "ui:revmenu": ShowReviewMenu(h.Rect, h.Arg); return;
            case "ui:semedit": ToggleSemesterEdit(); return;
            case "ui:semsave": TrySaveSemester(); return;
            case "ui:icsimport": ImportIcs(); return;
            case "ui:archivemenu": ShowArchiveMenu(h.Rect); return;
            case "ui:unarchive": ShowUnarchiveMenu(h.Rect, h.Arg); return;
            case "ui:courses":
                Defocus();
                EndRename();
                painter.CoursesView = !painter.CoursesView; painter.SettingsView = false; painter.PlanView = false; painter.SemesterView = false; painter.HoverId = null;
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
            case "ui:exammenu": ShowExamMenu(h.Rect, h.Arg); return;
            case "ui:session": ShowSessionMenu(h.Rect, h.Arg); return;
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
        if (IsBlockBox(ActiveControl as TextBox)) SaveBlockBox((TextBox)ActiveControl);
        base.OnFormClosing(e);
    }

    // Switching to another window saves the note too (the box keeps the cursor, so Leave doesn't fire).
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (ActiveControl == noteBox) SaveNote();
        if (IsBlockBox(ActiveControl as TextBox)) SaveBlockBox((TextBox)ActiveControl);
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
