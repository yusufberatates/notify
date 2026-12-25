// Plus: draws the Blocks page: the block you are in (or one you pick) with its goal, what you did,
// focus rating and distractions; the blocks of a day; and the week's numbers.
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
    public bool BlocksView;                                   // Plus: the Blocks page
    public DateTime BlockDay = DateTime.MinValue;             // day shown (MinValue = today)
    public string BlockSel = "";                              // block picked in the list ("" = the one to log now)
    public RectangleF BlockGoalBox, BlockCountBox, BlockNoteBox;

    static readonly string[] RateTips = { "", "1: hardly focused", "2: often distracted", "3: okay", "4: focused", "5: deep focus" };

    public DateTime BlocksDayShown { get { return BlockDay == DateTime.MinValue || St == null ? (St == null ? DateTime.Today : St.DayStart.Date) : BlockDay; } }

    // The block the left card shows: the one picked, else the running or last block today, else the day's last one.
    public BlockInfo SelectedBlock()
    {
        if (St == null) return null;
        DateTime day = BlocksDayShown;
        List<BlockInfo> list = BlockList.ForDay(St, day);
        if (!string.IsNullOrEmpty(BlockSel)) foreach (BlockInfo b in list) if (b.Key == BlockSel) return b;
        if (day == St.DayStart.Date && !string.IsNullOrEmpty(St.LastBlockKey)) foreach (BlockInfo b in list) if (b.Key == St.LastBlockKey) return b;
        return list.Count > 0 ? list[list.Count - 1] : null;
    }

    public void StepBlockDay(int delta)
    {
        if (St == null) return;
        DateTime d = BlocksDayShown.AddDays(delta), today = St.DayStart.Date;
        if (d > today) return;
        BlockDay = d == today ? DateTime.MinValue : d;
        BlockSel = "";
    }

    public static Bitmap RenderBlocks(DashState st, float scale, Point mouse, string hover, string sel)
    {
        using (DashPainter dp = new DashPainter())
        {
            dp.St = st; dp.S = scale; dp.BlocksView = true; dp.Mouse = mouse; dp.HoverId = hover; dp.PreviewText = true; dp.BlockSel = sel ?? "";
            Size size = new Size((int)Math.Round(W * scale), (int)Math.Round(H * scale));
            return Offscreen.Paint(size, delegate(Graphics gr) { dp.Draw(gr, size); });
        }
    }

    void DrawBlocks()
    {
        DateTime day = BlocksDayShown;
        List<BlockInfo> list = BlockList.ForDay(St, day);
        BlockInfo sel = SelectedBlock();
        DrawBlockCard(sel);
        DrawBlockWeek();
        DrawBlockList(list, sel, day);
    }

    // A text box; previews draw its value (or the placeholder).
    RectangleF ValueBox(float x, float y, float w, string placeholder, string id, string value)
    {
        RectangleF r = R(x, y, w, 34);
        Gfx.Fill(g, p.Surface2, r, X(8));
        if (HoverId == id) Gfx.Stroke(g, p.Border, r, X(8), 1f);
        AddHit(r, id, "ui:focus", id);
        if (PreviewText)
        {
            bool has = !string.IsNullOrEmpty(value);
            Txt(has ? value : placeholder, fLabel, has ? p.Text : p.TextFaint, new RectangleF(r.X + X(10), r.Y, r.Width - X(20), r.Height), L);
        }
        return r;
    }

    // A small pill that can be clicked again to turn it off.
    float SmallPill(float x, float y, string id, string action, string arg, string text, bool active, Color accent, string tip)
    {
        Size ts = Gfx.Measure(g, text, fSmall);
        float w = ts.Width / S + 24;
        RectangleF r = R(x, y, w, 30);
        bool hov = HoverId == id;
        Color bg = active ? (hov ? Theme.Blend(accent, Color.White, 0.12) : accent) : (hov ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2);
        Gfx.Fill(g, bg, r, r.Height / 2);
        Txt(text, fSmall, active ? Color.White : p.Text, r, C);
        AddHit(r, id, action, arg);
        if (!string.IsNullOrEmpty(tip)) AddTip(r, tip);
        return x + w + 6;
    }

    string BlockModeName(BlockInfo b)
    {
        string c = b.Running && St.BlockMode.Length > 0 ? St.BlockMode : (b.Cycle ?? "");
        if (c == "flow") return "Flow";
        if (c == "practice") return "Exam practice";
        if (c == "review") return "Lecture review";
        return c.Length > 0 ? PresetName(c) : "";
    }

    // ---- the block you are in, or the one picked
    void DrawBlockCard(BlockInfo sel)
    {
        float x0 = 24, y0 = 72, w = 452, h = 396;
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        if (sel == null)
        {
            Section("THIS BLOCK", x0 + 16, y0 + 14);
            Txt("No focus block on this day yet.", fLabel, p.TextDim, R(x0 + 16, y0 + 150, w - 32, 22), C);
            Txt("When a block runs, set its goal here. At its end, note what you did.", fSmall, p.TextFaint, R(x0 + 16, y0 + 176, w - 32, 20), C);
            return;
        }
        string title = sel.Running ? "THIS BLOCK" : (sel.Key == St.LastBlockKey ? "LAST BLOCK" : "BLOCK");
        Section(title, x0 + 16, y0 + 14);
        bool onToday = BlockList.DayOf(St, sel.Start) == St.DayStart.Date;
        string span = sel.Start.ToString(onToday ? "HH:mm" : "ddd d MMM, HH:mm", Inv) + " " + ND + " "
            + (sel.Running ? "now" : sel.End.ToString("HH:mm", Inv)) + MidDot + Dur(sel.FocusMin) + " focus";
        Txt(span, fSmall, p.TextDim, R(x0 + 120, y0 + 12, w - 136, 20), RT);

        float y = y0 + 40;
        bool hasCourse = sel.Course.Length > 0;
        Dot(x0 + 18, y + 7, 10, hasCourse ? SubjectColor(sel.Course) : p.TextFaint);
        Txt(hasCourse ? sel.Course : "No course", fSetting, hasCourse ? p.Text : p.TextFaint, R(x0 + 36, y, 220, 24), L);
        string mode = BlockModeName(sel);
        if (mode.Length > 0) Txt(mode, fTiny, sel.Running && St.BlockMode.Length > 0 ? p.Night : p.TextFaint, R(x0 + 240, y, w - 256, 24), RT);

        y = y0 + 72;
        Txt("Goal", fSmall, p.TextDim, R(x0 + 16, y, 120, 18), L);
        BlockGoalBox = ValueBox(x0 + 16, y + 20, w - 32, "One goal for this block, like Griffiths 4.12 - 4.15", "blockgoal", sel.Goal);

        y = y0 + 132;
        if (sel.Goal.Length > 0)
        {
            Txt("Finished?", fSmall, p.TextDim, R(x0 + 16, y, 80, 30), L);
            float px = x0 + 96;
            px = SmallPill(px, y, "bdoneyes", "blockdone", sel.Key + "|" + (sel.Done == "yes" ? "" : "yes"), "Yes", sel.Done == "yes", p.Break, null);
            px = SmallPill(px, y, "bdonepartly", "blockdone", sel.Key + "|" + (sel.Done == "partly" ? "" : "partly"), "Partly", sel.Done == "partly", p.Nudge, null);
            SmallPill(px, y, "bdoneno", "blockdone", sel.Key + "|" + (sel.Done == "no" ? "" : "no"), "Not yet", sel.Done == "no", p.TextDim, null);
        }
        else Txt("With a goal, the break popup asks whether you finished it.", fTiny, p.TextFaint, R(x0 + 16, y, w - 32, 30), L);

        y = y0 + 174;
        Txt("What you did", fSmall, p.TextDim, R(x0 + 16, y, 200, 18), L);
        float kx = x0 + 16;
        for (int i = 0; i < BlockList.Kinds.Length; i++)
        {
            string k = BlockList.Kinds[i];
            bool on = sel.Kind == k;
            string tip = BlockList.KindLong[i] + (BlockList.IsActive(k) ? " (active work)" : " (taking it in)");
            kx = SmallPill(kx, y + 20, "bkind" + i.ToString(Inv), "blockkind", sel.Key + "|" + (on ? "" : k), BlockList.KindShort[i], on, p.Focus, tip);
        }

        y = y0 + 230;
        BlockCountBox = ValueBox(x0 + 16, y, 104, BlockList.CountCueFor(sel.Kind), "blockcount", sel.Count > 0 ? sel.Count.ToString(Inv) : "");
        BlockNoteBox = ValueBox(x0 + 128, y, w - 144, "Note, like chapter 4 problems 1-3", "blocknote", sel.Note);
        AddTip(BlockCountBox, "How many: problems solved, pages read, questions done. Enter saves it.");

        y = y0 + 284;
        Txt("Focus", fSmall, p.TextDim, R(x0 + 16, y, 70, 34), L);
        for (int r = 1; r <= 5; r++)
        {
            RectangleF cr = R(x0 + 86 + (r - 1) * 42, y, 34, 34);
            string id = "brate" + r.ToString(Inv);
            bool on = sel.Rating >= r, hov = HoverId == id;
            Color bg = on ? (hov ? Theme.Blend(p.Focus, Color.White, 0.14) : p.Focus) : (hov ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2);
            using (SolidBrush b = new SolidBrush(bg)) { g.FillEllipse(b, cr); }
            Txt(r.ToString(Inv), fButton, on ? Color.White : p.TextDim, cr, C);
            AddHit(cr, id, "blockrate", sel.Key + "|" + (sel.Rating == r ? "0" : r.ToString(Inv)));
            AddTip(cr, RateTips[r] + (sel.Rating == r ? " (click again to clear)" : ""));
        }
        Txt("1 poor " + ND + " 5 great", fTiny, p.TextFaint, R(x0 + 300, y, w - 316, 34), RT);

        y = y0 + 334;
        Txt("Distractions", fSmall, p.TextDim, R(x0 + 16, y, 100, 34), L);
        StepBtn(R(x0 + 120, y, 34, 34), "bdis-", "blockdistract", sel.Key + "|-1", false, sel.Distractions > 0);
        RectangleF nb = R(x0 + 160, y, 52, 34);
        Gfx.Fill(g, p.Surface2, nb, X(8));
        Txt(sel.Distractions.ToString(Inv), fButton, sel.Distractions > 0 ? p.Nudge : p.Text, nb, C);
        StepBtn(R(x0 + 218, y, 34, 34), "bdis+", "blockdistract", sel.Key + "|1", true, true);
        if (sel.Running) Txt("or the floating timer's bolt", fTiny, p.TextFaint, R(x0 + 262, y, w - 278, 34), RT);
        else
        {
            // spaced review of what the block was about (its goal or note is the topic)
            string topic = ReviewTopicFor(sel);
            bool added = false;
            foreach (ReviewInfo r in St.Reviews) if (r.Course == sel.Course && r.Topic == topic && r.NextIndex >= 0) added = true;
            string label = added ? Check + " In spaced review" : "Review later";
            float pw = Gfx.Measure(g, label, fSmall).Width / S + 24;
            if (added) SmallPill(x0 + w - 16 - pw, y + 2, "brevlater", "ui:view", "semester", label, true, p.Break, "\"" + topic + "\" is in your spaced review (Semester page)");
            else SmallPill(x0 + w - 16 - pw, y + 2, "brevlater", "revadd", sel.Course + "|" + topic, label, false, p.Focus,
                "Review \"" + topic + "\" on day 1, 3, 7 and 21: a reminder comes on each of those days");
        }
    }

    // The topic a block's spaced review gets: its goal, else its note, else when it was.
    public static string ReviewTopicFor(BlockInfo b)
    {
        string t = (b.Goal ?? "").Trim();
        if (t.Length == 0) t = (b.Note ?? "").Trim();
        if (t.Length == 0) t = (b.Kind.Length > 0 ? BlockList.KindName(b.Kind) + ", " : "") + b.Start.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture);
        t = t.Replace('|', '/').Replace(';', ',');
        return t.Length > 80 ? t.Substring(0, 80).Trim() : t;
    }

    // ---- the week in numbers
    void DrawBlockWeek()
    {
        float x0 = 24, y0 = 480, w = 452, h = 232;
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        Section("THIS WEEK", x0 + 16, y0 + 14);
        DateTime today = St.DayStart.Date;
        DateTime monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        Txt(monday.ToString("ddd d", Inv) + " " + ND + " " + monday.AddDays(6).ToString("ddd d MMM", Inv), fSmall, p.TextDim, R(x0 + 16, y0 + 12, w - 32, 20), RT);
        BlockWeek wk = BlockList.Week(St, today);
        float y = y0 + 42, step = 36, vx = x0 + 128, bx = x0 + 306, bw = w - 306 - 16;

        Txt("Goals", fSmall, p.TextDim, R(x0 + 16, y, 110, 22), L);
        if (wk.Goals == 0) Txt("None set yet", fSmall, p.TextFaint, R(vx, y, 280, 22), L);
        else
        {
            Txt(string.Format(Inv, "{0} of {1} finished{2}", wk.GoalsDone, wk.Goals, wk.GoalsPartly > 0 ? ", " + wk.GoalsPartly.ToString(Inv) + " partly" : ""), fSmall, p.Text, R(vx, y, 180, 22), L);
            Bar(R(bx, y + 8, bw, 6), (wk.GoalsDone + 0.5 * wk.GoalsPartly) / wk.Goals, p.Break);
        }
        AddTip(R(x0 + 8, y - 4, w - 16, 30), "Blocks with a goal this week, and how many of those goals you finished");

        y += step;
        Txt("Focus", fSmall, p.TextDim, R(x0 + 16, y, 110, 22), L);
        if (wk.Rated == 0) Txt("No block rated yet", fSmall, p.TextFaint, R(vx, y, 280, 22), L);
        else
        {
            Txt(string.Format(Inv, "{0:0.0} of 5 on average ({1} rated)", wk.AvgRating, wk.Rated), fSmall, p.Text, R(vx, y, 180, 22), L);
            for (int i = 0; i < 5; i++)
            {
                double fill = Math.Max(0, Math.Min(1, wk.AvgRating - i));
                RectangleF dr = R(bx + i * (bw / 5f), y + 5, 12, 12);
                using (SolidBrush b = new SolidBrush(fill >= 0.5 ? p.Focus : p.Track)) { g.FillEllipse(b, dr); }
            }
        }

        y += step;
        Txt("Distractions", fSmall, p.TextDim, R(x0 + 16, y, 110, 22), L);
        if (wk.Logged == 0 && wk.Distractions == 0) Txt("None counted yet", fSmall, p.TextFaint, R(vx, y, 280, 22), L);
        else Txt(string.Format(Inv, "{0}, {1:0.0} a block", wk.Distractions, wk.Distractions / (double)Math.Max(1, wk.Logged)), fSmall, p.Text, R(vx, y, 280, 22), L);

        y += step;
        Txt("Active work", fSmall, p.TextDim, R(x0 + 16, y, 110, 22), L);
        if (wk.KindMin < 1) Txt("Mark what you did in a block to see it", fSmall, p.TextFaint, R(vx, y, 300, 22), L);
        else
        {
            double a = wk.ActiveMin / wk.KindMin;
            Txt(string.Format(Inv, "{0:0}% of {1}", 100 * a, Dur(wk.KindMin)), fSmall, p.Text, R(vx, y, 180, 22), L);
            Bar(R(bx, y + 8, bw, 6), a, p.Focus);
            List<string> lines = new List<string>();
            lines.Add("Problems, labs and exam practice (active) vs reading and lecture review:");
            foreach (string c in wk.Courses)
            {
                double km, am;
                if (!wk.CourseKind.TryGetValue(c, out km) || km < 1) continue;
                wk.CourseActive.TryGetValue(c, out am);
                lines.Add(string.Format(Inv, "{0}: {1:0}% active of {2}", c.Length > 0 ? c : "no course", 100 * am / km, Dur(km)));
            }
            AddTip(R(x0 + 8, y - 4, w - 16, 30), string.Join("\n", lines.ToArray()));
        }

        y += step;
        Txt("Exam practice", fSmall, p.TextDim, R(x0 + 16, y, 110, 22), L);
        if (wk.Practices == 0) Txt("None this week", fSmall, p.TextFaint, R(vx, y, 280, 22), L);
        else Txt(string.Format(Inv, "{0} ({1})", wk.Practices == 1 ? "1 session" : wk.Practices.ToString(Inv) + " sessions", Dur(wk.PracticeMin)), fSmall, p.Text, R(vx, y, 280, 22), L);
    }

    // ---- the day's blocks
    void DrawBlockList(List<BlockInfo> list, BlockInfo sel, DateTime day)
    {
        float x0 = 488, y0 = 72, w = 468, h = 640;
        Gfx.Fill(g, p.Surface, R(x0, y0, w, h), X(14));
        bool isToday = day == St.DayStart.Date;

        // day and arrows
        RectangleF prev = R(x0 + 10, y0 + 10, 28, 28), next = R(x0 + 248, y0 + 10, 28, 28);
        ArrowBtn(prev, "bprev", "ui:bday", "-1", true, true, "Day before");
        Txt(isToday ? "Today" : day.ToString("dddd d MMMM", Inv), fSetting, p.Text, R(x0 + 42, y0 + 10, 204, 28), C);
        ArrowBtn(next, "bnext", "ui:bday", "1", false, !isToday, "Next day");
        if (!isToday)
        {
            RectangleF tr = R(x0 + w - 86, y0 + 12, 70, 26);
            bool th = HoverId == "btoday";
            Gfx.Fill(g, th ? Theme.Blend(p.Surface2, p.Text, 0.1) : p.Surface2, tr, tr.Height / 2);
            Txt("Today", fSmall, p.TextDim, tr, C);
            AddHit(tr, "btoday", "ui:bday", "0");
        }
        else
        {
            double tot = 0; foreach (BlockInfo b in list) tot += b.FocusMin;
            if (list.Count > 0) Txt(string.Format(Inv, "{0}{1}{2}", list.Count == 1 ? "1 block" : list.Count.ToString(Inv) + " blocks", MidDot, Dur(tot)), fSmall, p.TextDim, R(x0 + 280, y0 + 12, w - 296, 24), RT);
        }

        float top = y0 + 48, bottom = y0 + h - (isToday ? 60 : 16);
        if (list.Count == 0)
        {
            Txt(isToday ? "No focus time yet today." : "No focus time on this day.", fLabel, p.TextDim, R(x0 + 16, top + 120, w - 32, 22), C);
        }
        float rowH = list.Count > 0 ? Math.Max(52f, Math.Min(62f, (bottom - top) / list.Count)) : 62f;
        int fit = Math.Max(1, (int)((bottom - top) / rowH));
        int first = Math.Max(0, list.Count - fit);
        float y = top;
        if (first > 0)
        {
            Txt("+" + first.ToString(Inv) + " earlier (shorter list on the Courses page)", fTiny, p.TextFaint, R(x0 + 16, y, w - 32, 16), L);
            y += 18; fit = Math.Max(1, (int)((bottom - y) / rowH)); first = Math.Max(0, list.Count - fit);
        }
        for (int i = first; i < list.Count; i++)
        {
            BlockInfo b = list[i];
            string id = "brow" + i.ToString(Inv);
            RectangleF row = R(x0 + 6, y, w - 12, rowH - 4);
            bool isSel = sel != null && sel.Key == b.Key;
            if (isSel) Gfx.Fill(g, Theme.Blend(p.Surface, p.Focus, p.Dark ? 0.16 : 0.09), row, X(10));
            else if (HoverId == id) Gfx.Fill(g, Theme.Blend(p.Surface, p.Text, p.Dark ? 0.06 : 0.04), row, X(10));
            bool hasCourse = b.Course.Length > 0;
            Dot(x0 + 18, y + 9, 9, hasCourse ? SubjectColor(b.Course) : p.TextFaint);
            Txt(hasCourse ? b.Course : "No course", fLabel, hasCourse ? p.Text : p.TextFaint, R(x0 + 34, y + 1, 150, 22), L);
            string span = b.Start.ToString("HH:mm", Inv) + " " + ND + " " + (b.Running ? "now" : b.End.ToString("HH:mm", Inv));
            Txt(span, fSmall, p.TextDim, R(x0 + 186, y + 1, 110, 22), L);
            string mode = BlockModeName(b);
            if (b.Running || mode == "Flow" || mode == "Exam practice")
                Txt(b.Running ? (mode == "Flow" || mode == "Exam practice" ? mode + ", now" : "now") : mode, fTiny, p.Night, R(x0 + 296, y + 1, 80, 22), L);
            Txt(Dur(b.FocusMin), fButton, p.Text, R(x0 + w - 110, y + 1, 92, 22), RT);

            // goal and what you did
            float ly = y + 22;
            if (!b.Logged)
                Txt("Not logged " + ND + " click to add its goal, what you did and a rating", fTiny, p.TextFaint, R(x0 + 34, ly, w - 52, 16), L);
            else
            {
                string mark = b.Done == "yes" ? ((char)0x2713).ToString() : (b.Done == "partly" ? ((char)0x00BD).ToString() : (b.Done == "no" ? ((char)0x2717).ToString() : ""));
                Color mc = b.Done == "yes" ? p.Break : (b.Done == "partly" ? p.Nudge : p.TextFaint);
                float gx = x0 + 34;
                if (b.Goal.Length > 0)
                {
                    if (mark.Length > 0) { Txt(mark, fTinyBold, mc, R(gx, ly, 14, 16), L); gx += 14; }
                    Txt(b.Goal, fTiny, p.Text, R(gx, ly, x0 + w - 18 - gx, 16), L);
                }
                else Txt("No goal", fTiny, p.TextFaint, R(gx, ly, 120, 16), L);
                List<string> bits = new List<string>();
                string kt = BlockList.KindText(b);
                if (kt.Length > 0) bits.Add(kt);
                if (b.Rating > 0) bits.Add("focus " + b.Rating.ToString(Inv) + "/5");
                if (b.Distractions > 0) bits.Add(b.Distractions == 1 ? "1 distraction" : b.Distractions.ToString(Inv) + " distractions");
                if (b.Note.Length > 0) bits.Add(b.Note);
                if (bits.Count > 0 && rowH >= 52) Txt(string.Join(MidDot, bits.ToArray()), fTiny, p.TextDim, R(x0 + 34, ly + 16, w - 52, 16), L);
            }
            List<string> tl = new List<string>();
            tl.Add(string.Format(Inv, "{0}  {1}  ({2} focus)", hasCourse ? b.Course : "No course", span, Dur(b.FocusMin)));
            if (b.Goal.Length > 0) tl.Add("Goal: " + b.Goal + (b.Done == "yes" ? " (finished)" : (b.Done == "partly" ? " (partly)" : (b.Done == "no" ? " (not finished)" : ""))));
            if (b.Note.Length > 0) tl.Add("Note: " + b.Note);
            tl.Add(isSel ? "Shown on the left" : "Click to see and edit it on the left");
            AddHit(row, id, "ui:bsel", b.Key);
            AddTip(row, string.Join("\n", tl.ToArray()));
            y += rowH;
        }

        if (!isToday) return;
        float by = y0 + h - 50;
        bool inFocus = St.Phase == "focus";
        bool inFlow = inFocus && St.BlockMode == "flow";
        bool inPractice = inFocus && St.BlockMode == "practice";
        if (!inFlow && !inPractice)
            Btn("bflow", "flownow", "", R(x0 + 16, by, 190, 34), inFocus ? "Keep going (flow)" : "Start a flow block", false, p.Focus,
                inFocus ? "This block gets no fixed end. Stop with Take break now; the break is about 1/5 of the focus time."
                        : "A focus block with no fixed end. Stop with Take break now; the break is about 1/5 of the focus time.");
        else Txt(inFlow ? "In flow: Take break now ends it" : "Exam practice runs: no popups until it ends", fSmall, p.TextFaint, R(x0 + 16, by, 260, 34), L);
        if (!inPractice)
            Btn("bpractice", "ui:practicemenu", "", R(x0 + w - 16 - 170, by, 170, 34), "Exam practice...", false, p.Focus,
                "A timed mock exam for your course: no popups until it ends, then a break");
    }

    void ArrowBtn(RectangleF r, string id, string action, string arg, bool left, bool enabled, string tip)
    {
        bool hov = enabled && HoverId == id;
        if (hov) Gfx.Fill(g, Theme.Blend(p.Surface2, p.Text, 0.08), r, r.Height / 2);
        using (Pen pen = new Pen(enabled ? p.TextDim : p.Track, X(1.8f)))
        {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, d = X(4);
            if (left) g.DrawLines(pen, new PointF[] { new PointF(cx + d / 2, cy - d), new PointF(cx - d / 2, cy), new PointF(cx + d / 2, cy + d) });
            else g.DrawLines(pen, new PointF[] { new PointF(cx - d / 2, cy - d), new PointF(cx + d / 2, cy), new PointF(cx - d / 2, cy + d) });
        }
        if (enabled) { AddHit(r, id, action, arg); AddTip(r, tip); }
    }
}
