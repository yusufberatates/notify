// The tray icon (a pie of the time left).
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

// ============================================================ tray icon art

public static class TrayArt
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    public static Icon Make(string phase, double remaining)
    {
        return MakeSized(Math.Max(16, SystemInformation.SmallIconSize.Width), phase, remaining);
    }

    // A small "time left" pie: full at the start of a block, empty when the break is due.
    public static Icon MakeSized(int n, string phase, double remaining)
    {
        Palette p = Theme.Current;
        using (Bitmap bmp = new Bitmap(n, n))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float pad = n * 0.06f;
                RectangleF r = new RectangleF(pad, pad, n - 2 * pad, n - 2 * pad);
                Color c = p.Kind(phase);
                using (SolidBrush faint = new SolidBrush(Color.FromArgb(95, c))) { g.FillEllipse(faint, r); }
                using (SolidBrush b = new SolidBrush(c))
                {
                    if (phase == "paused" || phase == "off")
                    {
                        float bw = n * 0.13f, bh = n * 0.42f, top = n / 2f - bh / 2f;
                        g.FillRectangle(b, n / 2f - bw * 1.45f, top, bw, bh);
                        g.FillRectangle(b, n / 2f + bw * 0.45f, top, bw, bh);
                    }
                    else
                    {
                        float sweep = (float)(360.0 * Math.Max(0, Math.Min(1, remaining)));
                        if (sweep >= 359.5f) g.FillEllipse(b, r);
                        else if (sweep > 0.5f) g.FillPie(b, r.X, r.Y, r.Width, r.Height, -90f, sweep);
                    }
                }
            }
            IntPtr h = bmp.GetHicon();
            Icon tmp = Icon.FromHandle(h);
            Icon copy = (Icon)tmp.Clone();
            tmp.Dispose();
            DestroyIcon(h);
            return copy;
        }
    }
}
