# Study Tracker

A Windows tray app for long study days. It records how long you study each course, shows which courses get your time and which don't, and runs focus/break cycles with health reminders (stand up, look away, drink water, wind down at night). Its popups are **silent and still show in Do Not Disturb**.

- **Courses page:** time per course for each month, every session of each day, and the courses that need time.
- **Dashboard:** today's focus, timeline, last 7 days, 16-week heatmap, streaks and goals.
- **Floating timer** and a tray icon that show the current block.
- Starts automatically when you sign in to Windows.

It comes in editions: **Lite** (everything above) and **Plus** (Lite, plus planning per course and exam; fully offline). A **Pro** edition with online features is planned. See [Editions](#editions).

*Study Tracker was called Health Reminders before. `Start-HealthReminders.vbs` is still there so old shortcuts keep working.*

## Getting started
1. Put the folder where it will stay and double-click `Start-StudyTracker.vbs`. The tray icon and the floating timer appear. (For Plus, see [Editions](#editions).)
2. Run `Install-Startup.ps1` once so it starts at sign-in.
3. Open the dashboard (click the tray icon), click the gear and add your **courses** under *Subjects* (for example `PHYS331`).
4. Before you study, pick the course in the dashboard header (or right-click the floating timer > Subject). Focus time goes to the course picked at that moment.

## Daily use
- **Floating timer:** a small always-on-top pill such as `FOCUS 1/3  23:14`.
  - Click it to open the dashboard. Drag it anywhere; it remembers where you put it.
  - Right-click it for: break now, focus now, +5 min, subject, hide.
  - It hides itself while a video, game or presentation is fullscreen (a normal maximized window doesn't count). Turn this off with `miniTimerHideInFullscreen`.
- **Tray icon:** a pie that empties as the block runs. Blue = focus, green = break, grey = paused or away. Hover over it for the time left and today's totals. Left-click it to open the dashboard.
- **Leaving your desk? Press Win+L.** 5+ minutes locked (or the laptop asleep) counts as a break, and a fresh focus block starts when you come back. A block that was at least half done when you left still counts.
- **Forgot Win+L?** Working on paper without touching the laptop is *not* counted as away. But after 30+ minutes without keyboard or mouse, a popup asks **Were you studying?** when you are back. *No, I was away* takes that time (and any block it completed) out of your stats and shows it as away. If you ignore the popup, the time stays as focus; after 3+ hours it counts as away instead.
- **Counted time you weren't studying?** Drag over that time on the dashboard's timeline (or click a focus part of it) and choose *I wasn't studying*. Or use the tray menu: **I wasn't studying** > the last 15 min / 30 min / hour / 2 hours. That time turns into away and its focus minutes come out of today's stats. A block comes out only if less than half of it is left (the same rule as when a block counts), and if the time runs until now a fresh focus block starts. Taking minutes out of the block you are in means it counts only if half of it was real.
- **Studied away from the laptop?** Drag over that time (or click an away, paused or break part) and choose *I was studying*. The minutes that weren't focus yet are added, under your current subject. No blocks are added.
- Both show a popup with **Undo**; the tray menu's **I wasn't studying** > **Undo** works too.
- **Popups wait for you:** their countdown starts only once you touch the keyboard or mouse, so one that arrives while you work on paper is still there when you look up. Over a fullscreen video or game they time out as usual. A popup that comes while the bedtime popup or *Were you studying?* is open waits until you close it.
- **Popup buttons:**
  - Break popups: **Finish my thought (+5 min)** (up to 2 times per block), **Start break**, **Drank a glass**. If you click *Start break* a minute or more after the break began, the break starts from your click and the minutes in between count as focus.
  - Bedtime popups: **Stopping now** (pauses until tomorrow), **Remind me in 30 min**, **Not tonight**, **Write tomorrow's note**. A bedtime popup still on screen at 04:00 closes itself, and its buttons change nothing once the night is over.
- After a pause ends (including the night pause after *Stopping now*), the next block starts only once you are back at the laptop.
- **Restarts don't lose your place:** after an update, a crash, signing out or a Windows restart, a pause stays, *Not tonight* stays, and on the same day the block or break goes on. The time the app was closed counts like time away (5+ minutes is a break). Signing out, shutting down or *Exit* counts the block you were in if it was at least half done.

## Dashboard
- **Header:** the next exam (*QM midterm in 12 days*, amber when 7 days or less; hover for all exams), your current **subject** (click it to switch), and the cycle.
- **Timer ring:** time left in the current block or break, which block of the set you are in, and buttons for *Take break now / Start focus now*, *+5 min* and *Pause*.
- **Today:** focus time against your daily goal (5 h), completed blocks, and water. Click **+** to add a glass, or click a glass to set the count.
- **Today's timeline:** focus (with its subject), breaks, away and paused time, water drops, and the rest of the current block.
- **Up next:** the next stand-up, break and wind-down times.
- **Streak, this week** (Monday to Sunday, against your weekly goal of 25 h, with last week's total), **7-day average** (over the days you studied in the last 7), **best day.**
- **Last 7 days chart:** bars split by subject (blue = no subject), the goal line, glasses of water, and the time you stopped each night (moon icon: green = within 30 min of your wind-down time, amber = later), with *N of 6 on time*.
- **16-week heatmap** (darker = closer to the goal).
- **Next time, start with:** a line along the bottom for where to continue. Enter, clicking elsewhere or switching to another window saves it; Esc undoes the edit. It appears once, in the first focus popup of your next study day that comes while you are at the laptop.
- Hover over anything for details. **Esc** closes the dashboard.
- **Settings** (gear button), saved right away:
  - cycle, daily and weekly focus goals, water goal
  - bedtime reminder on/off and time (between 30 min and 12 h before the day starts at 04:00, so 16:00 to 03:30)
  - how long away counts as a break
  - theme (Follow Windows, Dark or Light) and the floating timer
  - **subjects** (your courses): type one and press Enter (up to 8). Click one to use it, rename it or merge it into another (the whole history follows). **x** removes it from your list only: its time keeps its name and still shows on the Courses page as a past course. A name that is only in your history (a typo, a removed course) shows as an outlined pill: click it to merge it into a course, add it back, or *Remove the name* (its time then counts as *No subject*; nothing is deleted).
  - **exams**: name and date (`18.12`, `18.12.2026` or `2026-12-18`), then Add; x removes one. A date that has passed is refused (check the year). Past exams are hidden. (Plus: on the Plan page; its Settings have *Course at block start* instead.)

The theme follows Windows' dark/light app mode and applies to the dashboard, popups, floating timer and menus.

## Courses page
Open it with the **Courses** button next to the gear, or *Courses (time per course)...* in the tray menu. Esc goes back to the dashboard. All numbers come from your timeline, so they include time added with *I was studying* and leave out time removed with *I wasn't studying*.

- **Month:** switch with the arrows next to the month name (*This month* jumps back). The line on the right gives the month's total, on how many days you studied and the average per study day.
- **Courses in the month:** one row per course, most time first, with:
  - total time and a bar, and its **share** of the month
  - **days** you studied it and the average **per day** on those days
  - when you **last** studied it (amber when 7+ days ago)

  A course on your list with no time this month says *not studied*. **Needs time** along the bottom names the courses with no time this month, or none for a week or more. Hover over a row for its sessions and best day; click it to rename it or merge it into another course (a grey row is a past course that is not on your list: merge it or add it back).
- **Day detail:** the day you pick (today at first): each course's time and share of the day, and every session with its start, end and length. Back-to-back pieces of the same course count as one session. *Not studied* lists your courses that got no time that day. Change the day with the arrows, the Left/Right arrow keys, or by clicking a day in the grid.
- **Every day:** the whole month as a grid, one row per course, with hours in each cell (darker = more; hover for the exact time) and totals per day and per course. Click a day to see its sessions above.

Time studied without a course picked shows as **No subject**. To give it a course later, drag over it on the dashboard's timeline that day, choose *I wasn't studying*, pick the course, then *I was studying* for the same span. (Plus moves it in one click: see below.)

## Editions
| | Lite | Plus |
|---|---|---|
| Focus/break cycles, health reminders, dashboard, Courses page | yes | yes |
| Pick the course when a block starts (buttons in the focus popup); the floating timer shows the course | | yes |
| Move focus time to another course (any day) | | yes |
| Exams linked to courses, with a study target and progress (**Plan** page) | | yes |
| Weekly hours target and an own cycle per course | | yes |
| Today's time per course on the dashboard (timeline and Focus card in course colors) | | yes |
| Internet, AI, phone | | (Pro, planned) |

Each edition lives in its own folder with its own settings and data, and only one runs at a time: starting one hands over from the one that is running (it saves first). The edition of a folder is in `edition.txt` (none = Lite).

**Install or update Plus** from this folder, in PowerShell:
```
.\Install-Edition.ps1 -Edition plus -Dest "C:\Users\you\Study Tracker Plus" -ImportFrom "C:\path\to\Lite" -Startup -Start
```
- `-ImportFrom` is your Lite folder. At Plus's first start it copies Lite's settings and history (stats, timeline, note, where the block is), so you go on where Lite was. Lite's folder is not changed.
- `-Startup` makes Plus start at sign-in instead of Lite. `-Start` starts it now (Lite hands over within 15 seconds).
- Run the same command again to update Plus: the code is replaced, its settings and data are kept.
- **Back to Lite:** start Lite's launcher (`Start-StudyTracker.vbs`, or `Start-HealthReminders.vbs /restart` in an older Lite folder). Plus hands over. Time you then record in Lite can be brought into Plus later with *Import new time from Lite* (Plus settings): only what Lite recorded after the last import is added, so nothing is counted twice.

## Plus
- **Header tabs:** *Today* (the dashboard), *Blocks*, *Courses* (the Courses page), *Plan*, *Semester*. The course pill shows the course your focus time counts for; the cycle pill shows its numbers (like *90/20*).
- **Course buttons when a block starts:** the focus popup lists your courses, the current one first (with a check mark), and suggests the one that needs time most (for example *Suggested: PHYS210 (1h 49m left today, exam Mon 28 Dec)*). Clicking a course in the first 3 minutes of a block moves the whole block to it, and it takes that course's cycle; later, the course changes from that moment. Turn the buttons off in Settings (*During focus* > *Ask for the course*).
- **Block goal:** *Set a goal* in the focus popup (or *+ Set a goal for this block* under the timer ring) takes one line, like *Griffiths 4.12 - 4.15*. The goal shows under the ring, and the break popup asks *Finished* or *Not yet*. The Blocks page counts how many goals you finish each week.
- **Focus rating and what you did:** the break popup has buttons **1** to **5** (1 = poor, 5 = great) and *Log it...*, which opens the Blocks page on that block: what you did (*Problems, Reading, Lecture review, Lab report, Exam practice*), how many (problems solved, pages read...) and a note. Any block can be logged later, also from earlier days.
- **Distractions:** click the bolt on the right of the floating timer (or its right-click menu) each time you get distracted; the bolt turns into the count. A distracting app in front for a minute during focus (YouTube, Instagram, Netflix, Twitch, TikTok, Reddit, WhatsApp, Discord, Steam and other games...) counts one too, with a quiet nudge: *It's for study* takes it back and allows that app for the rest of the block, *Take my break now* starts the break. The nudge comes again after 5 more minutes. Turn it off in Settings (*During focus* > *Distracting-app nudge*). Nothing about the windows is saved; only the count is.
- **Flow mode:** a block with no fixed end, for long derivations. *Keep going (flow)* on the Blocks page or *Flow: no fixed end for this block* in the tray menu turns the running block into one (or starts one in a break). The ring counts up, a stand-up reminder comes every 30 min, and *Take break now* ends it: the break is about 1/5 of the focus time (5 to 30 min). It counts as a block after 25 min. *Flow* is also one of the cycles, so a course can have it as its own cycle.
- **Exam practice:** a timed mock exam (1 to 3 hours) from *Exam practice...* on the Blocks page, the tray menu, or an exam on the Plan page (*Practice exam for ...*). No popups until it ends: no stand-up, water or bedtime reminders, no *Were you studying?*, and locking the screen doesn't end it. Then a break of about 1/6 of its length, and it is saved as *Exam practice* for that course.
- **Blocks page:** the block you are in (or the one you pick) with its goal, what you did, focus rating and distractions; every block of a day (the arrows or Left/Right keys go to earlier days; focus time from before Plus shows as blocks you can still log); and the week: goals finished, average focus, distractions per block, how much of your logged time was active work, and exam practice. The data is in `blocks.csv`.
- **Floating timer:** shows the course in its color, like `PHYS331  1/2` (or `flow`, `practice`), and the distraction bolt.
- **Plan page:**
  - **Exams:** each exam with the course it counts, how much of its study target is done, and how much a day that leaves. An exam counts the course with the same name (`PHYS 210` counts `PHYS210`; `PHYS 331 midterm` counts `PHYS331`), from 4 weeks before it, or from the day after the same course's previous exam. The default target is 15 h. Click an exam to change its target, pick its course (or none), or remove it. Add exams at the bottom.
  - **Today's plan:** what each exam and weekly target asks of today (as of this morning), with what is done. Click a course to switch to it. **Next** names the course to study now, with a *Switch* button.
  - **This week:** each course against its weekly target. Click a course to set its **weekly target** (hours, or from its ECTS credits: about 1.2 h a week per credit) or its **own cycle** (for example Pomodoro for one course and Extra-deep for another; it applies from the course's next block). The same menu is on the course pills in Settings and the rows of the Courses page.
- **Move time to another course:** click a focus part of today's timeline and choose *This part was another course*, or drag over a span and choose *The focus ... was another course*. On the Courses page, click any session (any day) and choose *Move to ...*. *I was studying* asks which course. All of these offer Undo. Moving time up to now also switches the current course.
- **Today per course:** today's timeline shows focus in course colors with each course's time in the legend, and the Focus card's bar is split by course (hover for the numbers).
- **Deadlines:** problem sets, lab reports and projects for each course with a due date (and a time, if you like: *19.12 17:00*), on the Semester page. A silent reminder comes 2 days before and on the day, with a button to mark it done. The Courses page flags them in its day grid (orange: open, green: done) and names the next one.
- **Spaced review:** after you study a topic, add it on the Semester page (or press *Review later* on a block of the Blocks page; its goal or note is the topic). It comes back for review on day 1, 3, 7 and 21: on those days, the first focus block brings one quiet list of the topics due, with a button for each to mark it reviewed. Late ones stay on the list.
- **Classes from your timetable:** download your timetable as an `.ics` file (from the university portal, or a Google Calendar export `.zip`) and choose *Import .ics file...* on the Semester page. No internet is needed. Events with one of your course names in the title become classes (exams and deadlines in it, like *PHYS 210 Final Exam* or *Problem Set 6 due*, are added to those lists); the rest (holidays, office hours, other events) is left out, and a popup says what was added. Importing the same file again adds nothing twice.
- **Class time, counted apart:** during a class the focus timer waits (the block before it ends there, and counts if half of it was done), no other popups come, and the time shows as *Class* on the timeline and the Courses page (hours per course and day in the tooltips and the day detail), not as study time. *I'm not in class* (in its popup or on the dashboard) keeps the timer going and leaves that class out.
- **Review after class:** when a class ends, *PHYS331 class ended: review your notes for 20 min today?* *Review now* starts a 20-min *Lecture review* block for that course (goal and *what you did* filled in), *In 2 hours* asks once more later, *Not today* skips it. A class that ended while the laptop was off is asked about when you are back that day. Turn it off on the Semester page.
- **Semester and archived courses:** the Semester page shows the semester (Fall: mid-September to January, Spring: mid-February to June, Summer; *Change* sets its name and dates), the week you are in, this week's classes, and your usual week per course. *Archive a course...* takes a finished course off your list (and the limit of 8) at the end of a semester; its time stays in the history, and clicking it brings it back.
- **Active and passive work per course:** the Courses page's *ACTIVE* column shows how much of each course's logged time was active work (problems, exam practice, lab reports) rather than passive (reading, lecture review); hover a row for the hours. The day detail lists what you did for each course that day, like *Problems 1h 30m*.

## Tray menu (right-click)
- Open dashboard, start a focus block now, take my break now
- Drank a glass of water (with undo)
- **Subject**, **Cycle** (Deep 50/10, Pomodoro 25/5, Extra-deep 90/20) and **Bedtime reminder** time (a time set on the dashboard, like 21:00, gets its own line)
- **Courses...** opens the Courses page; Plus: **Blocks...**, **Semester (deadlines, reviews, classes)...**, **Plan...**, **Flow: no fixed end for this block** and **Exam practice** (1 to 3 hours, for the current course)
- Pause, **I wasn't studying** (the last 15 min to 2 hours, *Pick the time on the timeline...* which opens the dashboard, and Undo), resume, floating timer on/off, settings
- Open stats in Excel (a read-only copy, so Excel can't lock the file or rewrite its dates), reload config.json, test popup, exit

## The default cycle (Deep 50/10) and why
| When | Reminder | Why |
|---|---|---|
| Start of each 50-min block | Water on the desk, phone away, posture set, one goal for the block | Fewer interruptions: one decision up front |
| Minute 25 | Stand up 1–2 min and look out a window | Sitting is never longer than about 25 min. Columbia (2023): moving every 30 min helped, every 60 min didn't. Also works as the eye break (20-20-20) |
| Minute 50 | 10-min break: walk, water, look far, stretch, no phone | Scheduled breaks led to less fatigue than ad-hoc ones (Biwer et al. 2023) |
| 60 min without a logged glass | Drink water (popup with a *Drank a glass* button) | Steady sips through the day; the 3 L goal is hard to reach in a few big drinks |
| Every 3 blocks | 25-min long break, away from screens | Short breaks of 10 min or less help mood more than hard thinking; longer breaks do more (Albulescu et al. 2022) |
| 22:30 (default; change it in settings), then every 30 min | Wind down: write where to continue tomorrow, put the laptop away | Sleep is when what you studied gets consolidated |

**Other cycles:**
- Pomodoro 25/5: easier days and reading. Long break of 20 min after 4 blocks.
- Extra-deep 90/20: very long derivations. Stand-up nudges at minutes 30 and 60.

**Daily goal:** 5 h of focus (six 50-min blocks). For comparison, Ericsson's studies of deliberate practice found that experts sustain about 4 hours a day of their hardest practice.

## Water
The daily goal is 12 glasses of 250 ml (3 L). Count glasses from the popups, the dashboard, or the tray menu.

A **Drink water** popup comes if 60 minutes pass without a logged glass (logging one restarts the timer). It shows only during focus blocks, never in the first 10 minutes of a block, never after your wind-down time (set `water.stopAtWindDown` to `false` to change that), and stops once you reach the daily goal. Change the interval with `everyMinutes` of the `water` entry under `intervals` in config.json, or set its `enabled` to `false` to turn it off.

## Your data
- `stats.csv`: one row per day with focus minutes, completed blocks and glasses of water. It uses `;` as the separator, so Excel opens it in columns.
- `timeline.csv`: each day's focus, break, away and paused periods (Plus: and classes; focus and class lines end with the course, if any), the times of each glass, and when each block counted (`block`). The Courses page is built from it.
- `state.txt`: where the schedule is (block, break, pause), so a restart goes on from there.
- `timeline.open`: the timeline part that is still running, saved about once a minute. After a crash it is added to `timeline.csv` at the next start, so at most a minute is lost.
- `note.txt`: the *Next time, start with* note.
- Plus: `deadlines.csv` (each deadline: course, title, due date and time, the day it was done, which reminders came), `reviews.csv` (each topic: course, the day it was studied, the review days done) and `classes.csv` (each class from your timetable: day, start, end, course, title, place, and `1` if you were not in it).
- Plus: `blocks.csv`, one line per focus block: its day, start, end, course, cycle (or `flow`, `practice`, `review`), goal, whether it was finished (`yes`, `partly`, `no`), what you did (`problems`, `reading`, `review`, `lab`, `practice`), how many, the note, the focus rating (1-5) and the distractions. Blocks under a minute with nothing noted are left out.
- Plus: `import-from.txt` (Lite's folder), `import.txt` (up to when Lite's time is in), `timeline.before-import.csv` (the timeline before the last *Import new time from Lite*).
- `stats.csv.bak`: the previous version of `stats.csv`. If `stats.csv` ever can't be read, the app keeps it as `stats.unreadable-<time>.csv` and loads the backup.
- A study day runs 04:00 to 04:00, so studying after midnight counts for the evening before.

## Settings (`config.json`)
Most settings are on the dashboard's settings page. For the rest, edit `config.json` and choose *Reload config.json* in the tray menu. If something in it is wrong (a time like `9:30 PM`, a number like `"5 min"`, or `"false"` in quotes), the reload changes nothing and a popup names the setting.
- `preset`: `deep`, `pomodoro` or `extradeep`. You can also edit the presets themselves or add your own.
- `focusGoalMinutes` (default 300), `weeklyGoalMinutes` (default 1500), `water.goalGlasses`, `water.glassMl`, `water.stopAtWindDown`
- `subjects`, `subject`, `exams` (`[{ "name": "QM midterm", "date": "2026-12-18" }]`): easier to change on the settings page
- Plus: an exam can have `"course"` (the course it counts; `""` = none; without it, the course with the same name) and `"hours"` (its study target). `examTargetHours` (default 15) is the target of exams without one. `courseSettings` (`[{ "name": "PHYS331", "weeklyHours": 7, "cycle": "pomodoro" }]`) holds each course's weekly target and own cycle. `askCourse` (default true): the course buttons in the focus popup. `distractionWarning` (default true): the distracting-app nudge. `distractingApps` replaces its list: parts of a window title (`"YouTube"`), or programs as `"proc:steam"`. A cycle with `"flow": true` runs as flow mode (Plus adds one called `flow` if there is none). `semesterName`, `semesterStart`, `semesterEnd` (`"2026-09-28"`): the semester (by default from the date). `archivedCourses` (`[{ "name": "PHYS101", "term": "Spring 2026" }]`): archived courses. `reviewDays` (default `[1, 3, 7, 21]`): the spaced review days. `classReview` (default true) and `classReviewMinutes` (default 20): the review prompt after a class.
- `theme`: `auto` (follow Windows), `dark` or `light`
- `miniTimerShow`, `miniTimerX`, `miniTimerY`: the floating timer and its position (`null` = bottom-right corner); `miniTimerHideInFullscreen` (default true)
- `bedtime.windDownTime`, `bedtime.repeatMinutes`, `bedtime.windDownEnabled`
- `study.snoozeMinutes`, `study.maxSnoozes`, and all the reminder texts
- `awayBreakMinutes` (default 5): how long locked counts as a break.
- `idleCheckInMinutes` (default 30, 0 = off): how long without keyboard or mouse before *Were you studying?* is asked. `idleAwayAfterHours` (default 3): from this long, an unanswered question counts the time as away.
- `idleCountsAsAwayMinutes` (default 0 = off): set it, for example to 10, if you'd like no keyboard or mouse input to count as away right away, without asking.
- `activeHours`: limit reminders to certain hours.
- `mode`: `"intervals"` switches to independent timers instead of cycles (eyes 20, walk 30, posture 45, water 60, stretch 60, long break 120 min).
- `notifyStyle`: `"toast"` uses normal Windows notifications instead. These are hidden by Do Not Disturb and have no buttons, so *Were you studying?* and Undo still use the app's own popup.

## Files
- `StudyTracker.ps1` starts the app; the rest of it is in `app\*.ps1` (one file per part: config, stats, timeline, study cycle, courses, plan, import, tray...).
- `ui\*.cs` hold the dashboard, Plan and Courses pages, floating timer, popups and tray icon code. They are compiled when the app starts.
- `Start-StudyTracker.vbs` starts the app without a console window. If a copy (of any edition) is running, it saves where it was and closes, and the new one goes on from there, so this is also how an update is applied. `Start-HealthReminders.vbs` does the same for shortcuts made before the rename (with `/restart`).
- `Install-Startup.ps1` adds this folder's edition to startup (and removes the other editions from it). Use `-Uninstall` to remove it.
- `Install-Edition.ps1` installs or updates an edition in its own folder (see [Editions](#editions)). `edition.txt` says which edition a folder is.
- `StudyTracker.log` records starts and any errors (a repeated error is written once with a count). Over 1 MB, it moves to `StudyTracker.old.log` at the next start.

## Sharing the app
The app has no paths tied to one computer or user: the scripts find their own folder, and `Install-Startup.ps1` uses the Startup folder of whoever runs it. To give it to someone:
1. Copy only the app files: `StudyTracker.ps1`, the `app` and `ui` folders, `Start-StudyTracker.vbs`, `Install-Startup.ps1`, `Install-Edition.ps1`, `README.md`, `config.json` and `edition.txt` (if there is one).
2. **Leave out your own data:** `stats.csv`, `stats.csv.bak`, `timeline.csv`, `timeline.open`, `state.txt`, `note.txt`, Plus's `blocks.csv`, `deadlines.csv`, `reviews.csv` and `classes.csv`, the `import*.txt` files and `StudyTracker.log`. They hold your study history. The app creates new empty ones on its first start. The `.gitignore` keeps them out of Git.
3. In the copied `config.json`, clear your own `subjects`, `subject` and `exams`, and set `miniTimerX` and `miniTimerY` to `null` (your timer position may be off their screen; the app then falls back to the bottom-right corner anyway).
4. They put the folder where it will stay, double-click `Start-StudyTracker.vbs` to try it, and run `Install-Startup.ps1` to start it at sign-in.

## Problems and fixes
Check `StudyTracker.log` first (`HealthReminders.log` in an older Lite folder): starts, stops and errors are written there.

| Problem | Likely cause | Fix |
|---|---|---|
| It takes up to 15 seconds to appear | Another copy (or edition) was running and is handing over | Wait; the one you started takes over where the other one was |
| Nothing starts and the log says *Could not compile the ui\*.cs files* | A file in `ui` was changed or damaged, or saved with non-ASCII characters | Restore the file from Git or the original copy (or run `Install-Edition.ps1` again) |
| Blocked or deleted by antivirus, or a company PC refuses it | The launcher runs PowerShell hidden with `-ExecutionPolicy Bypass`, which some security tools or policies block | Allow the folder in the antivirus, or ask the PC's admin. On a managed PC it may not be allowed at all |
| It no longer starts at sign-in | The folder was moved or renamed, so the startup shortcut points to the old place | Run `Install-Startup.ps1` again from the new folder |
| *Reload config.json* changes nothing and a popup names a setting | A wrong value in `config.json` | Fix the named setting (see *Settings*) and reload again |
| A course you removed shows as *No subject* | *Remove the name* was used on it, which clears its name from the history (the time stays) | Pick that time on the timeline and use *I was studying* with the right course, or ask for the lines in `timeline.csv` to be renamed (with the app closed) |
| An old or misspelled course name still shows on the Courses page | Its name is still on some past study time | Click its row (or its outlined pill in Settings) and merge it into the right course |
| An edit to `stats.csv` or `timeline.csv` disappears | The running app rewrites the whole file from memory | Exit the app from the tray menu, edit the file, then start it again |
| Excel shows an old copy of the stats | *Open stats in Excel* opens a read-only copy made at that moment | Open it again from the tray menu |
| The floating timer is gone | It is hidden, or a fullscreen app is open | Tray menu > floating timer on, or leave fullscreen |
| Time spent away counts as focus | The PC was not locked, and the *Were you studying?* question was ignored | Press Win+L when leaving; fix past time with *I wasn't studying* |
| After `/restart` the log says the running copy did not close within 45 s | The old copy was busy (for example a popup was open) | The old copy keeps running; try `/restart` again a little later |

## Limitations
- **Windows only.** It uses Windows PowerShell, Windows Forms and Windows' own APIs. There is no Mac, Linux or phone version.
- **One computer.** Stats live in this folder; nothing syncs between devices or to the cloud.
- **Away is detected only by** Win+L, sleep, sign-out, or no keyboard or mouse input (the *Were you studying?* question). It cannot tell reading on paper from being out of the room unless you tell it.
- **The study day starts at 04:00**, and the bedtime reminder must be 30 min to 12 h before that.
- **Up to 8 courses** in your list (past courses in the history have no limit).
- **One course at a time:** focus time goes to the course picked in the header; switch it when you change course.
- **Data files must not be edited while the app runs** (they are rewritten from memory).
- **Popups appear on the main screen**, in the bottom-right corner.
- Only the app's own popups have buttons and show in Do Not Disturb; with `notifyStyle: "toast"` Windows notifications are used, which DND hides.
- The texts are in English only.

## Compatibility and conflicts
- **Needs:** Windows 10 or 11 with Windows PowerShell 5.1 (`powershell.exe`), Windows Script Host (`wscript.exe`) and .NET Framework 4.x. All of these come with Windows. PowerShell 7 is not used and not needed. No admin rights and no internet connection are needed.
- **Hardware:** nothing special; it uses very little CPU and memory and checks the time every 15 s. It is DPI-aware, so it stays sharp on high-resolution screens.
- **Tested on:** Windows 11 with Turkish regional settings and an English display language, on one laptop screen. Other setups are expected to work but have **not been tested**: multiple monitors, other regional settings, Windows 10, and screen scaling changed while it runs.
- **Possible conflicts (not tested):**
  - Antivirus or endpoint protection may flag the hidden PowerShell launch (see *Problems and fixes*).
  - Other always-on-top windows (another timer, a screen recorder overlay) can cover the floating timer or the popups.
  - Fullscreen is detected the way Windows detects it for its own notifications (games, videos and presentations). A borderless window that Windows doesn't treat as fullscreen won't hide the timer.
  - Focus-tracking or idle-tracking apps that send fake input (mouse jigglers) stop the app from noticing you are away.
  - Cloud-synced folders (OneDrive, Dropbox) can briefly lock the data files while syncing; keep the folder out of sync if you see errors writing them in the log.
