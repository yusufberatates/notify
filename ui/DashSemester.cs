// Plus: draws the Semester page: deadlines, spaced review, the semester with its classes and
// archived courses.
// Part of Study Tracker (compiled at startup with Add-Type, all files in ui\ together).
// Keep this file ASCII-only: Windows PowerShell 5.1 may read it with the ANSI code page.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

public partial class DashPainter
{
    public bool SemesterView;                                 // Plus: the Semester page
    public RectangleF DlTitleBox, DlDateBox, RevTopicBox, SemNameBox, SemStartBox, SemEndBox;
    public string DlCourse, RevCourse;                        // course for a new deadline / topic (null = the current one)
    public string DlHint, RevHint, SemHint;                   // a problem with what was typed
    public bool SemEdit;                                      // the semester's name and dates are being changed

    static readonly string Check = ((char)0x2713).ToString();

    public static Bitmap RenderSemester(DashState st, float scale, Point mouse, string hover, bool edit)
    {
        using (DashPainter dp = new DashPainter())
        {
            dp.St = st; dp.S = scale; dp.SemesterView = true; dp.Mouse = mouse; dp.HoverId = hover; dp.PreviewText = true; dp.SemEdit = edit;
            Size size = new Size((int)Math.Round(W * scale), (int)Math.Round(H * scale));
            return Offscreen.Paint(size, delegate(Graphics gr) { dp.Draw(gr, size); });
        }
    }

    // "Mon 09:40" sorts by weekday from Monday, then time
    static int SlotOrder(string slot)
    {
        string[] days = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
        int d = Array.IndexOf(days, slot.Length >= 3 ? slot.Substring(0, 3) : "");
        int h = 0, m = 0;
        if (slot.Length >= 9) { int.TryParse(slot.Substring(4, 2), out h); int.TryParse(slot.Substring(7, 2), out m); }
        return (d < 0 ? 7 : d) * 1440 + h * 60 + m;
    }

    public string NewDeadlineCourse { get { return DlCourse ?? (St == null ? "" : St.Subject ?? ""); } }
    public string NewReviewCourse { get { return RevCourse ?? (St == null ? "" : St.Subject ?? ""); } }

    void DrawSemester()
    {
        DrawDeadlines(24, 72, 452, 640);
        DrawReviews(488, 72, 468, 316);
        DrawSemesterCard(488, 400, 468, 312);
    }

    // "Tomorrow", "Fri, in 3 days", "Fri 26 Dec", "2 days late"
    public static string DueText(DeadlineInfo d, DateTime today)
    {
        int days = (int)Math.Round((d.Due.Date - today.Date).TotalDays);
        string time = d.HasTime ? " " + d.Due.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
        if (days < 0) return days == -1 ? "1 day late" : (-days).ToString(CultureInfo.InvariantCulture) + " days late";
        if (days == 0) return "Today" + time;
        if (days == 1) return "Tomorrow" + time;
        if (days < 7) return d.Due.ToString("ddd", CultureInfo.InvariantCulture) + time + ", in " + days.ToString(CultureInfo.InvariantCulture) + " days";
        return d.Due.ToString("ddd d MMM", CultureInfo.InvariantCulture) + time;
    }

    // A pill with the course for a new item and a small arrow (click: pick another).
    void CoursePickPill(float x, float y, float w, string id, string action, string course)
    {
        RectangleF r = R(x, y, w, 34);
        bool hov = HoverId == id;
        Gfx.Fill(g, hov ? Theme.Blend(p.Surface2, p.Text, 0.08) : p.Surface2, r, X(8));
        bool none = string.IsNullOrEmpty(course);
        using (SolidBrush b = new SolidBrush(none ? p.TextFaint : SubjectColor(course))) { g.FillEllipse(b, r.X + X(10), r.Y + r.Height / 2 - X(3.5f), X(7), X(7)); }
        Txt(none ? "Course" : course, fSmall, none ? p.TextFaint : p.Text, new RectangleF(r.X + X(22), r.Y, r.Width - X(38), r.Height), L);
        Chevron(new PointF(r.Right - X(12), r.Y + r.Height / 2), p.TextDim);
        AddHit(r, id, action, "");
        AddTip(r, "Course (click to pick another)");
    }

