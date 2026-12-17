// Plus: the exam plan, weekly targets per course, today's plan and the suggested next course.
// Part of Study Tracker (compiled at startup with Add-Type, all files in ui\ together).
// Keep this file ASCII-only: Windows PowerShell 5.1 may read it with the ANSI code page.
using System;
using System.Collections.Generic;
using System.Globalization;

// One exam and how far its preparation is. Done counts the exam's course from PrepFrom until the exam day.
public class ExamPlan
{
    public string Name = "", Course = "", Key = "";   // Key = "name|yyyy-MM-dd" (menus use it)
    public DateTime Date, PrepFrom;
    public double TargetMin, DoneMin, TodayMin;
    public bool CourseSet, TargetSet;
    public int DaysLeft;                               // 0 = today, < 0 = past
    public bool Linked { get { return Course.Length > 0; } }
    public bool Started { get { return DaysLeft >= 0 && DaysLeft < (Date - PrepFrom).TotalDays + 0.5; } }   // its study window has begun
    public double LeftMin { get { return Math.Max(0, TargetMin - DoneMin); } }
    // What today needs, as of the start of today (studying today doesn't make today's share smaller).
    public double NeedTodayMin
    {
        get
        {
            if (!Linked || DaysLeft < 0) return 0;
            double left = Math.Max(0, TargetMin - (DoneMin - TodayMin));
            return DaysLeft <= 0 ? left : left / DaysLeft;
        }
    }
    // per day until the exam (from the start of its window, if that is still to come)
    public double PerDayMin
    {
        get
        {
            if (DaysLeft <= 0) return LeftMin;
            double days = Started ? DaysLeft : Math.Max(1, Math.Round((Date - PrepFrom).TotalDays));
            return LeftMin / days;
        }
    }
}

// One course this week (Monday to Sunday) against its weekly target.
public class CourseWeek
{
    public string Course = "";
    public double TargetMin, DoneMin, TodayMin;
    public int DaysLeft;                               // days left in the week, today included
    public double LeftMin { get { return Math.Max(0, TargetMin - DoneMin); } }
    public double NeedTodayMin
    {
        get
        {
            if (TargetMin <= 0) return 0;
            double left = Math.Max(0, TargetMin - (DoneMin - TodayMin));
            return left / Math.Max(1, DaysLeft);
        }
    }
}

// A course in today's plan: what today needs and what is done.
public class TodayItem
{
    public string Course = "", Why = "";
    public double NeedMin, DoneMin;
    public double LeftMin { get { return Math.Max(0, NeedMin - DoneMin); } }
}

public static class Planner
{
    static CultureInfo Inv { get { return CultureInfo.InvariantCulture; } }

    // "PHYS 210" and "phys-210" are the same course name.
    public static string Norm(string s)
    {
        if (s == null) return "";
        System.Text.StringBuilder b = new System.Text.StringBuilder();
        foreach (char c in s) if (char.IsLetterOrDigit(c)) b.Append(char.ToUpperInvariant(c));
        return b.ToString();
    }

    // The course an exam belongs to by its name: the same letters and digits ("PHYS 210" is PHYS210),
    // or a course name followed by words ("PHYS 331 midterm" is PHYS331). Empty if none.
    public static string MatchCourse(string exam, string[] subjects)
    {
        string e = Norm(exam);
        if (e.Length == 0 || subjects == null) return "";
        string best = "";
        int bestLen = 0;
        foreach (string s in subjects)
        {
            string n = Norm(s);
            if (n.Length == 0) continue;
            if (n == e) return s;
            if (e.Length > n.Length && e.StartsWith(n, StringComparison.Ordinal) && char.IsLetter(e[n.Length]) && n.Length > bestLen) { best = s; bestLen = n.Length; }
        }
        return best;
    }

    static DateTime Today(DashState st) { return st.DayStart.Date; }

    static DateTime End(DashState st, StudySession s) { return (st.LiveClock && s.End == st.Now) ? DateTime.Now : s.End; }

    // Focus minutes of a course on the study days from..to (to not included).
    public static double FocusOn(DashState st, string course, DateTime fromDay, DateTime toDay)
    {
        double m = 0;
        if (st.Sessions == null) return 0;
        foreach (StudySession s in st.Sessions)
        {
            if (s.Subject != course || s.Day < fromDay || s.Day >= toDay) continue;
            DateTime e = End(st, s);
            if (e > s.Start) m += (e - s.Start).TotalMinutes;
        }
        return m;
    }

    public static double FocusToday(DashState st, string course)
    {
        DateTime t = Today(st);
        return FocusOn(st, course, t, t.AddDays(1));
    }

