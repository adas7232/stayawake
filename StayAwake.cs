// StayAwake - keeps your PC and screen awake with quick hour-based timers,
// custom duration or "Until" clock time, keep-screen-on toggle, pause/resume,
// light/dark theme, Windows startup + auto-start Awake, and system tray controls.
// Build: run build.bat (uses the C# 5 compiler built into Windows, no installs needed).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace StayAwakeApp
{
    internal static class NativeMethods
    {
        public const uint ES_CONTINUOUS = 0x80000000;
        public const uint ES_SYSTEM_REQUIRED = 0x00000001;
        public const uint ES_DISPLAY_REQUIRED = 0x00000002;

        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;

        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint SetThreadExecutionState(uint esFlags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("shcore.dll")]
        public static extern int SetProcessDpiAwareness(int value);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        public static void EnableDpiAwareness()
        {
            try
            {
                // PROCESS_PER_MONITOR_DPI_AWARE = 2
                SetProcessDpiAwareness(2);
                return;
            }
            catch (Exception)
            {
            }
            try
            {
                SetProcessDPIAware();
            }
            catch (Exception)
            {
            }
        }

        public static void ApplyTitleBarTheme(IntPtr handle, bool isDark)
        {
            if (handle == IntPtr.Zero) return;
            try
            {
                int useDark = isDark ? 1 : 0;
                int hr = DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
                if (hr != 0)
                {
                    DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
                }
            }
            catch (Exception)
            {
            }
        }
    }

    internal static class AppSettings
    {
        private const string SettingsKeyPath = "Software\\StayAwake";
        private const string RunKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string AppRegName = "StayAwake";
        private const string PersonalizeKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize";

        public static bool KeepScreenOn = true;
        public static bool AutoStartAwake = false;
        public static string AutoStartMode = "Indefinite";
        public static int LastDurationMinutes = 120;
        public static string ThemeMode = "System";

        public static void Load()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsKeyPath, false))
                {
                    if (key != null)
                    {
                        KeepScreenOn = ReadInt(key, "KeepScreenOn", 1) != 0;
                        AutoStartAwake = ReadInt(key, "AutoStartAwake", 0) != 0;
                        string mode = key.GetValue("AutoStartMode") as string;
                        if (!string.IsNullOrEmpty(mode)) AutoStartMode = mode;
                        int lastMin = ReadInt(key, "LastDurationMinutes", 120);
                        if (lastMin == -1 || (lastMin >= 1 && lastMin <= 14400))
                        {
                            LastDurationMinutes = lastMin;
                        }
                        string theme = key.GetValue("ThemeMode") as string;
                        if (theme == "Dark" || theme == "Light" || theme == "System")
                        {
                            ThemeMode = theme;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        public static void Save()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsKeyPath))
                {
                    if (key != null)
                    {
                        key.SetValue("KeepScreenOn", KeepScreenOn ? 1 : 0, RegistryValueKind.DWord);
                        key.SetValue("AutoStartAwake", AutoStartAwake ? 1 : 0, RegistryValueKind.DWord);
                        key.SetValue("AutoStartMode", AutoStartMode ?? "Indefinite", RegistryValueKind.String);
                        key.SetValue("LastDurationMinutes", LastDurationMinutes, RegistryValueKind.DWord);
                        key.SetValue("ThemeMode", ThemeMode ?? "System", RegistryValueKind.String);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private static int ReadInt(RegistryKey key, string name, int fallback)
        {
            object v = key.GetValue(name);
            if (v is int) return (int)v;
            int parsed;
            if (v != null && int.TryParse(v.ToString(), out parsed)) return parsed;
            return fallback;
        }

        public static bool IsEffectiveDark()
        {
            if (ThemeMode == "Dark") return true;
            if (ThemeMode == "Light") return false;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, false))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("AppsUseLightTheme");
                        if (v is int) return ((int)v) == 0;
                    }
                }
            }
            catch (Exception)
            {
            }
            return true;
        }

        public static string ExpectedRunCommand()
        {
            return "\"" + Application.ExecutablePath + "\" /tray";
        }

        public static bool IsStartupEnabledAndHeal()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppRegName);
                    if (val == null) return false;
                    string current = val.ToString();
                    string expected = ExpectedRunCommand();
                    if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            using (RegistryKey writeKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                            {
                                if (writeKey != null)
                                {
                                    writeKey.SetValue(AppRegName, expected, RegistryValueKind.String);
                                }
                            }
                        }
                        catch (Exception)
                        {
                        }
                    }
                    return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void SetStartupEnabled(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (key == null) return;
                if (enabled)
                {
                    key.SetValue(AppRegName, ExpectedRunCommand(), RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(AppRegName, false);
                }
            }
        }
    }

    internal class ThemePalette
    {
        public bool IsDark;
        public Color Bg;
        public Color Card;
        public Color CardBorder;
        public Color Divider;
        public Color TextPrimary;
        public Color TextSecondary;
        public Color TextMuted;
        public Color Accent;
        public Color AccentHover;
        public Color AccentSoft;
        public Color AccentSoftText;
        public Color Active;
        public Color ActiveSoft;
        public Color ActiveText;
        public Color Paused;
        public Color PausedSoft;
        public Color PausedText;
        public Color Danger;
        public Color DangerHover;
        public Color ButtonBg;
        public Color ButtonHover;
        public Color ButtonBorder;
        public Color InputBg;
        public Color InputBorder;
        public Color TrackBg;
        public Color SwitchOff;
        public Color SwitchOffHover;
        public Color SegmentBg;
        public Color IdleBadgeBg;
        public Color IdleBadgeText;

        public static ThemePalette Create(bool dark)
        {
            ThemePalette p = new ThemePalette();
            p.IsDark = dark;
            if (dark)
            {
                p.Bg = Color.FromArgb(15, 23, 42);             // #0F172A
                p.Card = Color.FromArgb(30, 41, 59);           // #1E293B
                p.CardBorder = Color.FromArgb(51, 65, 85);     // #334155
                p.Divider = Color.FromArgb(51, 65, 85);        // #334155
                p.TextPrimary = Color.FromArgb(248, 250, 252); // #F8FAFC
                p.TextSecondary = Color.FromArgb(148, 163, 184); // #94A3B8
                p.TextMuted = Color.FromArgb(100, 116, 139);   // #64748B
                p.Accent = Color.FromArgb(59, 130, 246);       // #3B82F6
                p.AccentHover = Color.FromArgb(37, 99, 235);   // #2563EB
                p.AccentSoft = Color.FromArgb(30, 58, 138);    // #1E3A8A
                p.AccentSoftText = Color.FromArgb(191, 219, 254);
                p.Active = Color.FromArgb(16, 185, 129);       // #10B981
                p.ActiveSoft = Color.FromArgb(6, 78, 59);      // #064E3B
                p.ActiveText = Color.FromArgb(110, 231, 183);  // #6EE7B7
                p.Paused = Color.FromArgb(245, 158, 11);       // #F59E0B
                p.PausedSoft = Color.FromArgb(120, 53, 15);    // #78350F
                p.PausedText = Color.FromArgb(252, 211, 77);   // #FCD34D
                p.Danger = Color.FromArgb(239, 68, 68);        // #EF4444
                p.DangerHover = Color.FromArgb(220, 38, 38);   // #DC2626
                p.ButtonBg = Color.FromArgb(40, 53, 73);
                p.ButtonHover = Color.FromArgb(51, 65, 85);
                p.ButtonBorder = Color.FromArgb(64, 80, 104);
                p.InputBg = Color.FromArgb(15, 23, 42);
                p.InputBorder = Color.FromArgb(71, 85, 105);
                p.TrackBg = Color.FromArgb(51, 65, 85);
                p.SwitchOff = Color.FromArgb(71, 85, 105);
                p.SwitchOffHover = Color.FromArgb(100, 116, 139);
                p.SegmentBg = Color.FromArgb(15, 23, 42);
                p.IdleBadgeBg = Color.FromArgb(51, 65, 85);
                p.IdleBadgeText = Color.FromArgb(203, 213, 225);
            }
            else
            {
                p.Bg = Color.FromArgb(243, 246, 250);          // #F3F6FA
                p.Card = Color.FromArgb(255, 255, 255);        // #FFFFFF
                p.CardBorder = Color.FromArgb(226, 232, 240);  // #E2E8F0
                p.Divider = Color.FromArgb(226, 232, 240);     // #E2E8F0
                p.TextPrimary = Color.FromArgb(15, 23, 42);    // #0F172A
                p.TextSecondary = Color.FromArgb(71, 85, 105); // #475569
                p.TextMuted = Color.FromArgb(100, 116, 139);   // #64748B
                p.Accent = Color.FromArgb(37, 99, 235);        // #2563EB
                p.AccentHover = Color.FromArgb(29, 78, 216);   // #1D4ED8
                p.AccentSoft = Color.FromArgb(219, 234, 254);  // #DBEAFE
                p.AccentSoftText = Color.FromArgb(29, 78, 216);
                p.Active = Color.FromArgb(5, 150, 105);        // #059669
                p.ActiveSoft = Color.FromArgb(209, 250, 229);  // #D1FAE5
                p.ActiveText = Color.FromArgb(4, 120, 87);     // #047857
                p.Paused = Color.FromArgb(217, 119, 6);        // #D97706
                p.PausedSoft = Color.FromArgb(254, 243, 199);  // #FEF3C7
                p.PausedText = Color.FromArgb(180, 83, 9);     // #B45309
                p.Danger = Color.FromArgb(220, 38, 38);        // #DC2626
                p.DangerHover = Color.FromArgb(185, 28, 28);   // #B91C1C
                p.ButtonBg = Color.FromArgb(248, 250, 252);
                p.ButtonHover = Color.FromArgb(241, 245, 249);
                p.ButtonBorder = Color.FromArgb(203, 213, 225);
                p.InputBg = Color.FromArgb(248, 250, 252);
                p.InputBorder = Color.FromArgb(203, 213, 225);
                p.TrackBg = Color.FromArgb(226, 232, 240);
                p.SwitchOff = Color.FromArgb(203, 213, 225);
                p.SwitchOffHover = Color.FromArgb(148, 163, 184);
                p.SegmentBg = Color.FromArgb(241, 245, 249);
                p.IdleBadgeBg = Color.FromArgb(226, 232, 240);
                p.IdleBadgeText = Color.FromArgb(71, 85, 105);
            }
            return p;
        }
    }

    internal static class DrawUtil
    {
        public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            float d = radius * 2f;
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal class RoundedPanel : Panel
    {
        public int CornerRadius = 12;
        public Color FillColor = Color.White;
        public Color BorderColor = Color.LightGray;
        public bool DrawBorder = true;

        public RoundedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color parentBg = Parent != null ? Parent.BackColor : BackColor;
            using (SolidBrush br = new SolidBrush(parentBg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = DrawUtil.RoundedRect(rect, CornerRadius))
            {
                using (SolidBrush br = new SolidBrush(FillColor))
                {
                    e.Graphics.FillPath(br, path);
                }
                if (DrawBorder)
                {
                    using (Pen pen = new Pen(BorderColor, 1f))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            }
        }
    }

    internal class PillButton : Control
    {
        public int CornerRadius = 8;
        public Color NormalBg = Color.White;
        public Color HoverBg = Color.LightGray;
        public Color PressedBg = Color.Gray;
        public Color SelectedBg = Color.DodgerBlue;
        public Color BorderColor = Color.Silver;
        public Color SelectedBorderColor = Color.DodgerBlue;
        public Color NormalFore = Color.Black;
        public Color SelectedFore = Color.White;
        public bool Selected = false;
        public bool ShowBorder = true;
        public bool ShowChevron = false;

        private bool hovering = false;
        private bool pressing = false;

        public PillButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.StandardClick |
                     ControlStyles.Selectable, true);
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovering = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovering = false;
            pressing = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                pressing = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (pressing)
            {
                pressing = false;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            Invalidate();
            base.OnTextChanged(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = BackColor;
            if (Parent is RoundedPanel)
            {
                bg = ((RoundedPanel)Parent).FillColor;
            }
            else if (Parent != null)
            {
                bg = Parent.BackColor;
            }
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color fill;
            Color border;
            Color fore;

            if (Selected)
            {
                fill = pressing ? Blend(SelectedBg, Color.Black, 0.14f) : SelectedBg;
                border = SelectedBorderColor;
                fore = SelectedFore;
            }
            else if (!Enabled)
            {
                fill = NormalBg;
                border = BorderColor;
                fore = Blend(NormalFore, NormalBg, 0.55f);
            }
            else if (pressing)
            {
                fill = PressedBg;
                border = BorderColor;
                fore = NormalFore;
            }
            else if (hovering)
            {
                fill = HoverBg;
                border = BorderColor;
                fore = NormalFore;
            }
            else
            {
                fill = NormalBg;
                border = BorderColor;
                fore = NormalFore;
            }

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = DrawUtil.RoundedRect(rect, CornerRadius))
            {
                using (SolidBrush br = new SolidBrush(fill))
                {
                    e.Graphics.FillPath(br, path);
                }
                if (ShowBorder)
                {
                    using (Pen pen = new Pen(border, 1f))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            }

            TextFormatFlags flags = (ShowChevron ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) |
                                    TextFormatFlags.VerticalCenter |
                                    TextFormatFlags.SingleLine |
                                    TextFormatFlags.EndEllipsis |
                                    TextFormatFlags.NoPrefix;
            int chevronSpace = (int)(Height * 0.72f);
            Rectangle textRect = ShowChevron
                ? new Rectangle((int)(Height * 0.30f), 0, Math.Max(0, Width - chevronSpace - (int)(Height * 0.28f)), Height)
                : ClientRectangle;
            TextRenderer.DrawText(e.Graphics, Text, Font, textRect, fore, flags);

            if (ShowChevron)
            {
                float cx = Width - Height * 0.42f;
                float cy = Height / 2f;
                float half = Math.Max(3f, Height * 0.125f);
                float depth = half * 0.52f;
                using (Pen cp = new Pen(fore, Math.Max(1.3f, Height * 0.048f)))
                {
                    cp.StartCap = LineCap.Round;
                    cp.EndCap = LineCap.Round;
                    cp.LineJoin = LineJoin.Round;
                    PointF[] pts = new PointF[]
                    {
                        new PointF(cx - half, cy - depth * 0.75f),
                        new PointF(cx, cy + depth),
                        new PointF(cx + half, cy - depth * 0.75f)
                    };
                    e.Graphics.DrawLines(cp, pts);
                }
            }
        }

        public static Color Blend(Color a, Color b, float t)
        {
            int r = (int)(a.R + (b.R - a.R) * t);
            int g = (int)(a.G + (b.G - a.G) * t);
            int bl = (int)(a.B + (b.B - a.B) * t);
            return Color.FromArgb(Clamp(r), Clamp(g), Clamp(bl));
        }

        private static int Clamp(int v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return v;
        }
    }

    internal class ToggleSwitch : Control
    {
        public event EventHandler CheckedChanged;

        private bool isChecked = false;
        private bool hovering = false;

        public Color OnColor = Color.FromArgb(59, 130, 246);
        public Color OffColor = Color.FromArgb(148, 163, 184);
        public Color OffHoverColor = Color.FromArgb(100, 116, 139);
        public Color ThumbColor = Color.White;

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked != value)
                {
                    isChecked = value;
                    Invalidate();
                    EventHandler handler = CheckedChanged;
                    if (handler != null) handler(this, EventArgs.Empty);
                }
            }
        }

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovering = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovering = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnClick(EventArgs e)
        {
            if (Enabled) Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                Checked = !Checked;
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = BackColor;
            if (Parent is RoundedPanel)
            {
                bg = ((RoundedPanel)Parent).FillColor;
            }
            else if (Parent != null)
            {
                bg = Parent.BackColor;
            }
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF track = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = track.Height / 2f;
            Color trackColor = isChecked ? OnColor : (hovering ? OffHoverColor : OffColor);
            if (isChecked && hovering) trackColor = PillButton.Blend(OnColor, Color.White, 0.12f);

            using (GraphicsPath path = DrawUtil.RoundedRect(track, radius))
            using (SolidBrush br = new SolidBrush(trackColor))
            {
                e.Graphics.FillPath(br, path);
            }

            float pad = Math.Max(2f, Height * 0.14f);
            float thumbSize = Height - pad * 2f;
            float thumbX = isChecked ? (Width - pad - thumbSize) : pad;
            using (SolidBrush tb = new SolidBrush(ThumbColor))
            {
                e.Graphics.FillEllipse(tb, thumbX, pad, thumbSize, thumbSize);
            }
        }
    }

    internal class ProgressBarFlat : Control
    {
        public Color TrackColor = Color.FromArgb(51, 65, 85);
        public Color FillColor = Color.FromArgb(16, 185, 129);
        private double value = 0.0;

        public double Value
        {
            get { return value; }
            set
            {
                double clamped = value;
                if (clamped < 0.0) clamped = 0.0;
                if (clamped > 1.0) clamped = 1.0;
                if (Math.Abs(this.value - clamped) > 0.0005)
                {
                    this.value = clamped;
                    Invalidate();
                }
            }
        }

        public ProgressBarFlat()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = Parent is RoundedPanel ? ((RoundedPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : BackColor);
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float r = Height / 2f;
            RectangleF trackRect = new RectangleF(0, 0, Width, Height);
            using (GraphicsPath trackPath = DrawUtil.RoundedRect(trackRect, r))
            using (SolidBrush br = new SolidBrush(TrackColor))
            {
                e.Graphics.FillPath(br, trackPath);
            }

            if (value > 0.001)
            {
                float fillW = (float)(Width * value);
                if (fillW < Height) fillW = Height;
                if (fillW > Width) fillW = Width;
                RectangleF fillRect = new RectangleF(0, 0, fillW, Height);
                using (GraphicsPath fillPath = DrawUtil.RoundedRect(fillRect, r))
                using (SolidBrush br = new SolidBrush(FillColor))
                {
                    e.Graphics.FillPath(br, fillPath);
                }
            }
        }
    }

    internal class BoltBadge : Control
    {
        public Color BadgeColor = Color.FromArgb(59, 130, 246);
        public Color BoltColor = Color.White;

        public BoltBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = Parent != null ? Parent.BackColor : BackColor;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = Math.Min(Width, Height) * 0.28f;
            using (GraphicsPath path = DrawUtil.RoundedRect(rect, radius))
            using (SolidBrush br = new SolidBrush(BadgeColor))
            {
                e.Graphics.FillPath(br, path);
            }

            float w = Width;
            float h = Height;
            PointF[] bolt = new PointF[]
            {
                new PointF(w * 0.57f, h * 0.16f),
                new PointF(w * 0.28f, h * 0.55f),
                new PointF(w * 0.48f, h * 0.55f),
                new PointF(w * 0.42f, h * 0.84f),
                new PointF(w * 0.72f, h * 0.43f),
                new PointF(w * 0.52f, h * 0.43f)
            };
            using (SolidBrush wb = new SolidBrush(BoltColor))
            {
                e.Graphics.FillPolygon(wb, bolt);
            }
        }
    }

    internal class ThemeToggleButton : Control
    {
        public bool IsDark = true;
        public Color NormalBg = Color.FromArgb(30, 41, 59);
        public Color HoverBg = Color.FromArgb(51, 65, 85);
        public Color BorderColor = Color.FromArgb(51, 65, 85);
        public Color IconColor = Color.FromArgb(248, 250, 252);
        private bool hovering = false;

        public ThemeToggleButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovering = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovering = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = Parent != null ? Parent.BackColor : BackColor;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = DrawUtil.RoundedRect(rect, 8f))
            {
                using (SolidBrush br = new SolidBrush(hovering ? HoverBg : NormalBg))
                {
                    e.Graphics.FillPath(br, path);
                }
                using (Pen pen = new Pen(BorderColor, 1f))
                {
                    e.Graphics.DrawPath(pen, path);
                }
            }

            float cx = Width / 2f;
            float cy = Height / 2f;
            float s = Math.Min(Width, Height);

            if (IsDark)
            {
                // Draw Sun icon (switch to Light)
                float r = s * 0.16f;
                using (Pen p = new Pen(IconColor, Math.Max(1.3f, s * 0.055f)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    e.Graphics.DrawEllipse(p, cx - r, cy - r, r * 2f, r * 2f);
                    float inner = s * 0.24f;
                    float outer = s * 0.31f;
                    for (int i = 0; i < 8; i++)
                    {
                        double ang = i * Math.PI / 4.0;
                        float x1 = cx + (float)Math.Cos(ang) * inner;
                        float y1 = cy + (float)Math.Sin(ang) * inner;
                        float x2 = cx + (float)Math.Cos(ang) * outer;
                        float y2 = cy + (float)Math.Sin(ang) * outer;
                        e.Graphics.DrawLine(p, x1, y1, x2, y2);
                    }
                }
            }
            else
            {
                // Draw Crescent Moon icon (switch to Dark)
                float r = s * 0.25f;
                using (GraphicsPath moon = new GraphicsPath())
                {
                    moon.AddEllipse(cx - r, cy - r, r * 2f, r * 2f);
                    using (Region region = new Region(moon))
                    {
                        using (GraphicsPath cut = new GraphicsPath())
                        {
                            cut.AddEllipse(cx - r * 0.35f, cy - r * 1.15f, r * 1.85f, r * 1.85f);
                            region.Exclude(cut);
                        }
                        using (SolidBrush br = new SolidBrush(IconColor))
                        {
                            e.Graphics.FillRegion(br, region);
                        }
                    }
                }
            }
        }
    }

    internal class StatusPill : Control
    {
        public Color BgColor = Color.FromArgb(51, 65, 85);
        public Color ForeColorValue = Color.FromArgb(203, 213, 225);
        public Color DotColor = Color.FromArgb(148, 163, 184);

        public StatusPill()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            Invalidate();
            base.OnTextChanged(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = Parent != null ? Parent.BackColor : BackColor;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = DrawUtil.RoundedRect(rect, rect.Height / 2f))
            using (SolidBrush br = new SolidBrush(BgColor))
            {
                e.Graphics.FillPath(br, path);
            }

            float dot = Math.Max(5f, Height * 0.27f);
            float dotX = Height * 0.42f;
            float dotY = (Height - dot) / 2f;
            using (SolidBrush db = new SolidBrush(DotColor))
            {
                e.Graphics.FillEllipse(db, dotX, dotY, dot, dot);
            }

            int textX = (int)(dotX + dot + Height * 0.16f);
            Rectangle textRect = new Rectangle(textX, 0, Width - textX - 4, Height);
            TextFormatFlags flags = TextFormatFlags.HorizontalCenter |
                                    TextFormatFlags.VerticalCenter |
                                    TextFormatFlags.SingleLine |
                                    TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, Text, Font, textRect, ForeColorValue, flags);
        }
    }

    internal class PresetItem
    {
        public string Key;
        public string Label;
        public int Minutes; // -1 = indefinite

        public PresetItem(string key, string label, int minutes)
        {
            Key = key;
            Label = label;
            Minutes = minutes;
        }
    }

    internal class AutoStartOption
    {
        public string Key;
        public string Display;
        public int Minutes; // -1 = Indefinite, -2 = LastUsed

        public AutoStartOption(string key, string display, int minutes)
        {
            Key = key;
            Display = display;
            Minutes = minutes;
        }

        public override string ToString()
        {
            return Display;
        }
    }

    public class MainForm : Form
    {
        private static readonly PresetItem[] Presets = new PresetItem[]
        {
            new PresetItem("1h", "1h", 60),
            new PresetItem("2h", "2h", 120),
            new PresetItem("3h", "3h", 180),
            new PresetItem("4h", "4h", 240),
            new PresetItem("8h", "8h", 480),
            new PresetItem("12h", "12h", 720),
            new PresetItem("13h", "13h", 780),
            new PresetItem("Indefinite", "Indefinite", -1)
        };

        private static readonly AutoStartOption[] AutoStartOptions = new AutoStartOption[]
        {
            new AutoStartOption("Indefinite", "Indefinite", -1),
            new AutoStartOption("1h", "1 hour", 60),
            new AutoStartOption("2h", "2 hours", 120),
            new AutoStartOption("3h", "3 hours", 180),
            new AutoStartOption("4h", "4 hours", 240),
            new AutoStartOption("8h", "8 hours", 480),
            new AutoStartOption("12h", "12 hours", 720),
            new AutoStartOption("13h", "13 hours", 780),
            new AutoStartOption("LastUsed", "Last used", -2)
        };

        private static uint ShowWindowMsg = 0;

        // Runtime state
        private bool active = false;
        private bool hasTimer = false;
        private bool paused = false;
        private DateTime endTime = DateTime.MinValue;
        private TimeSpan totalDuration = TimeSpan.Zero;
        private TimeSpan pausedRemaining = TimeSpan.Zero;
        private string activePresetKey = "";
        private bool untilMode = false;
        private bool reallyExit = false;
        private bool startHidden = false;
        private bool loadingUi = false;
        private bool powerSubscribed = false;

        // DPI & theme
        private float dpiScale = 1f;
        private ThemePalette theme;

        // Fonts
        private Font fontTitle;
        private Font fontBadge;
        private Font fontHero;
        private Font fontSubtitle;
        private Font fontCaption;
        private Font fontButton;
        private Font fontButtonBold;
        private Font fontInput;
        private Font fontHelper;
        private Font fontRowTitle;
        private Font fontRowSub;
        private Font fontFooter;

        // Controls
        private BoltBadge boltBadge;
        private Label titleLabel;
        private StatusPill statusPill;
        private ThemeToggleButton themeToggleBtn;

        private RoundedPanel heroCard;
        private Label heroReadout;
        private Label heroSubtitle;
        private PillButton primaryActionBtn;
        private ProgressBarFlat progressBar;
        private PillButton repeatLastBtn;
        private PillButton startIndefBtn;
        private PillButton pauseResumeBtn;
        private PillButton add15Btn;
        private PillButton add30Btn;
        private PillButton add60Btn;
        private Label indefHintLabel;

        private RoundedPanel timerCard;
        private Label timerCaption;
        private PillButton[] presetBtns;
        private Panel timerDivider;
        private RoundedPanel segmentBox;
        private PillButton segDurationBtn;
        private PillButton segUntilBtn;
        private RoundedPanel inputWrapper;
        private TextBox customInput;
        private PillButton stepMinusBtn;
        private PillButton stepPlusBtn;
        private PillButton setCustomBtn;
        private Label customHelperLabel;

        private RoundedPanel optionsCard;
        private Label optScreenTitle;
        private Label optScreenSub;
        private ToggleSwitch keepScreenToggle;
        private Panel optDivider1;
        private Label optStartupTitle;
        private Label optStartupSub;
        private ToggleSwitch startupToggle;
        private Panel optDivider2;
        private Label optAutoTitle;
        private Label optAutoSub;
        private PillButton autoModeBtn;
        private ContextMenuStrip autoModeMenu;
        private ToggleSwitch autoStartToggle;

        private Label footerLabel;

        // Tray
        private NotifyIcon tray;
        private ContextMenuStrip trayMenu;
        private ToolStripMenuItem trayStatusItem;
        private ToolStripMenuItem trayToggleItem;
        private ToolStripMenuItem trayPauseItem;
        private ToolStripMenuItem trayAddMenu;
        private ToolStripMenuItem trayScreenItem;
        private List<ToolStripMenuItem> trayPresetItems = new List<ToolStripMenuItem>();
        private System.Windows.Forms.Timer tick;
        private Icon onIcon;
        private Icon pausedIcon;
        private Icon offIcon;
        private IntPtr onIconHandle = IntPtr.Zero;
        private IntPtr pausedIconHandle = IntPtr.Zero;
        private IntPtr offIconHandle = IntPtr.Zero;

        [STAThread]
        public static void Main(string[] args)
        {
            NativeMethods.EnableDpiAwareness();
            ShowWindowMsg = NativeMethods.RegisterWindowMessage("StayAwake_ShowWindow_Msg");

            bool createdNew = false;
            using (Mutex mutex = new Mutex(true, "StayAwake_SingleInstance_Mutex_v2", out createdNew))
            {
                if (!createdNew)
                {
                    if (ShowWindowMsg != 0)
                    {
                        NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, ShowWindowMsg, IntPtr.Zero, IntPtr.Zero);
                    }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                bool hidden = false;
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "/tray", StringComparison.OrdinalIgnoreCase))
                    {
                        hidden = true;
                    }
                }

                AppSettings.Load();
                Application.Run(new MainForm(hidden));
            }
        }

        public MainForm(bool hidden)
        {
            startHidden = hidden;

            using (Graphics g = CreateGraphics())
            {
                dpiScale = g.DpiX / 96f;
                if (dpiScale < 1f) dpiScale = 1f;
            }

            theme = ThemePalette.Create(AppSettings.IsEffectiveDark());
            CreateFonts();
            CreateTrayIcons();
            BuildUi();
            BuildTray();
            ApplyTheme();

            loadingUi = true;
            keepScreenToggle.Checked = AppSettings.KeepScreenOn;
            startupToggle.Checked = AppSettings.IsStartupEnabledAndHeal();
            autoStartToggle.Checked = AppSettings.AutoStartAwake;
            SelectAutoStartMode(AppSettings.AutoStartMode);
            autoModeBtn.Enabled = autoStartToggle.Checked;
            loadingUi = false;

            // Optional auto-start Awake on launch
            if (AppSettings.AutoStartAwake)
            {
                ApplyAutoStartAwake();
            }

            tick = new System.Windows.Forms.Timer();
            tick.Interval = 1000;
            tick.Tick += new EventHandler(OnTick);
            tick.Start();

            SystemEvents.PowerModeChanged += new PowerModeChangedEventHandler(OnPowerModeChanged);
            powerSubscribed = true;

            RefreshUi();
        }

        private int S(int px)
        {
            return (int)Math.Round(px * dpiScale);
        }

        private void CreateFonts()
        {
            fontTitle = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Point);
            fontBadge = new Font("Segoe UI", 7.25f, FontStyle.Bold, GraphicsUnit.Point);
            fontHero = new Font("Segoe UI", 21f, FontStyle.Bold, GraphicsUnit.Point);
            fontSubtitle = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            fontCaption = new Font("Segoe UI", 7.75f, FontStyle.Bold, GraphicsUnit.Point);
            fontButton = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
            fontButtonBold = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
            fontInput = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            fontHelper = new Font("Segoe UI", 7.75f, FontStyle.Regular, GraphicsUnit.Point);
            fontRowTitle = new Font("Segoe UI", 9.25f, FontStyle.Bold, GraphicsUnit.Point);
            fontRowSub = new Font("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
            fontFooter = new Font("Segoe UI", 7.75f, FontStyle.Regular, GraphicsUnit.Point);
        }

        private void CreateTrayIcons()
        {
            onIcon = MakeBoltIcon(Color.FromArgb(16, 185, 129), out onIconHandle);
            pausedIcon = MakeBoltIcon(Color.FromArgb(245, 158, 11), out pausedIconHandle);
            offIcon = MakeBoltIcon(Color.FromArgb(100, 116, 139), out offIconHandle);
        }

        private Icon MakeBoltIcon(Color bg, out IntPtr rawHandle)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush br = new SolidBrush(bg))
                    {
                        g.FillEllipse(br, 1, 1, 30, 30);
                    }
                    PointF[] bolt = new PointF[]
                    {
                        new PointF(18.2f, 4.5f),
                        new PointF(9.0f, 18.0f),
                        new PointF(15.2f, 18.0f),
                        new PointF(13.2f, 27.5f),
                        new PointF(23.0f, 13.5f),
                        new PointF(16.4f, 13.5f)
                    };
                    using (SolidBrush wb = new SolidBrush(Color.White))
                    {
                        g.FillPolygon(wb, bolt);
                    }
                }
                rawHandle = bmp.GetHicon();
                return Icon.FromHandle(rawHandle);
            }
        }

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden)
            {
                startHidden = false;
                base.SetVisibleCore(false);
                return;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.ApplyTitleBarTheme(Handle, theme != null && theme.IsDark);
        }

        protected override void WndProc(ref Message m)
        {
            if (ShowWindowMsg != 0 && m.Msg == (int)ShowWindowMsg)
            {
                ShowFromTray();
                return;
            }
            base.WndProc(ref m);
        }

        // ---------- Build UI ----------

        private void BuildUi()
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "StayAwake";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(444), S(614));
            Font = fontSubtitle;
            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (Exception)
            {
                Icon = onIcon;
            }

            // Header
            boltBadge = new BoltBadge();
            boltBadge.Location = new Point(S(16), S(15));
            boltBadge.Size = new Size(S(28), S(28));
            Controls.Add(boltBadge);

            titleLabel = new Label();
            titleLabel.Location = new Point(S(52), S(14));
            titleLabel.Size = new Size(S(160), S(29));
            titleLabel.Font = fontTitle;
            titleLabel.Text = "StayAwake";
            titleLabel.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(titleLabel);

            statusPill = new StatusPill();
            statusPill.Location = new Point(S(306), S(17));
            statusPill.Size = new Size(S(78), S(24));
            statusPill.Font = fontBadge;
            statusPill.Text = "IDLE";
            Controls.Add(statusPill);

            themeToggleBtn = new ThemeToggleButton();
            themeToggleBtn.Location = new Point(S(392), S(14));
            themeToggleBtn.Size = new Size(S(36), S(30));
            themeToggleBtn.Click += new EventHandler(OnThemeToggleClick);
            Controls.Add(themeToggleBtn);

            // Card 1 — Hero Status
            heroCard = new RoundedPanel();
            heroCard.Location = new Point(S(16), S(54));
            heroCard.Size = new Size(S(412), S(148));
            heroCard.CornerRadius = S(12);
            Controls.Add(heroCard);

            heroReadout = new Label();
            heroReadout.Location = new Point(S(16), S(14));
            heroReadout.Size = new Size(S(254), S(40));
            heroReadout.Font = fontHero;
            heroReadout.Text = "Off";
            heroReadout.TextAlign = ContentAlignment.MiddleLeft;
            heroCard.Controls.Add(heroReadout);

            primaryActionBtn = new PillButton();
            primaryActionBtn.Location = new Point(S(278), S(17));
            primaryActionBtn.Size = new Size(S(118), S(36));
            primaryActionBtn.CornerRadius = S(8);
            primaryActionBtn.Font = fontButtonBold;
            primaryActionBtn.ShowBorder = false;
            primaryActionBtn.Text = "Keep Awake";
            primaryActionBtn.Click += new EventHandler(OnPrimaryActionClick);
            heroCard.Controls.Add(primaryActionBtn);

            heroSubtitle = new Label();
            heroSubtitle.Location = new Point(S(16), S(57));
            heroSubtitle.Size = new Size(S(380), S(20));
            heroSubtitle.Font = fontSubtitle;
            heroSubtitle.Text = "Windows sleep and screen timeout are normal";
            heroSubtitle.AutoEllipsis = true;
            heroCard.Controls.Add(heroSubtitle);

            progressBar = new ProgressBarFlat();
            progressBar.Location = new Point(S(16), S(83));
            progressBar.Size = new Size(S(380), S(6));
            heroCard.Controls.Add(progressBar);

            // Contextual row — OFF
            repeatLastBtn = new PillButton();
            repeatLastBtn.Location = new Point(S(16), S(100));
            repeatLastBtn.Size = new Size(S(185), S(34));
            repeatLastBtn.CornerRadius = S(8);
            repeatLastBtn.Font = fontButtonBold;
            repeatLastBtn.Text = "Repeat Last (2h)";
            repeatLastBtn.Click += new EventHandler(OnRepeatLastClick);
            heroCard.Controls.Add(repeatLastBtn);

            startIndefBtn = new PillButton();
            startIndefBtn.Location = new Point(S(211), S(100));
            startIndefBtn.Size = new Size(S(185), S(34));
            startIndefBtn.CornerRadius = S(8);
            startIndefBtn.Font = fontButton;
            startIndefBtn.Text = "Start Indefinite";
            startIndefBtn.Click += new EventHandler(OnStartIndefiniteClick);
            heroCard.Controls.Add(startIndefBtn);

            // Contextual row — TIMED
            pauseResumeBtn = new PillButton();
            pauseResumeBtn.Location = new Point(S(16), S(100));
            pauseResumeBtn.Size = new Size(S(113), S(34));
            pauseResumeBtn.CornerRadius = S(8);
            pauseResumeBtn.Font = fontButtonBold;
            pauseResumeBtn.Text = "Pause";
            pauseResumeBtn.Click += new EventHandler(OnPauseResumeClick);
            heroCard.Controls.Add(pauseResumeBtn);

            add15Btn = MakeExtendBtn("+15m", 15, S(137));
            add30Btn = MakeExtendBtn("+30m", 30, S(226));
            add60Btn = MakeExtendBtn("+1h", 60, S(315));
            heroCard.Controls.Add(add15Btn);
            heroCard.Controls.Add(add30Btn);
            heroCard.Controls.Add(add60Btn);

            // Contextual row — INDEFINITE
            indefHintLabel = new Label();
            indefHintLabel.Location = new Point(S(16), S(106));
            indefHintLabel.Size = new Size(S(380), S(22));
            indefHintLabel.Font = fontSubtitle;
            indefHintLabel.Text = "Running indefinitely \u2014 pick a timer below to set an end time";
            indefHintLabel.TextAlign = ContentAlignment.MiddleLeft;
            heroCard.Controls.Add(indefHintLabel);

            // Card 2 — Quick Timers & Custom/Until
            timerCard = new RoundedPanel();
            timerCard.Location = new Point(S(16), S(212));
            timerCard.Size = new Size(S(412), S(194));
            timerCard.CornerRadius = S(12);
            Controls.Add(timerCard);

            timerCaption = new Label();
            timerCaption.Location = new Point(S(16), S(12));
            timerCaption.Size = new Size(S(240), S(16));
            timerCaption.Font = fontCaption;
            timerCaption.Text = "QUICK TIMERS";
            timerCard.Controls.Add(timerCaption);

            presetBtns = new PillButton[Presets.Length];
            for (int i = 0; i < Presets.Length; i++)
            {
                int col = i % 4;
                int row = i / 4;
                PillButton b = new PillButton();
                b.Location = new Point(S(16 + col * 97), S(32 + row * 42));
                b.Size = new Size(S(89), S(34));
                b.CornerRadius = S(8);
                b.Font = fontButtonBold;
                b.Text = Presets[i].Label;
                b.Tag = Presets[i];
                b.Click += new EventHandler(OnPresetClick);
                presetBtns[i] = b;
                timerCard.Controls.Add(b);
            }

            timerDivider = new Panel();
            timerDivider.Location = new Point(S(16), S(118));
            timerDivider.Size = new Size(S(380), 1);
            timerCard.Controls.Add(timerDivider);

            // Segmented Duration | Until toggle
            segmentBox = new RoundedPanel();
            segmentBox.Location = new Point(S(16), S(128));
            segmentBox.Size = new Size(S(126), S(32));
            segmentBox.CornerRadius = S(8);
            timerCard.Controls.Add(segmentBox);

            segDurationBtn = new PillButton();
            segDurationBtn.Location = new Point(S(4), S(4));
            segDurationBtn.Size = new Size(S(58), S(24));
            segDurationBtn.CornerRadius = S(5);
            segDurationBtn.Font = fontHelper;
            segDurationBtn.ShowBorder = false;
            segDurationBtn.Text = "Duration";
            segDurationBtn.Click += new EventHandler(OnSelectDurationMode);
            segmentBox.Controls.Add(segDurationBtn);

            segUntilBtn = new PillButton();
            segUntilBtn.Location = new Point(S(64), S(4));
            segUntilBtn.Size = new Size(S(58), S(24));
            segUntilBtn.CornerRadius = S(5);
            segUntilBtn.Font = fontHelper;
            segUntilBtn.ShowBorder = false;
            segUntilBtn.Text = "Until";
            segUntilBtn.Click += new EventHandler(OnSelectUntilMode);
            segmentBox.Controls.Add(segUntilBtn);

            stepMinusBtn = new PillButton();
            stepMinusBtn.Location = new Point(S(150), S(128));
            stepMinusBtn.Size = new Size(S(28), S(32));
            stepMinusBtn.CornerRadius = S(8);
            stepMinusBtn.Font = fontButtonBold;
            stepMinusBtn.Text = "\u2212";
            stepMinusBtn.Click += new EventHandler(OnStepMinusClick);
            timerCard.Controls.Add(stepMinusBtn);

            inputWrapper = new RoundedPanel();
            inputWrapper.Location = new Point(S(150), S(128));
            inputWrapper.Size = new Size(S(176), S(32));
            inputWrapper.CornerRadius = S(8);
            timerCard.Controls.Add(inputWrapper);

            customInput = new TextBox();
            customInput.BorderStyle = BorderStyle.None;
            customInput.Font = fontInput;
            customInput.Text = "1.5";
            customInput.KeyDown += new KeyEventHandler(OnCustomInputKeyDown);
            customInput.TextChanged += new EventHandler(OnCustomInputTextChanged);
            inputWrapper.Controls.Add(customInput);
            LayoutCustomInputBox();

            stepPlusBtn = new PillButton();
            stepPlusBtn.Location = new Point(S(298), S(128));
            stepPlusBtn.Size = new Size(S(28), S(32));
            stepPlusBtn.CornerRadius = S(8);
            stepPlusBtn.Font = fontButtonBold;
            stepPlusBtn.Text = "+";
            stepPlusBtn.Click += new EventHandler(OnStepPlusClick);
            timerCard.Controls.Add(stepPlusBtn);

            setCustomBtn = new PillButton();
            setCustomBtn.Location = new Point(S(334), S(128));
            setCustomBtn.Size = new Size(S(62), S(32));
            setCustomBtn.CornerRadius = S(8);
            setCustomBtn.Font = fontButtonBold;
            setCustomBtn.ShowBorder = false;
            setCustomBtn.Text = "Set";
            setCustomBtn.Click += new EventHandler(OnSetCustomClick);
            timerCard.Controls.Add(setCustomBtn);

            customHelperLabel = new Label();
            customHelperLabel.Location = new Point(S(16), S(166));
            customHelperLabel.Size = new Size(S(380), S(18));
            customHelperLabel.Font = fontHelper;
            customHelperLabel.Text = "Hours (1.5), h:mm (2:30), or minutes (45m)";
            customHelperLabel.TextAlign = ContentAlignment.MiddleLeft;
            timerCard.Controls.Add(customHelperLabel);

            UpdateCustomModeUi();

            // Card 3 — Options & Startup
            optionsCard = new RoundedPanel();
            optionsCard.Location = new Point(S(16), S(416));
            optionsCard.Size = new Size(S(412), S(164));
            optionsCard.CornerRadius = S(12);
            Controls.Add(optionsCard);

            // Row 1 — Keep screen on
            optScreenTitle = new Label();
            optScreenTitle.Location = new Point(S(16), S(10));
            optScreenTitle.Size = new Size(S(310), S(19));
            optScreenTitle.Font = fontRowTitle;
            optScreenTitle.Text = "Keep screen on";
            optionsCard.Controls.Add(optScreenTitle);

            optScreenSub = new Label();
            optScreenSub.Location = new Point(S(16), S(29));
            optScreenSub.Size = new Size(S(320), S(17));
            optScreenSub.Font = fontRowSub;
            optScreenSub.Text = "Off = PC stays awake, screen can sleep";
            optionsCard.Controls.Add(optScreenSub);

            keepScreenToggle = new ToggleSwitch();
            keepScreenToggle.Location = new Point(S(354), S(15));
            keepScreenToggle.Size = new Size(S(42), S(22));
            keepScreenToggle.CheckedChanged += new EventHandler(OnKeepScreenChanged);
            optionsCard.Controls.Add(keepScreenToggle);

            optDivider1 = new Panel();
            optDivider1.Location = new Point(S(16), S(53));
            optDivider1.Size = new Size(S(380), 1);
            optionsCard.Controls.Add(optDivider1);

            // Row 2 — Launch on Windows startup
            optStartupTitle = new Label();
            optStartupTitle.Location = new Point(S(16), S(63));
            optStartupTitle.Size = new Size(S(310), S(19));
            optStartupTitle.Font = fontRowTitle;
            optStartupTitle.Text = "Launch on Windows startup";
            optionsCard.Controls.Add(optStartupTitle);

            optStartupSub = new Label();
            optStartupSub.Location = new Point(S(16), S(82));
            optStartupSub.Size = new Size(S(320), S(17));
            optStartupSub.Font = fontRowSub;
            optStartupSub.Text = "Starts hidden in the system tray";
            optionsCard.Controls.Add(optStartupSub);

            startupToggle = new ToggleSwitch();
            startupToggle.Location = new Point(S(354), S(68));
            startupToggle.Size = new Size(S(42), S(22));
            startupToggle.CheckedChanged += new EventHandler(OnStartupChanged);
            optionsCard.Controls.Add(startupToggle);

            optDivider2 = new Panel();
            optDivider2.Location = new Point(S(16), S(106));
            optDivider2.Size = new Size(S(380), 1);
            optionsCard.Controls.Add(optDivider2);

            // Row 3 — Auto-start Awake on launch
            optAutoTitle = new Label();
            optAutoTitle.Location = new Point(S(16), S(117));
            optAutoTitle.Size = new Size(S(208), S(19));
            optAutoTitle.Font = fontRowTitle;
            optAutoTitle.Text = "Auto-start Awake";
            optionsCard.Controls.Add(optAutoTitle);

            optAutoSub = new Label();
            optAutoSub.Location = new Point(S(16), S(141));
            optAutoSub.Size = new Size(S(380), S(16));
            optAutoSub.Font = fontRowSub;
            optAutoSub.Text = "Activates automatically when StayAwake starts";
            optionsCard.Controls.Add(optAutoSub);

            autoModeBtn = new PillButton();
            autoModeBtn.Location = new Point(S(232), S(115));
            autoModeBtn.Size = new Size(S(112), S(28));
            autoModeBtn.CornerRadius = S(7);
            autoModeBtn.Font = fontHelper;
            autoModeBtn.ShowChevron = true;
            autoModeBtn.Text = "Indefinite";
            autoModeBtn.Click += new EventHandler(OnAutoModeBtnClick);
            optionsCard.Controls.Add(autoModeBtn);

            autoModeMenu = new ContextMenuStrip();
            for (int i = 0; i < AutoStartOptions.Length; i++)
            {
                ToolStripMenuItem mi = new ToolStripMenuItem(AutoStartOptions[i].Display);
                mi.Tag = AutoStartOptions[i];
                mi.Click += new EventHandler(OnAutoModeMenuItemClick);
                autoModeMenu.Items.Add(mi);
            }

            autoStartToggle = new ToggleSwitch();
            autoStartToggle.Location = new Point(S(354), S(119));
            autoStartToggle.Size = new Size(S(42), S(22));
            autoStartToggle.CheckedChanged += new EventHandler(OnAutoStartChanged);
            optionsCard.Controls.Add(autoStartToggle);

            // Footer
            footerLabel = new Label();
            footerLabel.Location = new Point(S(16), S(588));
            footerLabel.Size = new Size(S(412), S(18));
            footerLabel.Font = fontFooter;
            footerLabel.Text = "Close hides to tray  \u00B7  Click tray icon to open  \u00B7  Right-click for timers";
            footerLabel.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(footerLabel);
        }

        private PillButton MakeExtendBtn(string text, int minutes, int x)
        {
            PillButton b = new PillButton();
            b.Location = new Point(x, S(100));
            b.Size = new Size(S(81), S(34));
            b.CornerRadius = S(8);
            b.Font = fontButtonBold;
            b.Text = text;
            b.Tag = minutes;
            b.Click += new EventHandler(OnExtendClick);
            return b;
        }

        private void LayoutCustomInputBox()
        {
            int padX = S(9);
            int boxH = customInput.PreferredHeight;
            int y = (inputWrapper.Height - boxH) / 2;
            if (y < 2) y = 2;
            customInput.Location = new Point(padX, y);
            customInput.Size = new Size(Math.Max(S(20), inputWrapper.Width - padX * 2), boxH);
        }

        private void UpdateCustomModeUi()
        {
            if (untilMode)
            {
                stepMinusBtn.Visible = true;
                stepPlusBtn.Visible = true;
                inputWrapper.Location = new Point(S(182), S(128));
                inputWrapper.Size = new Size(S(112), S(32));
                LayoutCustomInputBox();
                customInput.TextAlign = HorizontalAlignment.Center;
                DateTime def = RoundUpToHalfHour(DateTime.Now.AddHours(2));
                customInput.Text = def.ToString("h:mm tt", CultureInfo.CurrentCulture);
                UpdateUntilPreview();
            }
            else
            {
                stepMinusBtn.Visible = false;
                stepPlusBtn.Visible = false;
                inputWrapper.Location = new Point(S(150), S(128));
                inputWrapper.Size = new Size(S(176), S(32));
                LayoutCustomInputBox();
                customInput.TextAlign = HorizontalAlignment.Left;
                customInput.Text = "1.5";
                customHelperLabel.Text = "Hours (1.5), h:mm (2:30), or minutes (45m)";
                if (theme != null) customHelperLabel.ForeColor = theme.TextMuted;
            }
            ApplySegmentColors();
        }

        private void ApplySegmentColors()
        {
            if (theme == null) return;
            segmentBox.FillColor = theme.SegmentBg;
            segmentBox.BorderColor = theme.CardBorder;

            segDurationBtn.Selected = !untilMode;
            segDurationBtn.SelectedBg = theme.Card;
            segDurationBtn.SelectedBorderColor = theme.CardBorder;
            segDurationBtn.SelectedFore = theme.TextPrimary;
            segDurationBtn.NormalBg = theme.SegmentBg;
            segDurationBtn.HoverBg = theme.ButtonHover;
            segDurationBtn.PressedBg = theme.ButtonBg;
            segDurationBtn.NormalFore = theme.TextSecondary;
            segDurationBtn.ShowBorder = !untilMode;

            segUntilBtn.Selected = untilMode;
            segUntilBtn.SelectedBg = theme.Card;
            segUntilBtn.SelectedBorderColor = theme.CardBorder;
            segUntilBtn.SelectedFore = theme.TextPrimary;
            segUntilBtn.NormalBg = theme.SegmentBg;
            segUntilBtn.HoverBg = theme.ButtonHover;
            segUntilBtn.PressedBg = theme.ButtonBg;
            segUntilBtn.NormalFore = theme.TextSecondary;
            segUntilBtn.ShowBorder = untilMode;
        }

        // ---------- Tray ----------

        private void BuildTray()
        {
            trayMenu = new ContextMenuStrip();

            trayStatusItem = new ToolStripMenuItem("StayAwake \u2014 Off");
            trayStatusItem.Enabled = false;
            trayMenu.Items.Add(trayStatusItem);
            trayMenu.Items.Add(new ToolStripSeparator());

            trayToggleItem = new ToolStripMenuItem("Turn On (Indefinite)");
            trayToggleItem.Click += new EventHandler(OnPrimaryActionClick);
            trayMenu.Items.Add(trayToggleItem);

            trayPauseItem = new ToolStripMenuItem("Pause");
            trayPauseItem.Click += new EventHandler(OnPauseResumeClick);
            trayPauseItem.Visible = false;
            trayMenu.Items.Add(trayPauseItem);

            trayMenu.Items.Add(new ToolStripSeparator());

            for (int i = 0; i < Presets.Length; i++)
            {
                if (Presets[i].Minutes <= 0) continue;
                string label = Presets[i].Minutes == 60 ? "1 hour" : (Presets[i].Minutes / 60).ToString() + " hours";
                ToolStripMenuItem mi = new ToolStripMenuItem(label);
                mi.Tag = Presets[i];
                mi.Click += new EventHandler(OnPresetClick);
                trayPresetItems.Add(mi);
                trayMenu.Items.Add(mi);
            }

            trayAddMenu = new ToolStripMenuItem("Add time");
            int[] addMins = new int[] { 15, 30, 60, 120 };
            string[] addLabels = new string[] { "+15 min", "+30 min", "+1 hour", "+2 hours" };
            for (int i = 0; i < addMins.Length; i++)
            {
                ToolStripMenuItem ami = new ToolStripMenuItem(addLabels[i]);
                ami.Tag = addMins[i];
                ami.Click += new EventHandler(OnExtendClick);
                trayAddMenu.DropDownItems.Add(ami);
            }
            trayMenu.Items.Add(trayAddMenu);

            trayMenu.Items.Add(new ToolStripSeparator());

            trayScreenItem = new ToolStripMenuItem("Keep screen on");
            trayScreenItem.CheckOnClick = false;
            trayScreenItem.Click += new EventHandler(OnTrayScreenToggleClick);
            trayMenu.Items.Add(trayScreenItem);

            trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem openItem = new ToolStripMenuItem("Open StayAwake");
            openItem.Font = new Font(trayMenu.Font, FontStyle.Bold);
            openItem.Click += new EventHandler(OnOpenClick);
            trayMenu.Items.Add(openItem);

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += new EventHandler(OnExitClick);
            trayMenu.Items.Add(exitItem);

            tray = new NotifyIcon();
            tray.Icon = offIcon;
            tray.Text = "StayAwake: Off";
            tray.Visible = true;
            tray.ContextMenuStrip = trayMenu;
            tray.MouseClick += new MouseEventHandler(OnTrayMouseClick);
            tray.DoubleClick += new EventHandler(OnOpenClick);
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowFromTray();
            }
        }

        // ---------- Theme ----------

        private void ApplyTheme()
        {
            BackColor = theme.Bg;

            boltBadge.BackColor = theme.Bg;
            titleLabel.BackColor = theme.Bg;
            titleLabel.ForeColor = theme.TextPrimary;
            statusPill.BackColor = theme.Bg;

            themeToggleBtn.IsDark = theme.IsDark;
            themeToggleBtn.NormalBg = theme.Card;
            themeToggleBtn.HoverBg = theme.ButtonHover;
            themeToggleBtn.BorderColor = theme.CardBorder;
            themeToggleBtn.IconColor = theme.IsDark ? Color.FromArgb(251, 191, 36) : Color.FromArgb(71, 85, 105);
            themeToggleBtn.Invalidate();

            // Cards
            StyleCard(heroCard);
            StyleCard(timerCard);
            StyleCard(optionsCard);

            // Hero card
            heroReadout.BackColor = theme.Card;
            heroReadout.ForeColor = theme.TextPrimary;
            heroSubtitle.BackColor = theme.Card;
            heroSubtitle.ForeColor = theme.TextSecondary;
            progressBar.TrackColor = theme.TrackBg;
            indefHintLabel.BackColor = theme.Card;
            indefHintLabel.ForeColor = theme.TextSecondary;

            StyleSecondaryButton(repeatLastBtn);
            StyleSecondaryButton(startIndefBtn);
            StyleSecondaryButton(pauseResumeBtn);
            StyleSecondaryButton(add15Btn);
            StyleSecondaryButton(add30Btn);
            StyleSecondaryButton(add60Btn);

            // Timer card
            timerCaption.BackColor = theme.Card;
            timerCaption.ForeColor = theme.TextMuted;
            timerDivider.BackColor = theme.Divider;

            for (int i = 0; i < presetBtns.Length; i++)
            {
                StylePresetButton(presetBtns[i]);
            }

            ApplySegmentColors();
            StyleSecondaryButton(stepMinusBtn);
            StyleSecondaryButton(stepPlusBtn);

            inputWrapper.FillColor = theme.InputBg;
            inputWrapper.BorderColor = theme.InputBorder;
            customInput.BackColor = theme.InputBg;
            customInput.ForeColor = theme.TextPrimary;

            setCustomBtn.NormalBg = theme.Accent;
            setCustomBtn.HoverBg = theme.AccentHover;
            setCustomBtn.PressedBg = PillButton.Blend(theme.AccentHover, Color.Black, 0.1f);
            setCustomBtn.NormalFore = Color.White;
            setCustomBtn.Invalidate();

            customHelperLabel.BackColor = theme.Card;
            customHelperLabel.ForeColor = theme.TextMuted;

            // Options card
            optScreenTitle.BackColor = theme.Card;
            optScreenTitle.ForeColor = theme.TextPrimary;
            optScreenSub.BackColor = theme.Card;
            optScreenSub.ForeColor = theme.TextMuted;
            optDivider1.BackColor = theme.Divider;

            optStartupTitle.BackColor = theme.Card;
            optStartupTitle.ForeColor = theme.TextPrimary;
            optStartupSub.BackColor = theme.Card;
            optStartupSub.ForeColor = theme.TextMuted;
            optDivider2.BackColor = theme.Divider;

            optAutoTitle.BackColor = theme.Card;
            optAutoTitle.ForeColor = theme.TextPrimary;
            optAutoSub.BackColor = theme.Card;
            optAutoSub.ForeColor = theme.TextMuted;

            StyleToggle(keepScreenToggle);
            StyleToggle(startupToggle);
            StyleToggle(autoStartToggle);

            autoModeBtn.NormalBg = theme.InputBg;
            autoModeBtn.HoverBg = theme.ButtonHover;
            autoModeBtn.PressedBg = theme.ButtonBg;
            autoModeBtn.BorderColor = theme.InputBorder;
            autoModeBtn.NormalFore = theme.TextPrimary;
            autoModeBtn.Invalidate();

            footerLabel.BackColor = theme.Bg;
            footerLabel.ForeColor = theme.TextMuted;

            if (IsHandleCreated)
            {
                NativeMethods.ApplyTitleBarTheme(Handle, theme.IsDark);
            }

            RefreshUi();
        }

        private void StyleCard(RoundedPanel card)
        {
            card.FillColor = theme.Card;
            card.BorderColor = theme.CardBorder;
            card.Invalidate();
        }

        private void StyleSecondaryButton(PillButton btn)
        {
            btn.NormalBg = theme.ButtonBg;
            btn.HoverBg = theme.ButtonHover;
            btn.PressedBg = PillButton.Blend(theme.ButtonHover, theme.IsDark ? Color.White : Color.Black, 0.08f);
            btn.BorderColor = theme.ButtonBorder;
            btn.NormalFore = theme.TextPrimary;
            btn.Selected = false;
            btn.Invalidate();
        }

        private void StylePresetButton(PillButton btn)
        {
            btn.NormalBg = theme.ButtonBg;
            btn.HoverBg = theme.ButtonHover;
            btn.PressedBg = PillButton.Blend(theme.ButtonHover, theme.IsDark ? Color.White : Color.Black, 0.08f);
            btn.BorderColor = theme.ButtonBorder;
            btn.NormalFore = theme.TextPrimary;
            btn.SelectedBg = theme.Accent;
            btn.SelectedBorderColor = theme.Accent;
            btn.SelectedFore = Color.White;
            btn.Invalidate();
        }

        private void StyleToggle(ToggleSwitch ts)
        {
            ts.OnColor = theme.Accent;
            ts.OffColor = theme.SwitchOff;
            ts.OffHoverColor = theme.SwitchOffHover;
            ts.ThumbColor = Color.White;
            ts.Invalidate();
        }

        private void OnAutoModeBtnClick(object sender, EventArgs e)
        {
            if (!autoModeBtn.Enabled) return;
            for (int i = 0; i < autoModeMenu.Items.Count; i++)
            {
                ToolStripMenuItem mi = autoModeMenu.Items[i] as ToolStripMenuItem;
                if (mi != null && mi.Tag is AutoStartOption)
                {
                    AutoStartOption opt = (AutoStartOption)mi.Tag;
                    mi.Checked = string.Equals(opt.Key, AppSettings.AutoStartMode, StringComparison.OrdinalIgnoreCase);
                }
            }
            autoModeMenu.Show(autoModeBtn, new Point(0, autoModeBtn.Height + S(2)));
        }

        private void OnAutoModeMenuItemClick(object sender, EventArgs e)
        {
            ToolStripMenuItem mi = sender as ToolStripMenuItem;
            if (mi == null || !(mi.Tag is AutoStartOption)) return;
            AutoStartOption opt = (AutoStartOption)mi.Tag;
            AppSettings.AutoStartMode = opt.Key;
            AppSettings.Save();
            autoModeBtn.Text = opt.Display;
            autoModeBtn.Invalidate();
        }

        // ---------- Actions ----------

        private void OnThemeToggleClick(object sender, EventArgs e)
        {
            bool nextDark = !theme.IsDark;
            AppSettings.ThemeMode = nextDark ? "Dark" : "Light";
            AppSettings.Save();
            theme = ThemePalette.Create(nextDark);
            ApplyTheme();
        }

        private void OnPrimaryActionClick(object sender, EventArgs e)
        {
            if (active)
            {
                DeactivateAwake();
            }
            else
            {
                ActivateIndefinite();
            }
        }

        private void OnRepeatLastClick(object sender, EventArgs e)
        {
            if (AppSettings.LastDurationMinutes == -1)
            {
                ActivateIndefinite();
            }
            else
            {
                int mins = AppSettings.LastDurationMinutes;
                if (mins < 1) mins = 120;
                ActivateForMinutes(mins, FindPresetKeyForMinutes(mins));
            }
        }

        private void OnStartIndefiniteClick(object sender, EventArgs e)
        {
            ActivateIndefinite();
        }

        private void OnPresetClick(object sender, EventArgs e)
        {
            PresetItem item = null;
            Control ctl = sender as Control;
            if (ctl != null && ctl.Tag is PresetItem) item = (PresetItem)ctl.Tag;
            ToolStripMenuItem mi = sender as ToolStripMenuItem;
            if (mi != null && mi.Tag is PresetItem) item = (PresetItem)mi.Tag;
            if (item == null) return;

            if (item.Minutes == -1)
            {
                ActivateIndefinite();
            }
            else
            {
                ActivateForMinutes(item.Minutes, item.Key);
            }
        }

        private void OnPauseResumeClick(object sender, EventArgs e)
        {
            if (!active || !hasTimer) return;
            if (!paused)
            {
                pausedRemaining = endTime - DateTime.Now;
                if (pausedRemaining.TotalSeconds < 1) pausedRemaining = TimeSpan.FromSeconds(1);
                paused = true;
                ApplyExecutionState();
            }
            else
            {
                endTime = DateTime.Now.Add(pausedRemaining);
                paused = false;
                ApplyExecutionState();
            }
            RefreshUi();
        }

        private void OnExtendClick(object sender, EventArgs e)
        {
            int mins = 15;
            Control ctl = sender as Control;
            if (ctl != null && ctl.Tag is int) mins = (int)ctl.Tag;
            ToolStripMenuItem mi = sender as ToolStripMenuItem;
            if (mi != null && mi.Tag is int) mins = (int)mi.Tag;

            if (active && hasTimer)
            {
                if (paused)
                {
                    pausedRemaining = pausedRemaining.Add(TimeSpan.FromMinutes(mins));
                    if (pausedRemaining > totalDuration) totalDuration = pausedRemaining;
                }
                else
                {
                    endTime = endTime.AddMinutes(mins);
                    TimeSpan rem = endTime - DateTime.Now;
                    if (rem > totalDuration) totalDuration = rem;
                }
                activePresetKey = "";
                RefreshUi();
            }
            else
            {
                ActivateForMinutes(mins, FindPresetKeyForMinutes(mins));
            }
        }

        private void OnSelectDurationMode(object sender, EventArgs e)
        {
            if (!untilMode) return;
            untilMode = false;
            UpdateCustomModeUi();
        }

        private void OnSelectUntilMode(object sender, EventArgs e)
        {
            if (untilMode) return;
            untilMode = true;
            UpdateCustomModeUi();
        }

        private void OnStepMinusClick(object sender, EventArgs e)
        {
            StepUntilTime(-30);
        }

        private void OnStepPlusClick(object sender, EventArgs e)
        {
            StepUntilTime(30);
        }

        private void StepUntilTime(int deltaMinutes)
        {
            DateTime target;
            if (!TryParseUntilTime(customInput.Text, out target))
            {
                target = RoundUpToHalfHour(DateTime.Now.AddHours(2));
            }
            else
            {
                target = target.AddMinutes(deltaMinutes);
                while (target <= DateTime.Now.AddMinutes(5))
                {
                    target = target.AddDays(1);
                }
                if ((target - DateTime.Now).TotalHours > 24)
                {
                    target = target.AddDays(-1);
                }
            }
            customInput.Text = target.ToString("h:mm tt", CultureInfo.CurrentCulture);
            UpdateUntilPreview();
        }

        private void OnCustomInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                OnSetCustomClick(sender, EventArgs.Empty);
            }
        }

        private void OnCustomInputTextChanged(object sender, EventArgs e)
        {
            if (untilMode) UpdateUntilPreview();
        }

        private void UpdateUntilPreview()
        {
            if (!untilMode || customHelperLabel == null) return;
            DateTime target;
            if (TryParseUntilTime(customInput.Text, out target))
            {
                TimeSpan diff = target - DateTime.Now;
                bool tomorrow = target.Date > DateTime.Now.Date;
                string spanText = FormatShortSpan(diff);
                customHelperLabel.Text = tomorrow ? ("Tomorrow \u00B7 " + spanText + " from now") : (spanText + " from now");
                if (theme != null) customHelperLabel.ForeColor = theme.TextSecondary;
            }
            else
            {
                customHelperLabel.Text = "Enter a time like 3:00 PM or 15:30";
                if (theme != null) customHelperLabel.ForeColor = theme.Danger;
            }
        }

        private void OnSetCustomClick(object sender, EventArgs e)
        {
            if (untilMode)
            {
                DateTime target;
                if (!TryParseUntilTime(customInput.Text, out target))
                {
                    MessageBox.Show(this, "Enter a valid time (for example 3:00 PM, 15:30, or 11pm).",
                        "StayAwake", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                TimeSpan diff = target - DateTime.Now;
                int mins = Math.Max(1, (int)Math.Ceiling(diff.TotalMinutes));
                active = true;
                hasTimer = true;
                paused = false;
                endTime = target;
                totalDuration = diff;
                pausedRemaining = TimeSpan.Zero;
                activePresetKey = "";
                AppSettings.LastDurationMinutes = mins;
                AppSettings.Save();
                ApplyExecutionState();
                RefreshUi();
            }
            else
            {
                double minutes;
                if (!TryParseDurationMinutes(customInput.Text, out minutes) || minutes < 1 || minutes > 14400)
                {
                    MessageBox.Show(this, "Enter a duration between 1 minute and 240 hours.\nExamples: 1.5, 13, 2:30, 90m, 2h 30m",
                        "StayAwake", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                int roundedMins = (int)Math.Round(minutes);
                ActivateForMinutes(roundedMins, FindPresetKeyForMinutes(roundedMins));
            }
        }

        private void ActivateIndefinite()
        {
            active = true;
            hasTimer = false;
            paused = false;
            endTime = DateTime.MinValue;
            totalDuration = TimeSpan.Zero;
            pausedRemaining = TimeSpan.Zero;
            activePresetKey = "Indefinite";
            AppSettings.LastDurationMinutes = -1;
            AppSettings.Save();
            ApplyExecutionState();
            RefreshUi();
        }

        private void ActivateForMinutes(int minutes, string presetKey)
        {
            if (minutes < 1) minutes = 1;
            if (minutes > 14400) minutes = 14400;
            active = true;
            hasTimer = true;
            paused = false;
            totalDuration = TimeSpan.FromMinutes(minutes);
            endTime = DateTime.Now.Add(totalDuration);
            pausedRemaining = TimeSpan.Zero;
            activePresetKey = presetKey ?? "";
            AppSettings.LastDurationMinutes = minutes;
            AppSettings.Save();
            ApplyExecutionState();
            RefreshUi();
        }

        private void DeactivateAwake()
        {
            active = false;
            hasTimer = false;
            paused = false;
            endTime = DateTime.MinValue;
            totalDuration = TimeSpan.Zero;
            pausedRemaining = TimeSpan.Zero;
            activePresetKey = "";
            ApplyExecutionState();
            RefreshUi();
        }

        private void ApplyExecutionState()
        {
            if (active && !paused)
            {
                uint flags = NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED;
                if (AppSettings.KeepScreenOn)
                {
                    flags |= NativeMethods.ES_DISPLAY_REQUIRED;
                }
                NativeMethods.SetThreadExecutionState(flags);
            }
            else
            {
                NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
            }
        }

        private void ApplyAutoStartAwake()
        {
            string mode = AppSettings.AutoStartMode ?? "Indefinite";
            if (mode == "Indefinite")
            {
                ActivateIndefinite();
                return;
            }
            if (mode == "LastUsed")
            {
                if (AppSettings.LastDurationMinutes == -1) ActivateIndefinite();
                else ActivateForMinutes(AppSettings.LastDurationMinutes, FindPresetKeyForMinutes(AppSettings.LastDurationMinutes));
                return;
            }
            for (int i = 0; i < AutoStartOptions.Length; i++)
            {
                if (AutoStartOptions[i].Key == mode && AutoStartOptions[i].Minutes > 0)
                {
                    ActivateForMinutes(AutoStartOptions[i].Minutes, FindPresetKeyForMinutes(AutoStartOptions[i].Minutes));
                    return;
                }
            }
            ActivateIndefinite();
        }

        // ---------- Option Handlers ----------

        private void OnKeepScreenChanged(object sender, EventArgs e)
        {
            if (loadingUi) return;
            AppSettings.KeepScreenOn = keepScreenToggle.Checked;
            AppSettings.Save();
            ApplyExecutionState();
            RefreshUi();
        }

        private void OnTrayScreenToggleClick(object sender, EventArgs e)
        {
            keepScreenToggle.Checked = !keepScreenToggle.Checked;
        }

        private void OnStartupChanged(object sender, EventArgs e)
        {
            if (loadingUi) return;
            try
            {
                AppSettings.SetStartupEnabled(startupToggle.Checked);
            }
            catch (Exception ex)
            {
                loadingUi = true;
                startupToggle.Checked = !startupToggle.Checked;
                loadingUi = false;
                MessageBox.Show(this, "Could not update startup setting: " + ex.Message,
                    "StayAwake", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnAutoStartChanged(object sender, EventArgs e)
        {
            if (loadingUi) return;
            AppSettings.AutoStartAwake = autoStartToggle.Checked;
            autoModeBtn.Enabled = autoStartToggle.Checked;
            autoModeBtn.Invalidate();
            AppSettings.Save();
        }

        private void SelectAutoStartMode(string key)
        {
            for (int i = 0; i < AutoStartOptions.Length; i++)
            {
                if (string.Equals(AutoStartOptions[i].Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    autoModeBtn.Text = AutoStartOptions[i].Display;
                    autoModeBtn.Invalidate();
                    return;
                }
            }
            autoModeBtn.Text = AutoStartOptions[0].Display;
            autoModeBtn.Invalidate();
        }

        // ---------- Tick & Power ----------

        private void OnTick(object sender, EventArgs e)
        {
            if (active && !paused)
            {
                ApplyExecutionState();
                if (hasTimer && DateTime.Now >= endTime)
                {
                    DeactivateAwake();
                    tray.ShowBalloonTip(3500, "StayAwake", "Timer finished. Normal power settings resumed.", ToolTipIcon.Info);
                    return;
                }
            }
            RefreshUi();
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume && active && !paused)
            {
                ApplyExecutionState();
            }
        }

        // ---------- Refresh UI ----------

        private void RefreshUi()
        {
            if (theme == null) return;

            string modeNote = AppSettings.KeepScreenOn ? "PC + Screen awake" : "PC only (screen may sleep)";

            // Header badge & bolt
            if (!active)
            {
                statusPill.Text = "IDLE";
                statusPill.BgColor = theme.IdleBadgeBg;
                statusPill.ForeColorValue = theme.IdleBadgeText;
                statusPill.DotColor = theme.TextMuted;
                boltBadge.BadgeColor = theme.TextMuted;
                progressBar.Value = 0.0;
                progressBar.FillColor = theme.Accent;
            }
            else if (paused)
            {
                statusPill.Text = "PAUSED";
                statusPill.BgColor = theme.PausedSoft;
                statusPill.ForeColorValue = theme.PausedText;
                statusPill.DotColor = theme.Paused;
                boltBadge.BadgeColor = theme.Paused;
                progressBar.FillColor = theme.Paused;
            }
            else
            {
                statusPill.Text = "ACTIVE";
                statusPill.BgColor = theme.ActiveSoft;
                statusPill.ForeColorValue = theme.ActiveText;
                statusPill.DotColor = theme.Active;
                boltBadge.BadgeColor = theme.Active;
                progressBar.FillColor = theme.Active;
            }
            statusPill.Invalidate();
            boltBadge.Invalidate();

            // Primary action button
            if (active)
            {
                primaryActionBtn.Text = "Turn Off";
                primaryActionBtn.NormalBg = theme.Danger;
                primaryActionBtn.HoverBg = theme.DangerHover;
                primaryActionBtn.PressedBg = PillButton.Blend(theme.DangerHover, Color.Black, 0.1f);
                primaryActionBtn.NormalFore = Color.White;
            }
            else
            {
                primaryActionBtn.Text = "Keep Awake";
                primaryActionBtn.NormalBg = theme.Accent;
                primaryActionBtn.HoverBg = theme.AccentHover;
                primaryActionBtn.PressedBg = PillButton.Blend(theme.AccentHover, Color.Black, 0.1f);
                primaryActionBtn.NormalFore = Color.White;
            }
            primaryActionBtn.Invalidate();

            // Hero readout, subtitle, progress, contextual row
            if (!active)
            {
                heroReadout.Text = "Off";
                heroSubtitle.Text = "Windows sleep and screen timeout are normal";
                repeatLastBtn.Text = "Repeat Last (" + FormatLastDurationLabel(AppSettings.LastDurationMinutes) + ")";
                repeatLastBtn.Visible = true;
                startIndefBtn.Visible = true;
                pauseResumeBtn.Visible = false;
                add15Btn.Visible = false;
                add30Btn.Visible = false;
                add60Btn.Visible = false;
                indefHintLabel.Visible = false;
            }
            else if (!hasTimer)
            {
                heroReadout.Text = "Indefinite";
                heroSubtitle.Text = modeNote + " \u00B7 Until you turn it off";
                progressBar.Value = 1.0;
                repeatLastBtn.Visible = false;
                startIndefBtn.Visible = false;
                pauseResumeBtn.Visible = false;
                add15Btn.Visible = false;
                add30Btn.Visible = false;
                add60Btn.Visible = false;
                indefHintLabel.Visible = true;
            }
            else
            {
                TimeSpan left = paused ? pausedRemaining : (endTime - DateTime.Now);
                if (left.TotalSeconds < 0) left = TimeSpan.Zero;
                heroReadout.Text = FormatCountdown(left);

                if (paused)
                {
                    heroSubtitle.Text = "Paused \u00B7 Click Resume to continue";
                    pauseResumeBtn.Text = "Resume";
                }
                else
                {
                    bool tomorrow = endTime.Date > DateTime.Now.Date;
                    string endStr = endTime.ToString("h:mm tt", CultureInfo.CurrentCulture);
                    heroSubtitle.Text = (tomorrow ? "Until Tomorrow " : "Until ") + endStr + " \u00B7 " + modeNote;
                    pauseResumeBtn.Text = "Pause";
                }

                if (totalDuration.TotalSeconds > 0)
                {
                    progressBar.Value = left.TotalSeconds / totalDuration.TotalSeconds;
                }
                else
                {
                    progressBar.Value = 0.0;
                }

                repeatLastBtn.Visible = false;
                startIndefBtn.Visible = false;
                pauseResumeBtn.Visible = true;
                add15Btn.Visible = true;
                add30Btn.Visible = true;
                add60Btn.Visible = true;
                indefHintLabel.Visible = false;
            }

            // Preset highlight
            for (int i = 0; i < presetBtns.Length; i++)
            {
                PresetItem p = (PresetItem)presetBtns[i].Tag;
                bool isSel = active && string.Equals(activePresetKey, p.Key, StringComparison.OrdinalIgnoreCase);
                if (presetBtns[i].Selected != isSel)
                {
                    presetBtns[i].Selected = isSel;
                    presetBtns[i].Invalidate();
                }
            }

            // Tray updates
            if (tray != null)
            {
                if (!active)
                {
                    tray.Icon = offIcon;
                    trayStatusItem.Text = "StayAwake \u2014 Off";
                    trayToggleItem.Text = "Turn On (Indefinite)";
                    trayPauseItem.Visible = false;
                    tray.Text = Truncate63("StayAwake: Off");
                }
                else if (!hasTimer)
                {
                    tray.Icon = onIcon;
                    trayStatusItem.Text = "StayAwake \u2014 Indefinite";
                    trayToggleItem.Text = "Turn Off";
                    trayPauseItem.Visible = false;
                    tray.Text = Truncate63("StayAwake: Indefinite (" + (AppSettings.KeepScreenOn ? "PC+Screen" : "PC only") + ")");
                }
                else
                {
                    TimeSpan left = paused ? pausedRemaining : (endTime - DateTime.Now);
                    if (left.TotalSeconds < 0) left = TimeSpan.Zero;
                    string shortSpan = FormatShortSpan(left);
                    if (paused)
                    {
                        tray.Icon = pausedIcon;
                        trayStatusItem.Text = "StayAwake \u2014 Paused (" + shortSpan + " left)";
                        trayPauseItem.Text = "Resume";
                        tray.Text = Truncate63("StayAwake: Paused (" + shortSpan + " left)");
                    }
                    else
                    {
                        tray.Icon = onIcon;
                        string endStr = endTime.ToString("h:mm tt", CultureInfo.CurrentCulture);
                        trayStatusItem.Text = "StayAwake \u2014 " + shortSpan + " left";
                        trayPauseItem.Text = "Pause";
                        tray.Text = Truncate63("StayAwake: " + shortSpan + " left (until " + endStr + ")");
                    }
                    trayToggleItem.Text = "Turn Off";
                    trayPauseItem.Visible = true;
                }

                trayScreenItem.Checked = AppSettings.KeepScreenOn;
                for (int i = 0; i < trayPresetItems.Count; i++)
                {
                    PresetItem p = (PresetItem)trayPresetItems[i].Tag;
                    trayPresetItems[i].Checked = active && string.Equals(activePresetKey, p.Key, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        // ---------- Parsing & Formatting ----------

        private static bool TryParseDurationMinutes(string raw, out double minutes)
        {
            minutes = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().ToLowerInvariant();

            // Format: h:mm (e.g. 2:30, 12:15)
            Match colon = Regex.Match(s, @"^(\d+)\s*:\s*(\d{1,2})$");
            if (colon.Success)
            {
                int hh = int.Parse(colon.Groups[1].Value, CultureInfo.InvariantCulture);
                int mm = int.Parse(colon.Groups[2].Value, CultureInfo.InvariantCulture);
                if (mm >= 60) return false;
                minutes = hh * 60.0 + mm;
                return minutes > 0;
            }

            // Format: 2h 30m, 2h, 90m, 1.5h
            Match hm = Regex.Match(s, @"^(?:(\d+(?:\.\d+)?)\s*h(?:ours?|rs?)?)?\s*(?:(\d+(?:\.\d+)?)\s*m(?:ins?|inutes?)?)?$");
            if (hm.Success && (hm.Groups[1].Success || hm.Groups[2].Success))
            {
                double total = 0;
                if (hm.Groups[1].Success)
                {
                    double hVal;
                    if (!double.TryParse(hm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out hVal)) return false;
                    total += hVal * 60.0;
                }
                if (hm.Groups[2].Success)
                {
                    double mVal;
                    if (!double.TryParse(hm.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out mVal)) return false;
                    total += mVal;
                }
                minutes = total;
                return minutes > 0;
            }

            // Plain number = hours (e.g. 1.5, 13)
            double hrs;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out hrs) ||
                double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out hrs))
            {
                minutes = hrs * 60.0;
                return minutes > 0;
            }

            return false;
        }

        private static bool TryParseUntilTime(string raw, out DateTime target)
        {
            target = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();

            string[] formats = new string[]
            {
                "h:mm tt", "h:mmtt", "hh:mm tt", "hh:mmtt",
                "h tt", "htt", "h:mm", "HH:mm", "H:mm", "HHmm"
            };

            DateTime parsed;
            bool ok = DateTime.TryParseExact(s, formats, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out parsed);
            if (!ok)
            {
                ok = DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out parsed);
            }
            if (!ok)
            {
                ok = DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out parsed);
            }
            if (!ok) return false;

            DateTime now = DateTime.Now;
            DateTime candidate = new DateTime(now.Year, now.Month, now.Day, parsed.Hour, parsed.Minute, 0);
            if (candidate <= now.AddMinutes(1))
            {
                candidate = candidate.AddDays(1);
            }
            target = candidate;
            return true;
        }

        private static DateTime RoundUpToHalfHour(DateTime dt)
        {
            int mins = dt.Minute;
            int add = mins == 0 ? 0 : (mins <= 30 ? (30 - mins) : (60 - mins));
            return new DateTime(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, 0).AddMinutes(add);
        }

        private static string FormatCountdown(TimeSpan ts)
        {
            int totalHours = (int)ts.TotalHours;
            return string.Format("{0:00}:{1:00}:{2:00}", totalHours, ts.Minutes, ts.Seconds);
        }

        private static string FormatShortSpan(TimeSpan ts)
        {
            int totalMins = Math.Max(0, (int)Math.Ceiling(ts.TotalMinutes));
            if (totalMins == 0) return "<1m";
            int h = totalMins / 60;
            int m = totalMins % 60;
            if (h > 0 && m > 0) return string.Format("{0}h {1}m", h, m);
            if (h > 0) return string.Format("{0}h", h);
            return string.Format("{0}m", m);
        }

        private static string FormatLastDurationLabel(int minutes)
        {
            if (minutes == -1) return "Indefinite";
            if (minutes < 60) return minutes.ToString() + "m";
            if (minutes % 60 == 0) return (minutes / 60).ToString() + "h";
            return (minutes / 60).ToString() + "h " + (minutes % 60).ToString() + "m";
        }

        private static string FindPresetKeyForMinutes(int minutes)
        {
            for (int i = 0; i < Presets.Length; i++)
            {
                if (Presets[i].Minutes == minutes) return Presets[i].Key;
            }
            return "";
        }

        private static string Truncate63(string s)
        {
            if (s.Length <= 63) return s;
            return s.Substring(0, 63);
        }

        // ---------- Window / Exit ----------

        private void ShowFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
        }

        private void OnOpenClick(object sender, EventArgs e)
        {
            ShowFromTray();
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            reallyExit = true;
            Close();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized)
            {
                Hide();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            if (tick != null)
            {
                tick.Stop();
                tick.Dispose();
                tick = null;
            }

            if (powerSubscribed)
            {
                SystemEvents.PowerModeChanged -= new PowerModeChangedEventHandler(OnPowerModeChanged);
                powerSubscribed = false;
            }

            NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);

            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }

            if (autoModeMenu != null)
            {
                autoModeMenu.Dispose();
                autoModeMenu = null;
            }

            DestroyIconSafe(ref onIcon, ref onIconHandle);
            DestroyIconSafe(ref pausedIcon, ref pausedIconHandle);
            DestroyIconSafe(ref offIcon, ref offIconHandle);

            base.OnFormClosing(e);
        }

        private void DestroyIconSafe(ref Icon icon, ref IntPtr handle)
        {
            if (icon != null)
            {
                icon.Dispose();
                icon = null;
            }
            if (handle != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(handle);
                handle = IntPtr.Zero;
            }
        }
    }
}