    // A round check box: done (filled) or not.
    void CheckCircle(RectangleF r, bool done, Color ring, string id, string action, string arg, string tip)
    {
        bool hov = HoverId == id;
        if (done)
        {
            Gfx.Fill(g, p.Break, r, r.Height / 2);
            Txt(Check, fTinyBold, Color.White, r, C);
        }
        else
        {
            if (hov) Gfx.Fill(g, Theme.Blend(p.Surface, ring, 0.18), r, r.Height / 2);
            using (Pen pen = new Pen(ring, X(1.5f))) { g.DrawEllipse(pen, r.X + X(1), r.Y + X(1), r.Width - X(2), r.Height - X(2)); }
        }
        AddHit(r, id, action, arg);
        if (!string.IsNullOrEmpty(tip)) AddTip(r, tip);
    }

    // ---- deadlines: add one, then the open ones by due date and the ones done lately
    void DrawDeadlines(float x0, float y0, float w, float h)
    {
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        Section("DEADLINES", x0 + 16, y0 + 14);
        DateTime today = St.DayStart.Date;
        List<DeadlineInfo> open = new List<DeadlineInfo>(), done = new List<DeadlineInfo>();
        foreach (DeadlineInfo d in St.Deadlines)
        {
            if (!d.IsDone) open.Add(d);
            else if ((today - d.Done.Date).TotalDays <= 14) done.Add(d);
        }
        open.Sort(delegate(DeadlineInfo a, DeadlineInfo b) { return a.Due.CompareTo(b.Due); });
        done.Sort(delegate(DeadlineInfo a, DeadlineInfo b) { return b.Done.CompareTo(a.Done); });
        string head = open.Count == 0 ? "Nothing due" : open.Count.ToString(Inv) + " open" + MidDot + "next: " + DueText(open[0], today);
        Txt(head, fTiny, p.TextFaint, R(x0 + 120, y0 + 14, w - 136, 16), RT);

        float ay = y0 + 40;
        CoursePickPill(x0 + 16, ay, 96, "dlcourse", "ui:dlcourse", NewDeadlineCourse);
        DlTitleBox = InputBox(x0 + 118, ay, 172, "Problem set 5", "dltitle");
        DlDateBox = InputBox(x0 + 296, ay, 86, "Due 19.12", "dldate");
        Btn("dladd", "ui:dladd", "", R(x0 + 388, ay, 48, 34), "Add", true, p.Focus, "Add this deadline (Enter)");
        if (!string.IsNullOrEmpty(DlHint)) Txt(DlHint, fTiny, p.Nudge, R(x0 + 118, ay + 36, w - 134, 18), L);
        else Txt("A reminder 2 days before and on the day. With a time: 19.12 17:00", fTiny, p.TextFaint, R(x0 + 16, ay + 36, w - 32, 18), L);

        float y = ay + 64, bottom = y0 + h - 12;
        List<DeadlineInfo> rows = new List<DeadlineInfo>(open);
        rows.AddRange(done);
        if (rows.Count == 0)
        {
            Txt("No deadlines yet. Add one above, or import them with", fSmall, p.TextFaint, R(x0 + 16, y + 40, w - 32, 20), C);
            Txt("your timetable (.ics file, on the right).", fSmall, p.TextFaint, R(x0 + 16, y + 60, w - 32, 20), C);
            return;
        }
        int shown = 0;
        foreach (DeadlineInfo d in rows)
        {
            if (y + 40 > bottom) break;
            DrawDeadlineRow(d, x0, y, w, today);
            y += 40;
            shown++;
        }
        if (shown < rows.Count) Txt("+" + (rows.Count - shown).ToString(Inv) + " more", fSmall, p.TextDim, R(x0 + 16, bottom - 18, w - 32, 18), L);
    }

