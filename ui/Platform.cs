// Windows helpers: idle time, DPI, fullscreen check, session events, UI actions.
// Part of Study Tracker (compiled at startup with Add-Type, all files in ui\ together).
// Keep this file ASCII-only: Windows PowerShell 5.1 may read it with the ANSI code page.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// ============================================================ platform helpers

public static class NativeHelpers
{
    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)]
    static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr memory);

    // A menu opened from a window that is not in the foreground would not close when you click elsewhere.
    public static void Foreground(IntPtr h) { try { SetForegroundWindow(h); } catch { } }

    public static double IdleSeconds()
    {
        LASTINPUTINFO l = new LASTINPUTINFO();
        l.cbSize = (uint)Marshal.SizeOf(l);
        if (!GetLastInputInfo(ref l)) return 0;
        return unchecked((uint)Environment.TickCount - l.dwTime) / 1000.0;
    }

    // Crisp text on scaled displays (otherwise Windows stretches the windows and they look blurry).
    public static void MakeDpiAware() { try { SetProcessDPIAware(); } catch { } }

    public static float Scale()
    {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { return g.DpiX / 96f; }
    }

    // 1 = this session is locked, 0 = unlocked, -1 = unknown. Cheaper than looking for LogonUI.exe.
    // WTSINFOEXW: DWORD Level, then a union that holds 64-bit fields (so it starts at offset 8):
    // SessionId (8), SessionState (12), SessionFlags (16). Flags: 0 = locked, 1 = unlocked.
    public static int SessionLockState()
    {
        IntPtr buf = IntPtr.Zero;
        int bytes;
        try
        {
            if (!WTSQuerySessionInformationW(IntPtr.Zero, -1, 25 /* WTSSessionInfoEx */, out buf, out bytes) || buf == IntPtr.Zero || bytes < 20) return -1;
            if (Marshal.ReadInt32(buf, 0) != 1) return -1;
            int flags = Marshal.ReadInt32(buf, 16);
            if (flags == 0) return 1;
            if (flags == 1) return 0;
            return -1;
        }
        catch { return -1; }
        finally { if (buf != IntPtr.Zero) { try { WTSFreeMemory(buf); } catch { } } }
    }

    // States 2 (busy: a fullscreen app), 3 (fullscreen Direct3D) and 4 (presentation mode) mean fullscreen.
    // A normal maximized window with a title bar does not count (with an auto-hiding taskbar it fills the screen too).
    public static bool IsFullscreenState(int state, bool zoomedWithCaption)
    {
        return (state == 2 || state == 3 || state == 4) && !zoomedWithCaption;
    }

    // The window in front: "process|title" (Plus: the distracting-app warning). Nothing is stored or sent anywhere.
    public static string ForegroundApp()
    {
        try
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return "";
            StringBuilder sb = new StringBuilder(512);
            GetWindowTextW(fg, sb, sb.Capacity);
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            string proc = "";
            try { using (System.Diagnostics.Process pr = System.Diagnostics.Process.GetProcessById((int)pid)) { proc = pr.ProcessName; } } catch { }
            return proc + "|" + sb.ToString();
        }
        catch { return ""; }
    }

    public static bool FullscreenAppActive()
    {
        try
        {
            int state;
            if (SHQueryUserNotificationState(out state) != 0) return false;
            if (state != 2 && state != 3 && state != 4) return false;
            IntPtr fg = GetForegroundWindow();
            bool zoomedWithCaption = fg != IntPtr.Zero && IsZoomed(fg) && (GetWindowLong(fg, -16) & 0x00C00000) == 0x00C00000;
            return IsFullscreenState(state, zoomedWithCaption);
        }
        catch { return false; }
    }
}

public static class Dwm
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    // Windows 11 rounded corners for borderless windows.
    public static void Round(IntPtr h) { try { int v = 2; DwmSetWindowAttribute(h, 33, ref v, 4); } catch { } }

    // Dark title bar when the dark theme is used.
    public static void DarkTitle(IntPtr h, bool dark) { try { int v = dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref v, 4); } catch { } }
}

// Knows whether the screen is locked (Win+L), which the app counts as being away on a break.
public class SessionWatcher : NativeWindow
{
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hWnd, int dwFlags);

    public static volatile bool IsLocked;
    static SessionWatcher instance;

    public static void Start()
    {
        if (instance != null) return;
        instance = new SessionWatcher();
        instance.CreateHandle(new CreateParams());
        try { WTSRegisterSessionNotification(instance.Handle, 0); } catch { }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x02B1) // WM_WTSSESSION_CHANGE
        {
            int code = m.WParam.ToInt32();
            if (code == 7) IsLocked = true;        // WTS_SESSION_LOCK
            else if (code == 8) IsLocked = false;  // WTS_SESSION_UNLOCK
        }
        else if (m.Msg == 0x0016 && m.WParam != IntPtr.Zero) // WM_ENDSESSION: shutting down or signing out
        {
            Ui.Raise("sessionend", "");
        }
        base.WndProc(ref m);
    }
}

// Actions from the dashboard, floating timer and menus go back to PowerShell through here.
// Which edition this is: set by StudyTracker.ps1 right after compiling (edition.txt).
public static class App
{
    public static string Edition = "lite";
    public static bool Plus { get { return Edition == "plus" || Edition == "pro"; } }   // Plus features (Pro has them too)
    public static string EditionName { get { return Edition == "plus" ? "Plus" : (Edition == "pro" ? "Pro" : "Lite"); } }
    public static string Name { get { return "Study Tracker " + EditionName; } }
}

public static class Ui
{
    public static Action<string, string> OnAction;
    public static void Raise(string action, string arg)
    {
        if (OnAction == null) return;
        try { OnAction(action, arg ?? ""); } catch (Exception) { }
    }
}
