// Plus: focus blocks for the Blocks page: each day's blocks and the week's numbers.
// Part of Study Tracker (compiled at startup with Add-Type, all files in ui\ together).
// Keep this file ASCII-only: Windows PowerShell 5.1 may read it with the ANSI code page.
using System;
using System.Collections.Generic;
using System.Globalization;

// The week's numbers for the Blocks page.
public class BlockWeek
{
    public int Blocks, Goals, GoalsDone, GoalsPartly, Rated, Distractions, Practices, Logged;
    public double RatingSum, FocusMin, ActiveMin, KindMin, PracticeMin;
    public double AvgRating { get { return Rated > 0 ? RatingSum / Rated : 0; } }
    public List<string> Courses = new List<string>();          // courses with blocks this week, most time first
    public Dictionary<string, double> CourseMin = new Dictionary<string, double>();
    public Dictionary<string, double> CourseActive = new Dictionary<string, double>();   // minutes of active work
    public Dictionary<string, double> CourseKind = new Dictionary<string, double>();     // minutes with a kind set
    public Dictionary<string, double> CourseRating = new Dictionary<string, double>();   // sum of ratings
    public Dictionary<string, int> CourseRated = new Dictionary<string, int>();
}

public static class BlockList
{
    public static readonly string[] Kinds = { "problems", "reading", "review", "lab", "practice" };
    public static readonly string[] KindShort = { "Problems", "Reading", "Review", "Lab", "Practice" };
    public static readonly string[] KindLong = { "Problems", "Reading", "Lecture review", "Lab report", "Exam practice" };
    static readonly string[] CountCue = { "Problems", "Pages", "Lectures", "Pages", "Questions" };
    static readonly string[] CountWord = { "problems", "pages", "lectures", "pages", "questions" };

    static CultureInfo Inv { get { return CultureInfo.InvariantCulture; } }

    public static int KindIndex(string kind) { return Array.IndexOf(Kinds, kind ?? ""); }
    public static string KindName(string kind) { int i = KindIndex(kind); return i < 0 ? "" : KindLong[i]; }
    public static string KindShortName(string kind) { int i = KindIndex(kind); return i < 0 ? "" : KindShort[i]; }
    public static string CountCueFor(string kind) { int i = KindIndex(kind); return i < 0 ? "How many" : CountCue[i]; }

    // Working on something (problems, past papers, writing a report) rather than taking it in (reading, reviewing).
    public static bool IsActive(string kind) { return kind == "problems" || kind == "practice" || kind == "lab"; }

    // "Problems, 6 solved" style text for a block: kind and count.
    public static string KindText(BlockInfo b)
    {
        int i = KindIndex(b.Kind);
        if (i < 0) return b.Count > 0 ? b.Count.ToString(Inv) + " done" : "";
        return KindLong[i] + (b.Count > 0 ? " " + (char)0x00B7 + " " + b.Count.ToString(Inv) + " " + CountWord[i] : "");
    }

    // Start of the study day that a time counts for.
    public static DateTime DayOf(DashState st, DateTime t)
    {
        TimeSpan ds = st.DayStart.TimeOfDay;
        return (t - ds).Date;
    }

    // Focus minutes per course between a and b (sessions: the timeline's focus pieces of the day, the running one included).
    static Dictionary<string, double> FocusIn(List<StudySession> sessions, DateTime a, DateTime b, out DateTime lastEnd)
    {
        Dictionary<string, double> per = new Dictionary<string, double>();
        lastEnd = DateTime.MinValue;
        if (b <= a) return per;
        foreach (StudySession s in sessions)
        {
            if (s.End <= a || s.Start >= b) continue;
            DateTime x = s.Start > a ? s.Start : a, y = s.End < b ? s.End : b;
            if (y <= x) continue;
            string c = s.Subject ?? "";
            double m;
            per.TryGetValue(c, out m);
            per[c] = m + (y - x).TotalMinutes;
            if (y > lastEnd) lastEnd = y;
        }
        return per;
    }

    static string MainCourse(Dictionary<string, double> per, out double total)
    {
        string best = ""; double bm = -1; total = 0;
        foreach (KeyValuePair<string, double> kv in per)
        {
            total += kv.Value;
            if (kv.Value > bm) { bm = kv.Value; best = kv.Key; }
        }
        return best;
    }