    void DrawDeadlineRow(DeadlineInfo d, float x0, float y, float w, DateTime today)
    {
        RectangleF row = R(x0 + 8, y, w - 16, 38);
        string rid = "dlr" + d.Id;
        if (HoverId == rid || HoverId == "dlc" + d.Id) Gfx.Fill(g, p.Surface2, row, X(8));
        AddHit(row, rid, "ui:dlmenu", d.Id);
        int days = (int)Math.Round((d.Due.Date - today).TotalDays);
        bool late = !d.IsDone && days < 0, soon = !d.IsDone && days >= 0 && days <= 2;
        CheckCircle(R(x0 + 18, y + 9, 20, 20), d.IsDone, late || soon ? p.Nudge : p.TextFaint, "dlc" + d.Id, "dldone", d.Id + "|" + (d.IsDone ? "0" : "1"),
            d.IsDone ? "Done " + d.Done.ToString("ddd d MMM", Inv) + " (click: not done)" : "Mark it done");
        Color col = string.IsNullOrEmpty(d.Course) ? p.TextFaint : SubjectColor(d.Course);
        Dot(x0 + 48, y + 15, 8, d.IsDone ? Theme.Blend(p.Surface, col, 0.45) : col);
        Txt(string.IsNullOrEmpty(d.Course) ? "-" : d.Course, fSmall, p.TextDim, R(x0 + 60, y, 74, 38), L);
        Txt(d.Title, fLabel, d.IsDone ? p.TextFaint : p.Text, R(x0 + 138, y, w - 138 - 138, 38), L);
        string due = d.IsDone ? "done " + d.Done.ToString("ddd", Inv) : DueText(d, today);
        Txt(due, d.IsDone ? fSmall : (late || days == 0 ? fTinyBold : fSmall), d.IsDone ? p.TextFaint : (late || soon ? p.Nudge : p.TextDim), R(x0 + w - 150, y, 132, 38), RT);
        AddTip(row, (string.IsNullOrEmpty(d.Course) ? "" : d.Course + ": ") + d.Title + "\nDue " + d.Due.ToString(d.HasTime ? "dddd d MMMM HH:mm" : "dddd d MMMM", Inv)
            + (d.IsDone ? "\nDone " + d.Done.ToString("ddd d MMM", Inv) : "") + "\nClick for more");
    }

    // ---- spaced review: add a topic, then the ones due (and the next ones)
    void DrawReviews(float x0, float y0, float w, float h)
    {
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        Section("SPACED REVIEW", x0 + 16, y0 + 14);
        DateTime today = St.DayStart.Date;
        List<ReviewInfo> due = new List<ReviewInfo>(), next = new List<ReviewInfo>();
        string days = "1, 3, 7, 21";
        foreach (ReviewInfo r in St.Reviews)
        {
            if (r.Days.Length > 0) { List<string> ds = new List<string>(); foreach (int d in r.Days) ds.Add(d.ToString(Inv)); days = string.Join(", ", ds.ToArray()); }
            if (r.NextIndex < 0) continue;
            if (r.NextDue.Date <= today) due.Add(r); else next.Add(r);
        }
        due.Sort(delegate(ReviewInfo a, ReviewInfo b) { return a.NextDue.CompareTo(b.NextDue); });
        next.Sort(delegate(ReviewInfo a, ReviewInfo b) { return a.NextDue.CompareTo(b.NextDue); });
        Txt((due.Count > 0 ? Plural(due.Count, "topic") + " due" + MidDot : "") + "review on day " + days, fTiny, due.Count > 0 ? p.Nudge : p.TextFaint, R(x0 + 140, y0 + 14, w - 156, 16), RT);

        float ay = y0 + 40;
        CoursePickPill(x0 + 16, ay, 96, "revcourse", "ui:revcourse", NewReviewCourse);
        RevTopicBox = InputBox(x0 + 118, ay, w - 118 - 70, "A topic you studied, like Green functions", "revtopic");
        Btn("revadd", "ui:revadd", "", R(x0 + w - 64, ay, 48, 34), "Add", true, p.Focus, "Add it: reviews on day " + days + " from today");
        if (!string.IsNullOrEmpty(RevHint)) Txt(RevHint, fTiny, p.Nudge, R(x0 + 118, ay + 36, w - 134, 16), L);

        float y = ay + 54, bottom = y0 + h - 10;
        List<ReviewInfo> rows = new List<ReviewInfo>(due);
        rows.AddRange(next);
        if (rows.Count == 0)
        {
            Txt("After you study a topic, add it here (or press Review later", fSmall, p.TextFaint, R(x0 + 16, y + 36, w - 32, 20), C);
            Txt("on the Blocks page). A reminder comes on each review day.", fSmall, p.TextFaint, R(x0 + 16, y + 56, w - 32, 20), C);
            return;
        }
        int shown = 0;
        foreach (ReviewInfo r in rows)
        {
            if (y + 32 > bottom) break;
            DrawReviewRow(r, x0, y, w, today);
            y += 32;
            shown++;
        }
        if (shown < rows.Count) Txt("+" + (rows.Count - shown).ToString(Inv) + " more", fTiny, p.TextDim, R(x0 + w - 120, y0 + h - 22, 104, 16), RT);
    }

