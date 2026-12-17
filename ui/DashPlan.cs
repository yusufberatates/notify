// Plus: draws the Plan page: exams with their study progress, today's plan, this week per course.
// Part of Study Tracker (compiled at startup with Add-Type, all files in ui\ together).
// Keep this file ASCII-only: Windows PowerShell 5.1 may read it with the ANSI code page.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

public partial class DashPainter
{
    void DrawPlan()
    {
        DrawPlanExams(Planner.Exams(St));
        DrawPlanToday();
        DrawPlanWeek();
    }

    static string InDays(int d) { return d <= 0 ? "today" : (d == 1 ? "tomorrow" : "in " + d.ToString(Inv) + " days"); }

    public string PresetName(string key)
    {
        if (St.PresetKeys != null && St.PresetShorts != null)
            for (int i = 0; i < St.PresetKeys.Length && i < St.PresetShorts.Length; i++) if (St.PresetKeys[i] == key) return St.PresetShorts[i];
        return key ?? "";
    }

    void Dot(float x, float y, float d, Color c)
    {
        using (SolidBrush b = new SolidBrush(c)) { g.FillEllipse(b, X(x), X(y), X(d), X(d)); }
    }

    // ---- exams: each one's course, date and how much of its study target is done
    void DrawPlanExams(List<ExamPlan> all)
    {
        float x0 = 24, y0 = 72, w = 520, h = 640;
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        Section("EXAMS", x0 + 16, y0 + 14);
        Txt("Study time for each exam counts from 4 weeks before it", fTiny, p.TextFaint, R(x0 + 16, y0 + 14, w - 32, 16), RT);

        List<ExamPlan> up = new List<ExamPlan>();
        foreach (ExamPlan e in all) if (e.DaysLeft >= 0) up.Add(e);
        float y = y0 + 40, rowH = 62, addY = y0 + h - 52;
        int fit = (int)((addY - 26 - y) / rowH);
        if (up.Count == 0)
        {
            Txt("No exams coming up.", fLabel, p.TextDim, R(x0 + 16, y + 40, w - 32, 22), C);
            Txt("Add one below. It counts the course with the same name (PHYS 210 is PHYS210).", fSmall, p.TextFaint, R(x0 + 16, y + 64, w - 32, 20), C);
        }
        for (int i = 0; i < up.Count && i < fit; i++)
        {
            ExamPlan e = up[i];
            string id = "exam" + i.ToString(Inv);
            RectangleF row = R(x0 + 6, y, w - 12, rowH - 6);
            if (HoverId == id) Gfx.Fill(g, Theme.Blend(p.Surface, p.Text, p.Dark ? 0.06 : 0.04), row, X(10));
            Color col = e.Linked ? SubjectColor(e.Course) : p.TextFaint;
            if (e.Linked) Dot(x0 + 18, y + 11, 9, col);
            else using (Pen pen = new Pen(p.TextFaint, X(1.3f))) { g.DrawEllipse(pen, X(x0 + 18.5f), X(y + 11.5f), X(8), X(8)); }
            Txt(e.Name, fSetting, p.Text, R(x0 + 34, y + 3, 250, 22), L);
            string when = e.Date.ToString("ddd d MMM", Inv) + MidDot + InDays(e.DaysLeft);
            Txt(when, e.DaysLeft <= 7 ? fTinyBold : fTiny, e.DaysLeft <= 7 ? p.Nudge : p.TextDim, R(x0 + 34, y + 25, 250, 16), L);
            string counts = !e.Linked ? "No course linked"
                : string.Format(Inv, "{0} time {1} {2:ddd d MMM}", e.Course, e.Started ? "since" : "from", e.PrepFrom);
            Txt(counts, fTiny, p.TextFaint, R(x0 + 34, y + 40, 250, 14), L);

            float rx = x0 + 292, rw = w - 292 - 22;
            string tip;
            if (e.Linked)
            {
                bool done = e.LeftMin < 1;
                Txt(Dur(e.DoneMin) + " of " + Dur(e.TargetMin), fButton, p.Text, R(rx, y + 3, rw, 20), RT);
                Bar(R(rx, y + 27, rw, 6), e.DoneMin / Math.Max(1, e.TargetMin), col);
                string cap = done ? "Target reached"
                    : (e.DaysLeft <= 0 ? Dur(e.LeftMin) + " left today"
                    : (e.Started ? Dur(e.PerDayMin) + " a day" + MidDot + Dur(e.LeftMin) + " left"
                    : string.Format(Inv, "{0} a day from {1:d MMM}", Dur(e.PerDayMin), e.PrepFrom)));
                Txt(cap, done ? fTinyBold : fTiny, done ? p.Break : p.TextFaint, R(rx, y + 37, rw, 16), RT);
                tip = string.Format(Inv, "{0}, {1:dddd d MMMM} ({2})\nCounts {3} from {4:ddd d MMM}: {5} of the {6} target{7}",
                    e.Name, e.Date, InDays(e.DaysLeft), e.Course, e.PrepFrom, Dur(e.DoneMin), Dur(e.TargetMin), e.TargetSet ? "" : " (default)");
                if (!done) tip += e.Started ? string.Format(Inv, "\n{0} left: {1} a day until the exam", Dur(e.LeftMin), Dur(e.PerDayMin))
                                            : string.Format(Inv, "\nStarts {0:ddd d MMM}: {1} a day then", e.PrepFrom, Dur(e.PerDayMin));
            }
            else
            {
                Txt("Not counted", fSmall, p.TextFaint, R(rx, y + 3, rw, 20), RT);
                Txt("Click to pick its course", fTiny, p.TextFaint, R(rx, y + 27, rw, 16), RT);
                tip = e.Name + "\nNo course has this name. Click to pick the course it counts.";
            }
            AddHit(row, id, "ui:exammenu", e.Key);
            AddTip(row, tip + "\nClick: study target, course, remove");
            y += rowH;
        }
        if (up.Count > fit) Txt("+" + (up.Count - fit).ToString(Inv) + " more later", fSmall, p.TextFaint, R(x0 + 16, y, w - 32, 20), L);

        // add an exam
        if (!string.IsNullOrEmpty(ExamHint)) Txt(ExamHint, fTiny, p.Nudge, R(x0 + 16, addY - 20, w - 32, 16), L);
        ExamNameBox = InputBox(x0 + 16, addY, 210, "Exam name, like PHYS 210", "examname");
        ExamDateBox = InputBox(x0 + 234, addY, 120, "Date, like 28.12", "examdate");
        Btn("examadd", "ui:examadd", "", R(x0 + 362, addY, 70, 34), "Add", true, p.Focus, "Add this exam");
    }

