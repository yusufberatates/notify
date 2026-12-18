// Plus: reads an .ics calendar file (a university timetable, a Google Calendar export) that you
// downloaded yourself. Nothing is fetched from the internet.
// Part of Study Tracker (compiled at startup with Add-Type, all files in ui\ together).
// Keep this file ASCII-only: Windows PowerShell 5.1 may read it with the ANSI code page.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// One occurrence of a calendar event (a weekly class gives one per week).
public class IcsEvent
{
    public string Uid = "", Summary = "", Where = "";
    public DateTime Start, End;          // local time
    public bool AllDay, Recurring;
}

public static class Ics
{
    static CultureInfo Inv { get { return CultureInfo.InvariantCulture; } }

    class Raw
    {
        public string Uid = "", Summary = "", Where = "", RRule = "", Status = "";
        public DateTime Start, End, RecurrenceId = DateTime.MinValue;
        public bool AllDay, HasEnd;
        public TimeSpan Duration = TimeSpan.Zero;
        public List<DateTime> ExDates = new List<DateTime>();
    }

    // All occurrences from the file's text, in time order. Weekly and daily repeats are expanded up to
    // their end (at most a year and 500 times); other repeats keep only their first time.
    public static List<IcsEvent> Parse(string text)
    {
        List<Raw> raws = new List<Raw>();
        Raw cur = null;
        int depth = 0;   // inside a VALARM or other block within the event
        foreach (string line in Unfold(text))
        {
            if (line.Length == 0) continue;
            if (line == "BEGIN:VEVENT") { cur = new Raw(); depth = 0; continue; }
            if (cur == null) continue;
            if (line == "END:VEVENT") { if (cur.Start != DateTime.MinValue) raws.Add(cur); cur = null; continue; }
            if (line.StartsWith("BEGIN:", StringComparison.Ordinal)) { depth++; continue; }
            if (line.StartsWith("END:", StringComparison.Ordinal)) { if (depth > 0) depth--; continue; }
            if (depth > 0) continue;
            int colon = IndexOfValueColon(line);
            if (colon < 0) continue;
            string head = line.Substring(0, colon), value = line.Substring(colon + 1);
            string[] hp = head.Split(';');
            string name = hp[0].ToUpperInvariant();
            string tzid = "", valueType = "";
            for (int i = 1; i < hp.Length; i++)
            {
                int eq = hp[i].IndexOf('=');
                if (eq < 0) continue;
                string pn = hp[i].Substring(0, eq).ToUpperInvariant(), pv = hp[i].Substring(eq + 1).Trim('"');
                if (pn == "TZID") tzid = pv;
                else if (pn == "VALUE") valueType = pv.ToUpperInvariant();
            }
            bool allDay;
            switch (name)
            {
                case "UID": cur.Uid = value; break;
                case "SUMMARY": cur.Summary = Unescape(value); break;
                case "LOCATION": cur.Where = Unescape(value); break;
                case "STATUS": cur.Status = value.ToUpperInvariant(); break;
                case "RRULE": cur.RRule = value.ToUpperInvariant(); break;
                case "DTSTART": cur.Start = ParseTime(value, tzid, valueType, out allDay); cur.AllDay = allDay; break;
                case "DTEND": cur.End = ParseTime(value, tzid, valueType, out allDay); cur.HasEnd = cur.End != DateTime.MinValue; break;
                case "DURATION": cur.Duration = ParseDuration(value); break;
                case "RECURRENCE-ID": cur.RecurrenceId = ParseTime(value, tzid, valueType, out allDay); break;
                case "EXDATE":
                    foreach (string v in value.Split(','))
                    {
                        DateTime x = ParseTime(v, tzid, valueType, out allDay);
                        if (x != DateTime.MinValue) cur.ExDates.Add(x);
                    }
                    break;
            }
        }

        // a changed or cancelled single time of a repeating event replaces that time
        Dictionary<string, List<DateTime>> moved = new Dictionary<string, List<DateTime>>();
        foreach (Raw r in raws)
        {
            if (r.RecurrenceId == DateTime.MinValue || r.Uid.Length == 0) continue;
            List<DateTime> l;
            if (!moved.TryGetValue(r.Uid, out l)) { l = new List<DateTime>(); moved[r.Uid] = l; }
            l.Add(r.RecurrenceId);
        }

        List<IcsEvent> list = new List<IcsEvent>();
        foreach (Raw r in raws)
        {
            if (r.Status == "CANCELLED") continue;
            TimeSpan len = r.HasEnd && r.End > r.Start ? r.End - r.Start : (r.Duration > TimeSpan.Zero ? r.Duration : (r.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero));
            List<DateTime> skip = new List<DateTime>(r.ExDates);
            List<DateTime> mv;
            if (r.RecurrenceId == DateTime.MinValue && moved.TryGetValue(r.Uid, out mv)) skip.AddRange(mv);
            List<DateTime> starts = r.RecurrenceId == DateTime.MinValue && r.RRule.Length > 0 ? Expand(r.Start, r.RRule) : new List<DateTime> { r.Start };
            foreach (DateTime s in starts)
            {
                bool excluded = false;
                foreach (DateTime x in skip) if (x == s || (r.AllDay && x.Date == s.Date)) { excluded = true; break; }
                if (excluded) continue;
                IcsEvent e = new IcsEvent();
                e.Uid = r.Uid; e.Summary = r.Summary; e.Where = r.Where;
                e.Start = s; e.End = s + len; e.AllDay = r.AllDay; e.Recurring = starts.Count > 1;
                list.Add(e);
            }
        }
        list.Sort(delegate(IcsEvent a, IcsEvent b) { return a.Start.CompareTo(b.Start); });
        return list;
    }