    void DrawReviewRow(ReviewInfo r, float x0, float y, float w, DateTime today)
    {
        RectangleF row = R(x0 + 8, y, w - 16, 30);
        string rid = "rvr" + r.Id;
        if (HoverId == rid || HoverId == "rvc" + r.Id) Gfx.Fill(g, p.Surface2, row, X(7));
        AddHit(row, rid, "ui:revmenu", r.Id);
        int late = (int)Math.Round((today - r.NextDue.Date).TotalDays);
        bool isDue = late >= 0;
        int stage = r.NextIndex;
        if (isDue) CheckCircle(R(x0 + 18, y + 6, 18, 18), false, p.Nudge, "rvc" + r.Id, "revdone", r.Id, "Reviewed it (day " + r.Days[stage].ToString(Inv) + ")");
        else Dot(x0 + 24, y + 12, 6, p.TextFaint);
        Color col = string.IsNullOrEmpty(r.Course) ? p.TextFaint : SubjectColor(r.Course);
        Dot(x0 + 46, y + 11, 8, col);
        string label = (string.IsNullOrEmpty(r.Course) ? "" : r.Course + "  ") + r.Topic;
        Txt(label, fSmall, isDue ? p.Text : p.TextDim, R(x0 + 58, y, w - 58 - 190, 30), L);
        // the review days: done ones filled
        float sx = x0 + w - 190;
        for (int i = 0; i < r.Days.Length && i < 6; i++)
        {
            Color c = r.Done[i] ? p.Break : (i == stage && isDue ? p.Nudge : p.Track);
            Dot(sx + i * 11, y + 12, 7, c);
        }
        string when = isDue ? (late == 0 ? "today" : (late == 1 ? "1 day late" : late.ToString(Inv) + " days late"))
                            : (r.NextDue.Date == today.AddDays(1) ? "tomorrow" : r.NextDue.ToString("ddd d MMM", Inv));
        Txt(when, fSmall, isDue ? p.Nudge : p.TextDim, R(x0 + w - 116, y, 100, 30), RT);
        List<string> plan = new List<string>();
        for (int i = 0; i < r.Days.Length; i++)
            plan.Add("day " + r.Days[i].ToString(Inv) + " (" + r.Studied.AddDays(r.Days[i]).ToString("ddd d MMM", Inv) + ")" + (r.Done[i] ? " " + Check : ""));
        AddTip(row, label + "\nStudied " + r.Studied.ToString("ddd d MMM", Inv) + "\n" + string.Join("\n", plan.ToArray()) + "\nClick for more");
    }

