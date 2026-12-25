// Draws the Settings page and the tooltip.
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
    // ---------------------------------------------------- settings page
    void RowLabel(float y, string title, string sub)
    {
        Txt(title, fSetting, p.Text, R(48, y + 1, 340, 20), L);
        Txt(sub, fTiny, p.TextFaint, R(48, y + 21, 340, 16), L);
    }

    // A pill that turns a setting on and off ("on" / "off" as the argument).
    float Toggle(float x, float y, string id, string action, bool on, string text, string tip)
    {
        string label = (on ? ((char)0x2713).ToString() + " " : "") + text;
        Size ts = Gfx.Measure(g, label, fButton);
        float w = ts.Width / S + 30;
        RectangleF r = R(x, y, w, 34);
        bool hov = HoverId == id;
        Color bg = on ? (hov ? Theme.Blend(p.Focus, Color.Black, 0.12) : p.Focus) : (hov ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2);
        Gfx.Fill(g, bg, r, r.Height / 2);
        Txt(label, fButton, on ? Color.White : p.Text, r, C);
        AddHit(r, id, action, on ? "off" : "on");
        AddTip(r, tip + (on ? "\nOn: click to turn it off." : "\nOff: click to turn it on."));
        return x + w + 8;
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
        // Plus: this is the default; a course can have its own cycle (course menu)
        if (App.Plus) RowLabel(y, "Default cycle", "A course can have its own (click it in Plan or below)");
        else RowLabel(y, "Cycle", "Focus length, break length, long breaks");
        string activeCycle = App.Plus && !string.IsNullOrEmpty(St.DefaultPreset) ? St.DefaultPreset : St.PresetKey;
        float px = cx;
        for (int i = 0; i < St.PresetKeys.Length && i < St.PresetShorts.Length; i++)
            px = Pill(px, y + 3, "preset" + i.ToString(Inv), "preset", St.PresetKeys[i], St.PresetShorts[i], St.PresetKeys[i] == activeCycle);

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
        if (App.Plus) RowLabel(y, "Courses", "Click one: use, rename, merge, weekly target, cycle");
        else RowLabel(y, "Subjects", "Click one to use, rename or merge it");
        string[] subs = St.Subjects ?? new string[0];
        string[] olds = St.OldSubjects ?? new string[0];
        string noun = App.Plus ? "course" : "subject";
        if (subs.Length < 8 || RenameFrom != null) SubjectBox = InputBox(cx, y + 3, 170, RenameFrom != null ? "New name for " + RenameFrom : "Add a " + noun + ", Enter", "subject");
        else Txt("8 " + noun + "s (the most)", fSmall, p.TextFaint, R(cx, y + 3, 170, 34), L);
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

        if (App.Plus)
        {
            // Plus: exams are on the Plan page; here, whether a block asks for its course
            y += rowH;
            RowLabel(y, "During focus", "Course buttons at the start; a nudge for YouTube, games...");
            float ax = Toggle(cx, y + 3, "askc", "askcourse", St.AskCourse, "Ask for the course", "The focus popup gets a button for each course,\nso the block counts for the right one.");
            Toggle(ax, y + 3, "dwarn", "distractwarn", St.DistractWarn, "Distracting-app nudge",
                "A quiet nudge when YouTube, Instagram, Netflix, a game...\nis in front for a minute during focus (counted as a distraction).\nThe list is distractingApps in config.json.");
            y += rowH + 4;
            float plx = Link(48, y, "lk0", "openstats", "Open stats in Excel (a copy)");
            plx = Link(plx + 28, y, "lk1", "editconfig", "Edit config.json (advanced)");
            if (St.HasImportSource)
            {
                float ix = plx + 28;
                plx = Link(ix, y, "lk2", "importlite", "Import new time from Lite");
                AddTip(R(ix, y, plx - ix, 20), "Adds what Study Tracker Lite recorded since the last import.\nThe app restarts for it (your block goes on).");
            }
            return;
        }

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