    // The blocks of one study day in time order: the block records, and focus time from the timeline
    // that no record covers (older days, or the time before Plus) as blocks you can still log.
    public static List<BlockInfo> ForDay(DashState st, DateTime day)
    {
        day = day.Date;
        DateTime from = day + st.DayStart.TimeOfDay, to = from.AddDays(1);
        DateTime now = st.Clock();
        List<BlockInfo> recs = new List<BlockInfo>();
        if (st.Blocks != null) foreach (BlockInfo b in st.Blocks) if (b.Start >= from && b.Start < to) recs.Add(b);
        recs.Sort(delegate(BlockInfo x, BlockInfo y) { return x.Start.CompareTo(y.Start); });

        // the day's focus pieces
        List<StudySession> mine = new List<StudySession>();
        if (st.Sessions != null) foreach (StudySession s in st.Sessions) if (s.End > from && s.Start < to) mine.Add(s);
        mine.Sort(delegate(StudySession x, StudySession y) { return x.Start.CompareTo(y.Start); });

        List<BlockInfo> list = new List<BlockInfo>();
        List<DateTime[]> covered = new List<DateTime[]>();
        for (int i = 0; i < recs.Count; i++)
        {
            BlockInfo r = recs[i];
            DateTime next = i + 1 < recs.Count ? recs[i + 1].Start : to;
            DateTime w;
            if (r.Running) w = now;
            else if (r.End > r.Start) w = r.End;
            else w = r.Start.AddHours(4);
            if (w > next) w = next;
            DateTime lastEnd;
            Dictionary<string, double> per = FocusIn(mine, r.Start, w, out lastEnd);
            double total;
            string main = MainCourse(per, out total);
            BlockInfo c = Copy(r);
            c.FocusMin = total;
            c.PerCourse = per;
            if (c.Course.Length == 0) c.Course = main;
            if (c.Running) c.End = now;
            else if (!(c.End > c.Start)) c.End = lastEnd > c.Start ? lastEnd : c.Start;
            list.Add(c);
            covered.Add(new DateTime[] { r.Start, w });
        }

        // focus time with no record: back-to-back pieces (gaps of 90 s or less) make one block
        int k = 0;
        while (k < mine.Count)
        {
            DateTime a = mine[k].Start, b = mine[k].End;
            int j = k + 1;
            while (j < mine.Count && (mine[j].Start - b).TotalSeconds <= 90) { if (mine[j].End > b) b = mine[j].End; j++; }
            k = j;
            bool hit = false;
            foreach (DateTime[] cv in covered) if (a < cv[1] && b > cv[0]) { hit = true; break; }
            if (hit || (b - a).TotalMinutes < 5) continue;
            DateTime lastEnd;
            Dictionary<string, double> per = FocusIn(mine, a, b, out lastEnd);
            double total;
            BlockInfo u = new BlockInfo();
            u.Key = a.ToString("s", Inv); u.Start = a; u.End = b; u.Logged = false;
            u.Course = MainCourse(per, out total);
            u.FocusMin = total;
            u.PerCourse = per;
            list.Add(u);
        }
        list.Sort(delegate(BlockInfo x, BlockInfo y) { return x.Start.CompareTo(y.Start); });
        return list;
    }

    static BlockInfo Copy(BlockInfo r)
    {
        BlockInfo c = new BlockInfo();
        c.Key = r.Key; c.Start = r.Start; c.End = r.End; c.Course = r.Course ?? ""; c.Cycle = r.Cycle ?? "";
        c.Goal = r.Goal ?? ""; c.Done = r.Done ?? ""; c.Kind = r.Kind ?? ""; c.Note = r.Note ?? "";
        c.Count = r.Count; c.Rating = r.Rating; c.Distractions = r.Distractions; c.Running = r.Running; c.Logged = r.Logged;
        return c;
    }

    // The block with this key on its day (null if there is none).
    public static BlockInfo Find(DashState st, string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        DateTime t;
        if (!DateTime.TryParseExact(key, "s", Inv, DateTimeStyles.None, out t)) return null;
        foreach (BlockInfo b in ForDay(st, DayOf(st, t))) if (b.Key == key) return b;
        return null;
    }

