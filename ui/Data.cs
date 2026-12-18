// Data passed from PowerShell to the windows.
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

// ============================================================ data passed from PowerShell

public class Segment
{
    public DateTime Start, End;
    public string Kind, Subject = "";
    public Segment(DateTime start, DateTime end, string kind) { Start = start; End = end; Kind = kind; }
    public Segment(DateTime start, DateTime end, string kind, string subject) { Start = start; End = end; Kind = kind; Subject = subject ?? ""; }
}

// A piece of focus time from the timeline, for the Courses view (Day = the study day it counts for).
public class StudySession
{
    public DateTime Day, Start, End;
    public string Subject = "";
    public StudySession(DateTime day, DateTime start, DateTime end, string subject) { Day = day.Date; Start = start; End = end; Subject = subject ?? ""; }
}

// Plus: a focus block and what you noted about it (blocks.csv).
public class BlockInfo
{
    public string Key = "";              // its start (yyyy-MM-ddTHH:mm:ss): the id used by the actions
    public DateTime Start, End;          // End = DateTime.MinValue when it is not known (a crash, an older day)
    public string Course = "", Cycle = "", Goal = "", Done = "", Kind = "", Note = "";
    public int Count, Rating, Distractions;
    public bool Running;                 // the block you are in now
    public bool Logged = true;           // false: focus time from the timeline without a block record
    public double FocusMin;              // focus minutes in it (BlockList fills it in)
    public Dictionary<string, double> PerCourse;   // focus minutes per course in it (BlockList fills it in)
}

// Plus: a deadline (problem set, lab report, project) of a course.
public class DeadlineInfo
{
    public string Id = "", Course = "", Title = "";
    public DateTime Due;                 // the day (and time, if it has one)
    public bool HasTime;
    public DateTime Done = DateTime.MinValue;   // MinValue = not done
    public string Reminded = "";         // "2d" or "day": the reminders already shown
    public bool IsDone { get { return Done != DateTime.MinValue; } }
}

// Plus: a topic to review on day 1, 3, 7 and 21 after studying it.
public class ReviewInfo
{
    public string Id = "", Course = "", Topic = "";
    public DateTime Studied;             // the study day it was learned
    public int[] Days = new int[0];      // the review days (1, 3, 7, 21)
    public bool[] Done = new bool[0];    // which of them are done
    public int NextIndex { get { for (int i = 0; i < Done.Length; i++) if (!Done[i]) return i; return -1; } }
    public DateTime NextDue { get { int i = NextIndex; return i < 0 ? DateTime.MaxValue : Studied.AddDays(Days[i]); } }
}

// Plus: one class (lecture, lab, tutorial) from an imported calendar.
public class ClassInfo
{
    public string Id = "", Course = "", Title = "", Where = "";
    public DateTime Start, End;
    public bool Skipped;                 // "I'm not in class": not counted
    public double Minutes { get { return Skipped ? 0 : (End - Start).TotalMinutes; } }
}

public class DayStat
{
    public DateTime Date;
    public double FocusMin;
    public int Blocks, Water;
    public string[] SubjectNames = new string[0];     // focus minutes per subject from the timeline ("" = no subject)
    public double[] SubjectMinutes = new double[0];
    public DateTime StoppedAt = DateTime.MinValue;    // end of the day's last focus or break
    public DayStat(DateTime date, double focusMin, int blocks, int water) { Date = date; FocusMin = focusMin; Blocks = blocks; Water = water; }
    public bool Active { get { return Blocks > 0 || FocusMin >= 25; } }
}

public class DashState
{
    public string Phase = "focus";   // focus | break | longbreak | paused | away | off | intervals
    public string Title = "", SubText = "", DateText = "", UpNext = "";
    public DateTime PhaseStart = DateTime.Now, PhaseEnd = DateTime.Now, Now = DateTime.Now, DayStart = DateTime.Today;
    public bool LiveClock = true;
    public int BlockIndex, BlocksPerSet;
    public string PresetKey = "", PresetShort = "";
    public string[] PresetKeys = new string[0], PresetShorts = new string[0];
    public int FocusMinutesPerBlock = 50;
    public double TodayFocusMin, FocusGoalMin = 300, WeeklyGoalMin = 1500;
    public int TodayBlocks, Water, WaterGoal = 12, GlassMl = 250, AwayBreakMin = 5, BedRepeatMin = 30;
    public string[] Subjects = new string[0];
    public string[] OldSubjects = new string[0];   // names in the last 7 days of the timeline that are not in Subjects
    public string Subject = "", NoteText = "";
    public string[] ExamNames = new string[0];
    public DateTime[] ExamDates = new DateTime[0];
    public bool BedtimeOn, MiniShow = true, CanExtend, Full;
    public string BedtimeTime = "22:30", ThemeMode = "auto";
    public List<Segment> Segments = new List<Segment>();
    public List<DateTime> WaterTimes = new List<DateTime>();
    public List<DayStat> History = new List<DayStat>();   // oldest first, today last
    public List<StudySession> Sessions = new List<StudySession>();   // all focus time in the timeline, the running piece included