    // All exams in date order, with their preparation so far. An exam counts its course from the day after
    // the course's previous exam, but at most ExamPrepDays before it.
    public static List<ExamPlan> Exams(DashState st)
    {
        List<ExamPlan> list = new List<ExamPlan>();
        int n = st.PlanExamNames == null ? 0 : st.PlanExamNames.Length;
        if (st.PlanExamDates == null || st.PlanExamDates.Length < n) return list;
        DateTime today = Today(st);
        for (int i = 0; i < n; i++)
        {
            ExamPlan e = new ExamPlan();
            e.Name = st.PlanExamNames[i] ?? "";
            e.Date = st.PlanExamDates[i].Date;
            e.Course = (st.PlanExamCourses != null && i < st.PlanExamCourses.Length) ? (st.PlanExamCourses[i] ?? "") : "";
            e.CourseSet = st.PlanExamCourseSet != null && i < st.PlanExamCourseSet.Length && st.PlanExamCourseSet[i];
            e.TargetSet = st.PlanExamTargetSet != null && i < st.PlanExamTargetSet.Length && st.PlanExamTargetSet[i];
            e.TargetMin = (e.TargetSet && st.PlanExamTargetMin != null && i < st.PlanExamTargetMin.Length) ? st.PlanExamTargetMin[i] : st.ExamDefaultMin;
            e.Key = e.Name + "|" + e.Date.ToString("yyyy-MM-dd", Inv);
            e.DaysLeft = (int)Math.Round((e.Date - today).TotalDays);
            list.Add(e);
        }
        list.Sort(delegate(ExamPlan a, ExamPlan b) { return a.Date.CompareTo(b.Date); });
        foreach (ExamPlan e in list)
        {
            DateTime from = e.Date.AddDays(-Math.Max(1, st.ExamPrepDays));
            foreach (ExamPlan o in list)
                if (o != e && o.Linked && o.Course == e.Course && o.Date < e.Date && o.Date.AddDays(1) > from) from = o.Date.AddDays(1);
            e.PrepFrom = from;
            if (!e.Linked) continue;
            DateTime to = e.Date.AddDays(1);   // the exam day itself counts (studying that morning)
            e.DoneMin = FocusOn(st, e.Course, from, to);
            if (today >= from && today < to) e.TodayMin = FocusToday(st, e.Course);
        }
        return list;
    }

    public static List<CourseWeek> Week(DashState st)
    {
        List<CourseWeek> list = new List<CourseWeek>();
        DateTime today = Today(st);
        int dow = ((int)today.DayOfWeek + 6) % 7;   // Monday = 0
        DateTime monday = today.AddDays(-dow);
        string[] subs = st.Subjects ?? new string[0];
        for (int i = 0; i < subs.Length; i++)
        {
            CourseWeek w = new CourseWeek();
            w.Course = subs[i];
            w.TargetMin = (st.CourseWeeklyMin != null && i < st.CourseWeeklyMin.Length) ? st.CourseWeeklyMin[i] : 0;
            w.DoneMin = FocusOn(st, subs[i], monday, today.AddDays(1));
            w.TodayMin = FocusToday(st, subs[i]);
            w.DaysLeft = 7 - dow;
            list.Add(w);
        }
        return list;
    }

    // Today's share of each course: the most that an upcoming exam or the weekly target asks of today.
    public static List<TodayItem> TodayPlan(DashState st)
    {
        Dictionary<string, TodayItem> map = new Dictionary<string, TodayItem>();
        List<TodayItem> list = new List<TodayItem>();
        DateTime today = Today(st);
        foreach (ExamPlan e in Exams(st))
        {
            if (!e.Linked || e.DaysLeft < 0 || today < e.PrepFrom) continue;
            double need = e.NeedTodayMin;
            if (need < 1) continue;
            TodayItem t;
            if (!map.TryGetValue(e.Course, out t)) { t = new TodayItem(); t.Course = e.Course; map[e.Course] = t; list.Add(t); }
            if (need > t.NeedMin)
            {
                t.NeedMin = need;
                t.Why = e.DaysLeft == 0 ? "exam today" : (e.DaysLeft == 1 ? "exam tomorrow" : string.Format(Inv, "exam {0:ddd d MMM}", e.Date));
            }
        }
        foreach (CourseWeek w in Week(st))
        {
            double need = w.NeedTodayMin;
            if (need < 1) continue;
            TodayItem t;
            if (!map.TryGetValue(w.Course, out t)) { t = new TodayItem(); t.Course = w.Course; map[w.Course] = t; list.Add(t); }
            if (need > t.NeedMin) { t.NeedMin = need; t.Why = "weekly target " + DashState.Dur(w.TargetMin); }
        }
        foreach (TodayItem t in list) t.DoneMin = FocusToday(st, t.Course);
        list.Sort(delegate(TodayItem a, TodayItem b) { return b.LeftMin.CompareTo(a.LeftMin); });
        return list;
    }

    // The course to study next: the most time left in today's plan; without a plan, the course of your
    // list that has waited longest (3+ days). Null if there is nothing to suggest. Short = "1h 20m left today".
    public static TodayItem SuggestItem(DashState st, out string shortWhy)
    {
        shortWhy = "";
        TodayItem best = null;
        foreach (TodayItem t in TodayPlan(st)) if (t.LeftMin >= 5 && (best == null || t.LeftMin > best.LeftMin)) best = t;
        if (best != null) { shortWhy = DashState.Dur(best.LeftMin) + " left today"; return best; }
        DateTime today = Today(st);
        string pick = ""; int most = 2;
        foreach (string c in st.Subjects ?? new string[0])
        {
            DateTime last = DateTime.MinValue;
            if (st.Sessions != null) foreach (StudySession s in st.Sessions) if (s.Subject == c && s.Day > last && (End(st, s) - s.Start).TotalMinutes >= 1) last = s.Day;
            int days = last == DateTime.MinValue ? 999 : (today - last).Days;
            if (days > most) { most = days; pick = c; }
        }
        if (pick.Length == 0) return null;
        TodayItem w = new TodayItem();
        w.Course = pick;
        w.Why = shortWhy = most >= 999 ? "not studied yet" : "not studied for " + most.ToString(Inv) + " days";
        return w;
    }

    // The same as one line: the course, and why ("1h 20m left today, exam Mon 28 Dec").
    public static string Suggest(DashState st, out string why)
    {
        string s;
        TodayItem t = SuggestItem(st, out s);
        why = t == null ? "" : (s == t.Why ? s : s + ", " + t.Why);
        return t == null ? "" : t.Course;
    }
}