    // Focus minutes per course from day a to day b (study days, both included), by what was logged:
    // [0] active work (problems, exam practice, lab report), [1] passive (reading, lecture review), [2] nothing logged.
    public static Dictionary<string, double[]> CourseKinds(DashState st, DateTime a, DateTime b)
    {
        Dictionary<string, double[]> d = new Dictionary<string, double[]>();
        for (DateTime day = a.Date; day <= b.Date; day = day.AddDays(1))
            foreach (BlockInfo blk in ForDay(st, day))
            {
                if (blk.PerCourse == null) continue;
                int i = blk.Kind.Length == 0 ? 2 : (IsActive(blk.Kind) ? 0 : 1);
                foreach (KeyValuePair<string, double> kv in blk.PerCourse)
                {
                    double[] v;
                    if (!d.TryGetValue(kv.Key, out v)) { v = new double[3]; d[kv.Key] = v; }
                    v[i] += kv.Value;
                }
            }
        return d;
    }

    // What was done for each course on one day: course -> kind -> minutes ("" = nothing logged).
    public static Dictionary<string, Dictionary<string, double>> DayKinds(DashState st, DateTime day)
    {
        Dictionary<string, Dictionary<string, double>> d = new Dictionary<string, Dictionary<string, double>>();
        foreach (BlockInfo blk in ForDay(st, day))
        {
            if (blk.PerCourse == null) continue;
            foreach (KeyValuePair<string, double> kv in blk.PerCourse)
            {
                Dictionary<string, double> m;
                if (!d.TryGetValue(kv.Key, out m)) { m = new Dictionary<string, double>(); d[kv.Key] = m; }
                double v;
                m.TryGetValue(blk.Kind, out v);
                m[blk.Kind] = v + kv.Value;
            }
        }
        return d;
    }

    // Monday to Sunday of the week with this day in it.
    public static BlockWeek Week(DashState st, DateTime anyDay)
    {
        DateTime d0 = anyDay.Date;
        DateTime monday = d0.AddDays(-(((int)d0.DayOfWeek + 6) % 7));
        BlockWeek w = new BlockWeek();
        for (int i = 0; i < 7; i++)
        {
            DateTime d = monday.AddDays(i);
            if (d > st.DayStart.Date) break;
            foreach (BlockInfo b in ForDay(st, d))
            {
                if (b.FocusMin < 5) continue;
                w.Blocks++;
                w.FocusMin += b.FocusMin;
                string c = b.Course ?? "";
                double m;
                w.CourseMin.TryGetValue(c, out m); w.CourseMin[c] = m + b.FocusMin;
                if (!b.Logged) continue;
                if (b.Goal.Length > 0)
                {
                    w.Goals++;
                    if (b.Done == "yes") w.GoalsDone++;
                    else if (b.Done == "partly") w.GoalsPartly++;
                }
                if (b.Rating > 0)
                {
                    w.Rated++; w.RatingSum += b.Rating;
                    double rs; int rn;
                    w.CourseRating.TryGetValue(c, out rs); w.CourseRating[c] = rs + b.Rating;
                    w.CourseRated.TryGetValue(c, out rn); w.CourseRated[c] = rn + 1;
                }
                w.Distractions += b.Distractions;
                if (b.Goal.Length > 0 || b.Kind.Length > 0 || b.Rating > 0 || b.Note.Length > 0 || b.Count > 0) w.Logged++;
                if (b.Kind.Length > 0)
                {
                    w.KindMin += b.FocusMin;
                    double km;
                    w.CourseKind.TryGetValue(c, out km); w.CourseKind[c] = km + b.FocusMin;
                    if (IsActive(b.Kind))
                    {
                        w.ActiveMin += b.FocusMin;
                        double am;
                        w.CourseActive.TryGetValue(c, out am); w.CourseActive[c] = am + b.FocusMin;
                    }
                }
                if (b.Kind == "practice") { w.Practices++; w.PracticeMin += b.FocusMin; }
            }
        }
        List<KeyValuePair<string, double>> order = new List<KeyValuePair<string, double>>(w.CourseMin);
        order.Sort(delegate(KeyValuePair<string, double> x, KeyValuePair<string, double> y) { return y.Value.CompareTo(x.Value); });
        foreach (KeyValuePair<string, double> kv in order) w.Courses.Add(kv.Key);
        return w;
    }
}