    // ---- today's plan: what the exams and the weekly targets ask of today
    void DrawPlanToday()
    {
        float x0 = 556, y0 = 72, w = 400, h = 316;
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        Section("TODAY'S PLAN", x0 + 16, y0 + 14);
        List<TodayItem> items = Planner.TodayPlan(St);
        double need = 0, done = 0;
        foreach (TodayItem t in items) { need += t.NeedMin; done += Math.Min(t.DoneMin, t.NeedMin); }
        if (items.Count > 0) Txt(Dur(done) + " of " + Dur(need), fSmall, p.TextDim, R(x0 + 16, y0 + 12, w - 32, 20), RT);

        float y = y0 + 40, rowH = 48, bottom = y0 + h - 56;
        if (items.Count == 0)
        {
            Txt("Nothing planned for today.", fLabel, p.TextDim, R(x0 + 16, y + 40, w - 32, 22), C);
            Txt("Exams linked to a course and weekly targets", fSmall, p.TextFaint, R(x0 + 16, y + 64, w - 32, 20), C);
            Txt("(click a course below) make the plan.", fSmall, p.TextFaint, R(x0 + 16, y + 84, w - 32, 20), C);
        }
        int shown = 0;
        foreach (TodayItem t in items)
        {
            if (y + rowH > bottom) break;
            string id = "today" + shown.ToString(Inv);
            RectangleF row = R(x0 + 6, y, w - 12, rowH - 4);
            if (HoverId == id) Gfx.Fill(g, Theme.Blend(p.Surface, p.Text, p.Dark ? 0.06 : 0.04), row, X(10));
            Color col = SubjectColor(t.Course);
            Dot(x0 + 18, y + 10, 9, col);
            Txt(t.Course, fSetting, p.Text, R(x0 + 34, y + 2, 170, 22), L);
            bool ok = t.LeftMin < 1;
            Txt(ok ? "Done" : Dur(t.LeftMin) + " left", ok ? fTinyBold : fButton, ok ? p.Break : p.Text, R(x0 + 200, y + 2, w - 200 - 22, 22), RT);
            Bar(R(x0 + 34, y + 27, w - 34 - 22, 5), t.DoneMin / Math.Max(1, t.NeedMin), col);
            Txt(t.Why + MidDot + Dur(t.DoneMin) + " of " + Dur(t.NeedMin), fTiny, p.TextFaint, R(x0 + 34, y + 33, w - 34 - 22, 14), L);
            bool current = t.Course == St.Subject;
            if (!current) AddHit(row, id, "subject", t.Course);
            AddTip(row, string.Format(Inv, "{0} today: {1} of {2} ({3})", t.Course, Dur(t.DoneMin), Dur(t.NeedMin), t.Why)
                + (current ? "\nYou are on this course now" : "\nClick to switch to it"));
            y += rowH;
            shown++;
        }
        if (shown < items.Count) Txt("+" + (items.Count - shown).ToString(Inv) + " more", fSmall, p.TextFaint, R(x0 + 34, y, 200, 18), L);

        // what to study next
        string why;
        TodayItem sug = Planner.SuggestItem(St, out why);
        string next = sug == null ? "" : sug.Course;
        float ny = y0 + h - 46;
        using (Pen sep = new Pen(p.Border, 1f)) { g.DrawLine(sep, X(x0 + 16), X(ny - 6), X(x0 + w - 16), X(ny - 6)); }
        if (next.Length == 0)
        {
            Txt(items.Count > 0 && done >= need - 1 ? "Today's plan is done." : "No suggestion right now.", fSmall, p.TextFaint, R(x0 + 16, ny, w - 32, 34), L);
            return;
        }
        Txt("NEXT", fSection, p.TextFaint, R(x0 + 16, ny, 50, 34), L);
        Dot(x0 + 58, ny + 13, 8, SubjectColor(next));
        bool on = next == St.Subject;
        float pillW = on ? 0 : 76;
        Txt(next + "  " + why, fSmall, p.Text, R(x0 + 72, ny, w - 72 - 16 - pillW - 8, 34), L);
        if (on) return;
        RectangleF pr = R(x0 + w - 16 - pillW, ny + 3, pillW, 28);
        bool hov = HoverId == "plannext";
        Gfx.Fill(g, hov ? Theme.Blend(p.Focus, Color.White, 0.14) : p.Focus, pr, pr.Height / 2);
        Txt("Switch", fButton, Color.White, pr, C);
        AddHit(pr, "plannext", "subject", next);
        AddTip(pr, "Study " + next + " now (the course of your focus time)");
    }