    // Lines that continue on the next line (starting with a space or a tab) are joined.
    static List<string> Unfold(string text)
    {
        List<string> lines = new List<string>();
        if (string.IsNullOrEmpty(text)) return lines;
        string[] raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (string l in raw)
        {
            if (l.Length > 0 && (l[0] == ' ' || l[0] == '\t') && lines.Count > 0) lines[lines.Count - 1] += l.Substring(1);
            else lines.Add(l);
        }
        return lines;
    }

    // The colon that ends the name and parameters (a quoted parameter may hold one).
    static int IndexOfValueColon(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) return i;
        }
        return -1;
    }

    static string Unescape(string v)
    {
        StringBuilder b = new StringBuilder();
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] == '\\' && i + 1 < v.Length)
            {
                char n = v[++i];
                if (n == 'n' || n == 'N') b.Append(' ');
                else b.Append(n);
            }
            else b.Append(v[i]);
        }
        return b.ToString().Trim();
    }

    // 20261228 (a whole day), 20260928T093000 (local or in TZID), 20260928T063000Z (UTC).
    static DateTime ParseTime(string v, string tzid, string valueType, out bool allDay)
    {
        allDay = false;
        v = v.Trim();
        DateTime t;
        if (valueType == "DATE" || (v.Length == 8 && v.IndexOf('T') < 0))
        {
            allDay = true;
            return DateTime.TryParseExact(v, "yyyyMMdd", Inv, DateTimeStyles.None, out t) ? t : DateTime.MinValue;
        }
        bool utc = v.EndsWith("Z", StringComparison.OrdinalIgnoreCase);
        string core = utc ? v.Substring(0, v.Length - 1) : v;
        if (!DateTime.TryParseExact(core, new string[] { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm" }, Inv, DateTimeStyles.None, out t)) return DateTime.MinValue;
        if (utc) return DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime();
        if (tzid.Length > 0)
        {
            TimeZoneInfo z = FindZone(tzid);
            if (z != null && z.Id != TimeZoneInfo.Local.Id)
            {
                try { return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), z, TimeZoneInfo.Local); }
                catch (ArgumentException) { }
            }
        }
        return t;   // local ("floating") time
    }

    // Windows zone names, and the common IANA names of calendars made in Turkey and Europe.
    static TimeZoneInfo FindZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (Exception) { }
        string win = null;
        switch (id)
        {
            case "Europe/Istanbul": case "Asia/Istanbul": case "Turkey": win = "Turkey Standard Time"; break;
            case "UTC": case "Etc/UTC": case "GMT": case "Etc/GMT": return TimeZoneInfo.Utc;
            case "Europe/London": win = "GMT Standard Time"; break;
            case "Europe/Berlin": case "Europe/Paris": case "Europe/Amsterdam": case "Europe/Rome": case "Europe/Madrid": case "Europe/Vienna": win = "W. Europe Standard Time"; break;
            case "Europe/Athens": case "Europe/Bucharest": case "Europe/Helsinki": win = "GTB Standard Time"; break;
            case "America/New_York": win = "Eastern Standard Time"; break;
            case "America/Chicago": win = "Central Standard Time"; break;
            case "America/Los_Angeles": win = "Pacific Standard Time"; break;
        }
        if (win == null) return null;
        try { return TimeZoneInfo.FindSystemTimeZoneById(win); } catch (Exception) { return null; }
    }

    // PT1H50M, P1D, PT90M
    static TimeSpan ParseDuration(string v)
    {
        v = v.Trim().ToUpperInvariant();
        bool neg = v.StartsWith("-");
        if (neg || v.StartsWith("+")) v = v.Substring(1);
        if (!v.StartsWith("P")) return TimeSpan.Zero;
        TimeSpan t = TimeSpan.Zero;
        int num = 0;
        bool time = false;
        for (int i = 1; i < v.Length; i++)
        {
            char c = v[i];
            if (char.IsDigit(c)) { num = num * 10 + (c - '0'); continue; }
            switch (c)
            {
                case 'T': time = true; break;
                case 'W': t += TimeSpan.FromDays(7 * num); break;
                case 'D': t += TimeSpan.FromDays(num); break;
                case 'H': t += TimeSpan.FromHours(num); break;
                case 'M': if (time) t += TimeSpan.FromMinutes(num); break;
                case 'S': t += TimeSpan.FromSeconds(num); break;
            }
            num = 0;
        }
        return neg ? TimeSpan.Zero : t;
    }

    static readonly string[] DayCodes = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    // The start times of a repeating event: FREQ=WEEKLY (BYDAY, INTERVAL) or DAILY, up to UNTIL or COUNT.
    static List<DateTime> Expand(DateTime start, string rule)
    {
        List<DateTime> res = new List<DateTime>();
        string freq = "", byday = "";
        int interval = 1, count = 0;
        DateTime until = start.AddYears(1);
        foreach (string part in rule.Split(';'))
        {
            int eq = part.IndexOf('=');
            if (eq < 0) continue;
            string k = part.Substring(0, eq), v = part.Substring(eq + 1);
            int n;
            bool ad;
            switch (k)
            {
                case "FREQ": freq = v; break;
                case "BYDAY": byday = v; break;
                case "INTERVAL": if (int.TryParse(v, NumberStyles.Integer, Inv, out n) && n > 0) interval = n; break;
                case "COUNT": if (int.TryParse(v, NumberStyles.Integer, Inv, out n) && n > 0) count = n; break;
                case "UNTIL":
                    DateTime u = ParseTime(v, "", "", out ad);
                    if (u != DateTime.MinValue) { if (ad) u = u.AddDays(1).AddSeconds(-1); if (u < until) until = u; }
                    break;
            }
        }
        int max = count > 0 ? Math.Min(count, 500) : 500;
        if (freq == "DAILY")
        {
            for (DateTime t = start; t <= until && res.Count < max; t = t.AddDays(interval)) res.Add(t);
            return res;
        }
        if (freq != "WEEKLY") { res.Add(start); return res; }
        List<int> days = new List<int>();
        foreach (string d in byday.Split(','))
        {
            string code = d.Trim();
            if (code.Length > 2) code = code.Substring(code.Length - 2);   // "1MO" style prefixes are not used weekly
            int i = Array.IndexOf(DayCodes, code);
            if (i >= 0 && !days.Contains(i)) days.Add(i);
        }
        if (days.Count == 0) days.Add((int)start.DayOfWeek);
        days.Sort(delegate(int a, int b) { return ((a + 6) % 7).CompareTo((b + 6) % 7); });   // Monday first
        DateTime weekStart = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7));
        for (int w = 0; w < 60 && res.Count < max; w += interval)
        {
            foreach (int d in days)
            {
                DateTime t = weekStart.AddDays(7 * w + ((d + 6) % 7)) + start.TimeOfDay;
                if (t < start) continue;
                if (t > until || res.Count >= max) return res;
                res.Add(t);
            }
        }
        return res;
    }

    // The course an event is for: a course name in its title, like "PHYS 331 Lecture" or
    // "Quantum Mechanics (PHYS331)". Empty if none.
    public static string MatchCourse(string summary, string[] courses)
    {
        if (string.IsNullOrEmpty(summary) || courses == null) return "";
        List<string> tokens = new List<string>();
        StringBuilder b = new StringBuilder();
        foreach (char c in summary)
        {
            if (char.IsLetterOrDigit(c)) { b.Append(char.ToUpperInvariant(c)); continue; }
            if (b.Length > 0) { tokens.Add(b.ToString()); b.Length = 0; }
        }
        if (b.Length > 0) tokens.Add(b.ToString());
        string best = "";
        int bestLen = 0;
        foreach (string course in courses)
        {
            string n = Planner.Norm(course);
            if (n.Length < 3) continue;
            for (int i = 0; i < tokens.Count; i++)
            {
                string joined = "";
                for (int j = i; j < tokens.Count && j < i + 3; j++)
                {
                    joined += tokens[j];
                    if (joined == n && n.Length > bestLen) { best = course; bestLen = n.Length; }
                    if (joined.Length >= n.Length) break;
                }
            }
        }
        return best;
    }
}
