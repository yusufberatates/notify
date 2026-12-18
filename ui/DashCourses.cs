// Draws the Courses page.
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

public partial class DashPainter
{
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

    Dictionary<string, double[]> monthClasses;   // Plus: class time of the month shown, per course and day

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

        monthClasses = App.Plus ? MonthClasses(month, nd) : null;
        DrawCourseTable(month, rows, total, current);
        DrawCourseDay(day, pieces, rows);
        DrawCourseGrid(month, nd, rows, dayTotals, total, day);
    }

    void DrawCourseTable(DateTime month, List<CourseRow> rows, double total, bool current)
    {
        Gfx.Fill(g, p.Surface, R(24, 108, 560, 330), X(14));
        Section("COURSES IN " + month.ToString("MMMM", Inv).ToUpperInvariant(), 40, 120);
        float hy = 144;
        Cols c = App.Plus ? PlusCols : LiteCols;
        Txt("TIME", fTiny, p.TextFaint, R(156, hy, 120, 14), L);
        Txt("SHARE", fTiny, p.TextFaint, R(c.ShareX, hy, c.ShareW, 14), RT);
        if (App.Plus)
        {
            Txt("ACTIVE", fTiny, p.TextFaint, R(c.ActX, hy, c.ActW, 14), RT);
            AddTip(R(c.ActX, hy - 2, c.ActW, 18), "Of the time you logged what you did (Blocks page):\nactive work = problems, exam practice, lab reports;\npassive = reading, lecture review.");
        }
        Txt("DAYS", fTiny, p.TextFaint, R(c.DaysX, hy, c.DaysW, 14), RT);
        Txt("PER DAY", fTiny, p.TextFaint, R(442, hy, 62, 14), RT);
        Txt("LAST", fTiny, p.TextFaint, R(508, hy, 62, 14), RT);
        AddTip(R(c.DaysX, hy - 2, c.DaysW, 18), "Days you studied it this month");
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
        // Plus: active and passive work per course, from the blocks you logged
        Dictionary<string, double[]> kinds = null;
        if (App.Plus)
        {
            DateTime mEnd = month.AddMonths(1).AddDays(-1);
            kinds = BlockList.CourseKinds(St, month, mEnd > TodayDate ? TodayDate : mEnd);
        }
        for (int i = 0; i < shown; i++)
        {
            double[] kv = null;
            if (kinds != null) kinds.TryGetValue(rows[i].Name, out kv);
            DrawCourseRow(rows[i], y, max, total, month, current, kv);
            y += 30;
        }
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

        // Plus: the next deadline, on the right of the same line
        if (App.Plus && St.Deadlines != null)
        {
            DeadlineInfo next = null;
            int open = 0;
            foreach (DeadlineInfo d in St.Deadlines)
            {
                if (d.IsDone || d.Due.Date < TodayDate) continue;
                open++;
                if (next == null || d.Due < next.Due) next = d;
            }
            if (next != null)
            {
                float used = Gfx.Measure(g, wt, fTiny).Width + X(warn.Count > 0 ? 14 : 0);
                string nt = "Next due: " + (next.Course.Length > 0 ? next.Course + " " : "") + next.Title + MidDot + DueText(next, TodayDate);
                RectangleF nr = new RectangleF(wr.X + used + X(24), wr.Y, wr.Right - (wr.X + used + X(24)), wr.Height);
                float rowsEnd = 162 + Math.Min(rows.Count, 8) * 30;
                if (rowsEnd <= 386 && nr.Width < X(260)) nr = R(40, 388, 528, 18);   // a line of its own
                if (nr.Width > X(120))
                {
                    int days = (int)Math.Round((next.Due.Date - TodayDate).TotalDays);
                    Txt(nt, fTiny, days <= 2 ? p.Nudge : p.TextDim, nr, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                    AddTip(nr, Plural(open, "open deadline") + "; the next one:\n" + (next.Course.Length > 0 ? next.Course + ": " : "") + next.Title
                        + "\nDue " + next.Due.ToString(next.HasTime ? "dddd d MMMM HH:mm" : "dddd d MMMM", Inv) + "\n(Semester page)");
                }
            }
        }
    }

    // Columns of the course table: Plus has an ACTIVE column, so the bar is shorter.
    class Cols { public float BarW, TimeX, TimeW, ShareX, ShareW, ActX, ActW, DaysX, DaysW; }
    static readonly Cols LiteCols = new Cols { BarW = 120, TimeX = 280, TimeW = 62, ShareX = 346, ShareW = 48, DaysX = 398, DaysW = 40 };
    static readonly Cols PlusCols = new Cols { BarW = 76, TimeX = 236, TimeW = 62, ShareX = 300, ShareW = 44, ActX = 348, ActW = 52, DaysX = 402, DaysW = 36 };

    void DrawCourseRow(CourseRow r, float y, double max, double total, DateTime month, bool current, double[] kinds)
    {
        Cols cl = App.Plus ? PlusCols : LiteCols;
        RectangleF rowR = R(32, y, 544, 30);
        if (rowR.Contains(Mouse)) Gfx.Fill(g, p.Surface2, rowR, X(7));
        Color col = SubjectColor(r.Name);
        bool none = r.Min < 1;
        using (SolidBrush b = new SolidBrush(none ? Theme.Blend(p.Surface, col, 0.45) : col)) { g.FillEllipse(b, X(42), X(y + 11), X(8), X(8)); }
        Txt(CourseName(r.Name), fLabel, none ? p.TextDim : p.Text, R(56, y, 96, 30), L);
        if (none) Txt("not studied", fSmall, p.Nudge, R(156, y, 120, 30), L);
        else
        {
            Gfx.Fill(g, p.Track, R(156, y + 12, cl.BarW, 6), X(3));
            Gfx.Fill(g, col, R(156, y + 12, Math.Max(6f, cl.BarW * (float)(r.Min / max)), 6), X(3));
        }
        Txt(none ? "-" : Dur(r.Min), fButton, none ? p.TextFaint : p.Text, R(cl.TimeX, y, cl.TimeW, 30), RT);
        Txt(total >= 1 && !none ? string.Format(Inv, "{0:0}%", 100 * r.Min / total) : "-", fSmall, p.TextDim, R(cl.ShareX, y, cl.ShareW, 30), RT);
        double act = 0, pas = 0, unl = 0;
        if (kinds != null) { act = kinds[0]; pas = kinds[1]; unl = kinds[2]; }
        if (App.Plus)
        {
            bool known = act + pas >= 1;
            Txt(known ? string.Format(Inv, "{0:0}%", 100 * act / (act + pas)) : "-", fSmall, known ? p.TextDim : p.TextFaint, R(cl.ActX, y, cl.ActW, 30), RT);
        }
        Txt(r.Days.ToString(Inv), fSmall, none ? p.TextFaint : p.TextDim, R(cl.DaysX, y, cl.DaysW, 30), RT);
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
        if (App.Plus && act + pas >= 1)
            tip += "\nActive work: " + Dur(act) + ", passive: " + Dur(pas) + (unl >= 1 ? ", not logged: " + Dur(unl) : "");
        double[] cmon;
        if (App.Plus && monthClasses != null && monthClasses.TryGetValue(r.Name, out cmon))
        {
            double cs = 0;
            foreach (double v in cmon) cs += v;
            if (cs >= 1) tip += "\nClasses: " + Dur(cs) + " (not counted as study time)";
        }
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
        Dictionary<string, Dictionary<string, double>> dayKinds = App.Plus ? BlockList.DayKinds(St, day) : null;

        string sub = dt >= 1
            ? Dur(dt) + " of focus" + MidDot + Plural(list.Count, "session") + MidDot + list[0].Start.ToString("HH:mm", Inv) + " " + ND + " " + list[list.Count - 1].End.ToString("HH:mm", Inv)
            : "No study time recorded";
        Txt(sub, fSmall, p.TextDim, R(x0 + 16, 142, w - 32, 18), L);

        float y = 170, bottom = y0 + h - 30;
        // Plus: the classes of the day (counted apart), on a line above "Not studied"
        List<ClassInfo> dayClasses = new List<ClassInfo>();
        if (App.Plus && St.Classes != null)
        {
            DateTime clock = St.Clock();
            foreach (ClassInfo c in St.Classes) if (!c.Skipped && c.Start.Date == day && c.Start <= clock) dayClasses.Add(c);
        }
        if (dayClasses.Count > 0)
        {
            bottom -= 22;
            Dictionary<string, double> cper = new Dictionary<string, double>();
            List<string> cnames = new List<string>(), ctips = new List<string>();
            double call = 0;
            foreach (ClassInfo c in dayClasses)
            {
                string k = c.Course.Length > 0 ? c.Course : "Class";
                if (!cper.ContainsKey(k)) { cper[k] = 0; cnames.Add(k); }
                double cmin = Math.Max(0, ((c.End > St.Clock() ? St.Clock() : c.End) - c.Start).TotalMinutes);
                cper[k] += cmin;
                call += cmin;
                ctips.Add(k + "  " + c.Start.ToString("HH:mm", Inv) + " " + ND + " " + c.End.ToString("HH:mm", Inv) + (c.Where.Length > 0 ? "  " + c.Where : ""));
            }
            List<string> parts = new List<string>();
            foreach (string k in cnames) parts.Add(k + " " + Dur(cper[k]));
            RectangleF clr = R(x0 + 16, y0 + h - 50, w - 32, 18);
            Gfx.Fill(g, SegColor("class"), new RectangleF(clr.X, clr.Y + X(5), X(8), X(8)), X(2));
            string ctext = cnames.Count == 1 ? "Class: " + parts[0] : "Classes " + Dur(call) + ": " + string.Join(", ", parts.ToArray());
            Txt(ctext, fTiny, p.TextDim, new RectangleF(clr.X + X(14), clr.Y, clr.Width - X(14), clr.Height), L);
            AddTip(clr, "Classes on " + day.ToString("ddd d MMM", Inv) + " (not counted as study time):\n" + string.Join("\n", ctips.ToArray()));
        }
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
            // Plus: what you did for it that day (from the blocks you logged)
            Dictionary<string, double> kindMin;
            if (dayKinds != null && dayKinds.TryGetValue(n, out kindMin))
            {
                List<KeyValuePair<string, double>> ks = new List<KeyValuePair<string, double>>();
                foreach (KeyValuePair<string, double> kv in kindMin) if (kv.Key.Length > 0 && kv.Value >= 1) ks.Add(kv);
                ks.Sort(delegate(KeyValuePair<string, double> a, KeyValuePair<string, double> b) { return b.Value.CompareTo(a.Value); });
                if (ks.Count > 0)
                {
                    List<string> parts = new List<string>();
                    foreach (KeyValuePair<string, double> kv in ks) parts.Add(BlockList.KindShortName(kv.Key) + " " + Dur(kv.Value));
                    float nx = X(x0 + 30) + Gfx.Measure(g, CourseName(n), fLabel).Width + X(10);
                    float nr = X(x0 + w - 16) - rs.Width - X(50);
                    if (nr - nx > X(40))
                    {
                        RectangleF kr = new RectangleF(nx, X(y), nr - nx, X(22));
                        Txt(string.Join(MidDot, parts.ToArray()), fTiny, p.TextFaint, kr, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                        AddTip(kr, CourseName(n) + ", what you did:\n" + string.Join("\n", parts.ToArray()));
                    }
                }
            }
            Txt(right, fButton, p.Text, R(x0 + w - 16 - 90, y, 90, 22), RT);
            Txt(string.Format(Inv, "{0:0}%", 100 * per[n] / Math.Max(1, dt)), fTiny, p.TextFaint,
                new RectangleF(X(x0 + w - 16) - rs.Width - X(46), X(y), X(40), X(22)), RT);
            Gfx.Fill(g, p.Track, R(x0 + 30, y + 23, w - 46, 5), X(2.5f));
            Gfx.Fill(g, col, R(x0 + 30, y + 23, Math.Max(5f, (w - 46) * (float)(per[n] / Math.Max(1, dt))), 5), X(2.5f));
            for (int j = 0; j < chips.Count; j++)
            {
                RectangleF cr = chips[j];
                string cid = "sess" + k.ToString(Inv) + "_" + j.ToString(Inv);
                bool hov = App.Plus ? HoverId == cid : cr.Contains(Mouse);
                Gfx.Fill(g, hov ? Theme.Blend(p.Surface2, p.Text, 0.08) : p.Surface2, cr, X(5));
                Txt(chipText[j], fTiny, p.TextDim, cr, C);
                string stip = string.Format(Inv, "{0}: {1:HH:mm} - {2:HH:mm}, {3} of focus", CourseName(n), mine[j].Start, mine[j].End, Dur(mine[j].Min));
                if (App.Plus)
                {
                    // Plus: click to move it to another course
                    AddHit(cr, cid, "ui:session", mine[j].Start.ToString("s", Inv) + "|" + mine[j].End.ToString("s", Inv) + "|" + n);
                    stip += "\nClick to move it to another course";
                }
                AddTip(cr, stip);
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

        Dictionary<string, double[]> cls = MonthClasses(month, nd);   // Plus: class time per course and day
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
            double[] cm = null;
            if (App.Plus) cls.TryGetValue(r.Name, out cm);
            for (int i = 0; i < nd; i++)
            {
                DateTime d = month.AddDays(i);
                RectangleF cell = R(gx + i * cw + 1.5f, y + 1, cw - 3, rh - 2);
                bool open = false;
                string due = App.Plus ? DueTip(r.Name, d, out open) : null;
                if (d > today)
                {
                    if (due == null) continue;
                    Gfx.Fill(g, Theme.Blend(p.Surface, open ? p.Nudge : p.Break, 0.16), cell, X(3));
                    DueFlag(cell, open);
                    AddTip(cell, due);
                    continue;
                }
                double m = r.PerDay[i];
                double cmin = cm == null ? 0 : cm[i];
                string extra = (cmin >= 1 ? "\nClass: " + Dur(cmin) + " (apart from study time)" : "") + (due != null ? "\n" + due : "");
                if (m < 1)
                {
                    Gfx.Fill(g, Theme.Blend(p.Surface, p.Track, 0.6), cell, X(3));
                    if (due != null) DueFlag(cell, open);
                    if (extra.Length > 0) AddTip(cell, string.Format(Inv, "{0}, {1:ddd d MMM}: no study time", CourseName(r.Name), d) + extra);
                    continue;
                }
                Color c = Theme.Blend(p.Track, col, 0.35 + 0.65 * Math.Min(1, m / 120));
                Gfx.Fill(g, c, cell, X(3));
                string t = (m / 60).ToString("0.0", Inv);
                if (m >= 6 && Gfx.Measure(g, t, fTiny).Width <= cell.Width - X(1)) Txt(t, fTiny, OnColor(c), cell, C);
                if (due != null) DueFlag(cell, open);
                AddTip(cell, string.Format(Inv, "{0}, {1:ddd d MMM}: {2} ({3})", CourseName(r.Name), d, Dur(m), Plural(r.PiecesPerDay[i], "session")) + extra);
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

    // Plus: class minutes per course for each day of the month (classes you said you were not in don't count).
    Dictionary<string, double[]> MonthClasses(DateTime month, int nd)
    {
        Dictionary<string, double[]> per = new Dictionary<string, double[]>();
        if (!App.Plus || St.Classes == null) return per;
        DateTime end = month.AddDays(nd), clock = St.Clock();
        foreach (ClassInfo c in St.Classes)
        {
            if (c.Skipped || c.Start < month || c.Start >= end || c.Start > clock) continue;
            double[] a;
            if (!per.TryGetValue(c.Course ?? "", out a)) { a = new double[nd]; per[c.Course ?? ""] = a; }
            DateTime e = c.End > clock ? clock : c.End;
            a[(c.Start.Date - month).Days] += Math.Max(0, (e - c.Start).TotalMinutes);
        }
        return per;
    }

    // Plus: the deadlines of a course due on a day, as tooltip lines (null if none); open = one is not done.
    string DueTip(string course, DateTime day, out bool open)
    {
        open = false;
        if (string.IsNullOrEmpty(course) || St.Deadlines == null) return null;
        List<string> lines = null;
        foreach (DeadlineInfo d in St.Deadlines)
        {
            if (d.Course != course || d.Due.Date != day) continue;
            if (lines == null) lines = new List<string>();
            lines.Add((d.IsDone ? Check + " " : "Due: ") + d.Title + (d.HasTime ? " (" + d.Due.ToString("HH:mm", Inv) + ")" : ""));
            if (!d.IsDone) open = true;
        }
        if (lines == null) return null;
        return string.Join("\n", lines.ToArray());
    }

    // A small corner flag on a day with a deadline (orange: open, green: done).
    void DueFlag(RectangleF cell, bool open)
    {
        float s = Math.Min(cell.Height * 0.5f, X(9));
        PointF[] tri = { new PointF(cell.Right - s, cell.Y), new PointF(cell.Right, cell.Y), new PointF(cell.Right, cell.Y + s) };
        using (SolidBrush b = new SolidBrush(open ? p.Nudge : p.Break)) { g.FillPolygon(b, tri); }
    }

    string DayBreakdown(DateTime d, int i, List<CourseRow> rows, double dayTotal)
    {
        if (dayTotal < 1) return d.ToString("ddd d MMM", Inv) + ": no study time";
        List<string> bits = new List<string>();
        foreach (CourseRow r in rows) if (r.PerDay[i] >= 1) bits.Add(CourseName(r.Name) + " " + Dur(r.PerDay[i]));
        return d.ToString("ddd d MMM", Inv) + ": " + Dur(dayTotal) + "\n" + string.Join("\n", bits.ToArray());
    }

}