    // ---- this week: each course against its weekly target
    void DrawPlanWeek()
    {
        float x0 = 556, y0 = 400, w = 400, h = 312;
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        Section("THIS WEEK", x0 + 16, y0 + 14);
        DateTime today = St.DayStart.Date;
        DateTime monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        Txt(monday.ToString("ddd d", Inv) + " " + ND + " " + monday.AddDays(6).ToString("ddd d MMM", Inv), fSmall, p.TextDim, R(x0 + 16, y0 + 12, w - 32, 20), RT);

        List<CourseWeek> list = Planner.Week(St);
        if (list.Count == 0)
        {
            Txt("Add your courses in Settings.", fLabel, p.TextDim, R(x0 + 16, y0 + 120, w - 32, 22), C);
            return;
        }
        float top = y0 + 40, avail = h - 40 - 30;
        float rowH = Math.Min(44f, avail / list.Count);
        bool roomy = rowH >= 40;
        for (int i = 0; i < list.Count; i++)
        {
            CourseWeek cw = list[i];
            float y = top + i * rowH;
            string id = "week" + i.ToString(Inv);
            RectangleF row = R(x0 + 6, y, w - 12, rowH - 3);
            if (HoverId == id) Gfx.Fill(g, Theme.Blend(p.Surface, p.Text, p.Dark ? 0.06 : 0.04), row, X(8));
            Color col = SubjectColor(cw.Course);
            Dot(x0 + 18, y + 8, 9, col);
            Txt(cw.Course, fLabel, p.Text, R(x0 + 34, y, 160, 24), L);
            string own = (St.CoursePresets != null && i < St.CoursePresets.Length) ? St.CoursePresets[i] ?? "" : "";
            string right = cw.TargetMin > 0 ? Dur(cw.DoneMin) + " of " + Dur(cw.TargetMin) : Dur(cw.DoneMin);
            Txt(right, fButton, cw.TargetMin > 0 && cw.DoneMin >= cw.TargetMin ? p.Break : p.Text, R(x0 + 190, y, w - 190 - 22, 24), RT);
            if (cw.TargetMin > 0) Bar(R(x0 + 34, y + 25, w - 34 - 22, 5), cw.DoneMin / cw.TargetMin, col);
            else if (roomy) Txt("no weekly target", fTiny, p.TextFaint, R(x0 + 34, y + 22, 160, 14), L);
            if (own.Length > 0 && roomy)
            {
                string ct = "cycle " + PresetName(own);
                Txt(ct, fTiny, p.TextFaint, R(x0 + 34, y + (cw.TargetMin > 0 ? 30 : 22), w - 34 - 22, 14), cw.TargetMin > 0 ? L : RT);
            }
            string tip = cw.TargetMin > 0
                ? string.Format(Inv, "{0} this week: {1} of {2} ({3:0}%)", cw.Course, Dur(cw.DoneMin), Dur(cw.TargetMin), 100 * cw.DoneMin / cw.TargetMin)
                : string.Format(Inv, "{0} this week: {1}", cw.Course, Dur(cw.DoneMin));
            if (own.Length > 0) tip += "\nOwn cycle: " + PresetName(own);
            AddHit(row, id, "ui:subjectchip", cw.Course);
            AddTip(row, tip + "\nClick: weekly target, cycle, rename");
        }
        Txt("Click a course to set its weekly target or its own cycle", fTiny, p.TextFaint, R(x0 + 16, y0 + h - 26, w - 32, 16), L);
    }
}