    // Plus: course settings (same order as Subjects), all exams (past ones too) and planning settings
    public double[] CourseWeeklyMin = new double[0];      // 0 = no weekly target
    public string[] CoursePresets = new string[0];        // "" = the default cycle
    public string DefaultPreset = "";
    public string[] PlanExamNames = new string[0], PlanExamCourses = new string[0];
    public DateTime[] PlanExamDates = new DateTime[0];
    public double[] PlanExamTargetMin = new double[0];
    public bool[] PlanExamCourseSet = new bool[0], PlanExamTargetSet = new bool[0];
    public double ExamDefaultMin = 900;
    public int ExamPrepDays = 28;
    public bool AskCourse = true, HasImportSource;

    // Plus: focus blocks (the last 5 weeks), the block you are in, flow and exam practice
    public List<BlockInfo> Blocks = new List<BlockInfo>();
    public string BlockKey = "";          // the running focus block ("" in a break or a pause)
    public string LastBlockKey = "";      // the block to log: the running one, or the last one today
    public string CurGoal = "";           // goal of the running block
    public int CurDistractions;           // distractions counted in the running block
    public string BlockMode = "";         // "" | "flow" (no fixed end) | "practice" (exam practice, no popups)
    public bool DistractWarn = true;      // nudge when a distracting app is in front during focus

    // Plus: the semester, deadlines, spaced reviews and classes (Semester page)
    public string SemesterName = "";
    public DateTime SemesterStart = DateTime.Today, SemesterEnd = DateTime.Today;
    public string[] ArchivedCourses = new string[0], ArchivedTerms = new string[0];
    public List<DeadlineInfo> Deadlines = new List<DeadlineInfo>();
    public List<ReviewInfo> Reviews = new List<ReviewInfo>();
    public List<ClassInfo> Classes = new List<ClassInfo>();
    public string ClassNow = "";          // the course of the class you are in ("" = none)
    public DateTime ClassEnd;
    public bool ClassReview = true;       // the review prompt after a class

    static CultureInfo Inv { get { return CultureInfo.InvariantCulture; } }

    public DateTime Clock() { return LiveClock ? DateTime.Now : Now; }

    public bool Flow { get { return Phase == "focus" && BlockMode == "flow"; } }

    public double RemainingFraction(DateTime now)
    {
        // flow has no end: the ring fills up over 90 minutes instead
        if (Flow) return Math.Max(0, Math.Min(1, (now - PhaseStart).TotalMinutes / 90.0));
        double total = (PhaseEnd - PhaseStart).TotalSeconds;
        if (total <= 0) return 0;
        return Math.Max(0, Math.Min(1, (PhaseEnd - now).TotalSeconds / total));
    }

    public string TimeText(DateTime now)
    {
        if (Phase == "away" || Flow) return Fmt(now - PhaseStart);
        if (PhaseEnd <= PhaseStart && (Phase == "paused" || Phase == "off")) return "--:--";
        TimeSpan r = PhaseEnd - now;
        if (r < TimeSpan.Zero) r = TimeSpan.Zero;
        return Fmt(r);
    }

    static string Fmt(TimeSpan t)
    {
        int total = (int)Math.Ceiling(Math.Max(0, t.TotalSeconds));
        int h = total / 3600, m = (total % 3600) / 60, s = total % 60;
        if (h > 0) return string.Format(Inv, "{0}:{1:00}:{2:00}", h, m, s);
        return string.Format(Inv, "{0:00}:{1:00}", m, s);
    }

    public string PhaseLabel()
    {
        switch (Phase)
        {
            case "focus": return BlockMode == "flow" ? "FLOW" : (BlockMode == "practice" ? "EXAM PRACTICE" : (BlockMode == "review" ? "REVIEW" : "FOCUS"));
            case "break": return "BREAK";
            case "longbreak": return "LONG BREAK";
            case "paused": return ClassNow.Length > 0 ? "IN CLASS" : "PAUSED";
            case "away": return "AWAY";
            case "off": return "OFF HOURS";
            case "intervals": return "NEXT REMINDER";
            default: return (Phase ?? "").ToUpperInvariant();
        }
    }

    public string ShortLabel()
    {
        string l = Phase == "focus" && BlockMode == "practice" ? "PRACTICE" : PhaseLabel();
        if (Phase == "focus" && BlocksPerSet > 0 && BlockMode == "") l += "  " + BlockIndex.ToString(Inv) + "/" + BlocksPerSet.ToString(Inv);
        return l;
    }

    public static string Dur(double minutes)
    {
        int m = (int)Math.Round(Math.Max(0, minutes));
        if (m < 60) return m.ToString(Inv) + "m";
        int h = m / 60, r = m % 60;
        if (r == 0) return h.ToString(Inv) + "h";
        return string.Format(Inv, "{0}h {1:00}m", h, r);
    }
}