    // ---- the semester: its dates, this week's classes, the .ics import, archived courses
    void DrawSemesterCard(float x0, float y0, float w, float h)
    {
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        string name = string.IsNullOrEmpty(St.SemesterName) ? "SEMESTER" : St.SemesterName.ToUpperInvariant();
        Section(name, x0 + 16, y0 + 14);
        DateTime today = St.DayStart.Date;
        int weeks = Math.Max(1, (int)Math.Ceiling((St.SemesterEnd - St.SemesterStart).TotalDays / 7.0));
        int week = (int)Math.Floor((today - St.SemesterStart).TotalDays / 7.0) + 1;
        string span = St.SemesterStart.ToString("d MMM", Inv) + " " + ND + " " + St.SemesterEnd.ToString("d MMM", Inv)
            + (week >= 1 && week <= weeks ? MidDot + "week " + week.ToString(Inv) + " of " + weeks.ToString(Inv) : "");
        string ct = SemEdit ? "Cancel" : "Change";
        Size cts = Gfx.Measure(g, ct, fTiny);
        RectangleF cr = new RectangleF(X(x0 + w - 16) - cts.Width - X(2), X(y0 + 13), cts.Width + X(2), X(18));
        Txt(ct, fTiny, p.Focus, cr, L);
        AddHit(cr, "semedit", "ui:semedit", "");
        AddTip(cr, SemEdit ? "Keep the semester as it is" : "Change the semester's name and dates");
        Txt(span, fTiny, p.TextFaint, new RectangleF(X(x0 + 140), X(y0 + 14), cr.X - X(x0 + 140) - X(10), X(16)), RT);

        float y = y0 + 40;
        if (SemEdit)
        {
            SemNameBox = InputBox(x0 + 16, y, 136, "Fall 2026", "semname");
            SemStartBox = InputBox(x0 + 158, y, 104, "Starts 15.09", "semstart");
            SemEndBox = InputBox(x0 + 268, y, 104, "Ends 31.01", "semend");
            Btn("semsave", "ui:semsave", "", R(x0 + w - 16 - 70, y, 70, 34), "Save", true, p.Focus, "Save the semester");
            if (!string.IsNullOrEmpty(SemHint)) Txt(SemHint, fTiny, p.Nudge, R(x0 + 16, y + 36, w - 32, 16), L);
            y += 56;
        }

        // classes this week (Monday to Sunday), counted apart from focus
        DateTime monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        DateTime sunday = monday.AddDays(7);
        double weekMin = 0;
        int weekCount = 0;
        ClassInfo nextClass = null;
        DateTime now = St.Clock();
        // the usual week per course: the weekday and time slots that come back in the weeks around now
        // (a class moved once or a holiday doesn't change it)
        Dictionary<string, Dictionary<string, int>> seen = new Dictionary<string, Dictionary<string, int>>();
        Dictionary<string, double> slotMin = new Dictionary<string, double>();
        DateTime w0 = monday.AddDays(-14), w1 = monday.AddDays(28);
        foreach (ClassInfo c in St.Classes)
        {
            if (c.Start >= monday && c.Start < sunday && !c.Skipped) { weekMin += c.Minutes; weekCount++; }
            if (c.End > now && !c.Skipped && (nextClass == null || c.Start < nextClass.Start)) nextClass = c;
            if (c.Start < w0 || c.Start >= w1) continue;
            string k = c.Course ?? "";
            string sl = c.Start.ToString("ddd HH:mm", Inv);
            if (!seen.ContainsKey(k)) seen[k] = new Dictionary<string, int>();
            int n0;
            seen[k][sl] = seen[k].TryGetValue(sl, out n0) ? n0 + 1 : 1;
            slotMin[k + "|" + sl] = (c.End - c.Start).TotalMinutes;
        }
        Dictionary<string, List<string>> slots = new Dictionary<string, List<string>>();
        Dictionary<string, double> perCourse = new Dictionary<string, double>();
        List<string> order = new List<string>();
        foreach (KeyValuePair<string, Dictionary<string, int>> kv in seen)
        {
            bool weekly = false;
            foreach (int n1 in kv.Value.Values) if (n1 >= 2) weekly = true;
            List<string> list = new List<string>();
            double m = 0;
            foreach (KeyValuePair<string, int> s in kv.Value)
                if (!weekly || s.Value >= 2) { list.Add(s.Key); m += slotMin[kv.Key + "|" + s.Key]; }
            list.Sort(delegate(string a, string b) { return SlotOrder(a).CompareTo(SlotOrder(b)); });
            slots[kv.Key] = list; perCourse[kv.Key] = m; order.Add(kv.Key);
        }
        if (St.Classes.Count == 0)
        {
            Txt("No classes yet. Download your timetable as an .ics file (from", fSmall, p.TextFaint, R(x0 + 16, y, w - 32, 20), L);
            Txt("the university portal, or a Google Calendar export .zip) and", fSmall, p.TextFaint, R(x0 + 16, y + 20, w - 32, 20), L);
            Txt("import it: class time is then counted apart from study time.", fSmall, p.TextFaint, R(x0 + 16, y + 40, w - 32, 20), L);
            y += 70;
        }
        else
        {
            string l1 = "Classes this week: " + (weekCount > 0 ? weekCount.ToString(Inv) + MidDot + Dur(weekMin) : "none");
            Txt(l1, fLabel, p.Text, R(x0 + 16, y, w - 32, 22), L);
            Txt("not counted as study time", fTiny, p.TextFaint, R(x0 + 16, y, w - 32, 22), RT);
            y += 24;
            if (nextClass != null)
            {
                int dd = (int)Math.Round((nextClass.Start.Date - now.Date).TotalDays);
                string when = dd == 0 ? "today " + nextClass.Start.ToString("HH:mm", Inv) : (dd == 1 ? "tomorrow " + nextClass.Start.ToString("HH:mm", Inv)
                    : nextClass.Start.ToString(dd < 7 ? "ddd HH:mm" : "ddd d MMM, HH:mm", Inv));
                string nt = "Next: " + (string.IsNullOrEmpty(nextClass.Course) ? nextClass.Title : nextClass.Course) + " " + when
                    + (string.IsNullOrEmpty(nextClass.Where) ? "" : MidDot + nextClass.Where);
                if (!string.IsNullOrEmpty(St.ClassNow)) nt = "Now: " + St.ClassNow + " until " + St.ClassEnd.ToString("HH:mm", Inv);
                Txt(nt, fSmall, string.IsNullOrEmpty(St.ClassNow) ? p.TextDim : p.Night, R(x0 + 16, y, w - 32, 20), L);
                y += 24;
            }
            order.Sort(delegate(string a, string b) { return perCourse[b].CompareTo(perCourse[a]); });
            int lines = 0;
            foreach (string k in order)
            {
                if (lines >= (SemEdit ? 2 : 4)) break;
                Dot(x0 + 18, y + 7, 7, string.IsNullOrEmpty(k) ? p.TextFaint : SubjectColor(k));
                Txt(string.IsNullOrEmpty(k) ? "Other" : k, fSmall, p.Text, R(x0 + 30, y, 80, 20), L);
                Txt(string.Join(", ", slots[k].ToArray()), fTiny, p.TextDim, R(x0 + 112, y, w - 112 - 110, 20), L);
                Txt(Dur(perCourse[k]) + " a week", fTiny, p.TextDim, R(x0 + w - 116, y, 100, 20), RT);
                y += 21;
                lines++;
            }
            y += 6;
        }

        // the .ics import and the review prompt after class
        float by = Math.Max(y, y0 + h - 98);
        Btn("icsimport", "ui:icsimport", "", R(x0 + 16, by, 150, 32), "Import .ics file...", false, p.Focus,
            "Your timetable or calendar as an .ics file you downloaded, or a Google Calendar export (.zip).\nNo internet needed. Titles with your course names become classes; exams and deadlines are added too.");
        SmallPill(x0 + 176, by + 1, "clsrev", "classreview", St.ClassReview ? "off" : "on", (St.ClassReview ? Check + " " : "") + "Review prompt after class", St.ClassReview, p.Focus,
            "After each class: \"Review your notes for 20 min today?\"\nClick to turn it " + (St.ClassReview ? "off" : "on"));

        // archived courses (not in your list; their time stays)
        float ay = y0 + h - 50;
        using (Pen bp = new Pen(p.Border, 1f)) { g.DrawLine(bp, X(x0 + 16), X(ay - 6), X(x0 + w - 16), X(ay - 6)); }
        float ax = x0 + 16;
        string arch = "Archive a course...";
        Size az = Gfx.Measure(g, arch, fSmall);
        RectangleF archR = R(x0 + w - 16 - az.Width / S - 4, ay + 6, az.Width / S + 4, 22);
        Txt(arch, fSmall, p.Focus, archR, L);
        AddHit(archR, "archmenu", "ui:archivemenu", "");
        AddTip(archR, "When a semester is over: its courses leave your list (and the limit of 8), and their time stays in the history");
        if (St.ArchivedCourses.Length == 0)
        {
            Txt("No archived courses", fSmall, p.TextFaint, R(ax, ay + 6, 200, 22), L);
            return;
        }
        Txt("Archived:", fSmall, p.TextDim, R(ax, ay + 6, 70, 22), L);
        ax += 72;
        float maxRight = archR.X / S - 10;
        for (int i = 0; i < St.ArchivedCourses.Length; i++)
        {
            string label = St.ArchivedCourses[i];
            float pw = Gfx.Measure(g, label, fSmall).Width / S + 24;
            if (ax + pw > maxRight) { Txt("+" + (St.ArchivedCourses.Length - i).ToString(Inv), fSmall, p.TextDim, R(ax, ay + 6, 40, 22), L); break; }
            string term = i < St.ArchivedTerms.Length ? St.ArchivedTerms[i] : "";
            ax = SmallPill(ax, ay + 2, "arc" + i.ToString(Inv), "ui:unarchive", label, label, false, p.Focus,
                label + (term.Length > 0 ? " (" + term + ")" : "") + "\nClick to bring it back to your courses");
        }
    }
}
