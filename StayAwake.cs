// StayAwake - keeps your PC and screen awake, like PowerToys Awake but with
// hour-based timers, an indefinite mode, a tray icon, and a Windows-startup option.
// Build: run build.bat (uses the C# compiler built into Windows, no installs needed).

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace StayAwakeApp
{
    public class MainForm : Form
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint SetThreadExecutionState(uint esFlags);

        private const uint ES_CONTINUOUS = 0x80000000;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002;

        private const string RunKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string AppRegName = "StayAwake";

        // Brand palette
        private static readonly Color BrandBlue = Color.FromArgb(37, 99, 235);   // #2563EB
        private static readonly Color BrandBlueDark = Color.FromArgb(29, 78, 216);
        private static readonly Color InkNavy = Color.FromArgb(15, 23, 42);
        private static readonly Color SlateGray = Color.FromArgb(100, 116, 139);
        private static readonly Color LineGray = Color.FromArgb(226, 232, 240);
        private static readonly Color OffGray = Color.FromArgb(148, 163, 184);
        private static readonly Color DangerRed = Color.FromArgb(220, 38, 38);

        private bool active = false;
        private bool hasTimer = false;
        private DateTime endTime = DateTime.MinValue;
        private bool reallyExit = false;
        private bool startHidden = false;
        private bool loadingUi = false;

        private Label headerStatus;
        private Label statusText;
        private Button toggleButton;
        private TextBox customHoursBox;
        private CheckBox startupCheck;
        private NotifyIcon tray;
        private ToolStripMenuItem trayToggleItem;
        private Timer tick;
        private Icon onIcon;
        private Icon offIcon;

        [STAThread]
        public static void Main(string[] args)
        {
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
            Application.Run(new MainForm(hidden));
        }

        public MainForm(bool hidden)
        {
            startHidden = hidden;
            onIcon = MakeBoltIcon(BrandBlue);
            offIcon = MakeBoltIcon(OffGray);
            BuildUi();
            BuildTray();

            tick = new Timer();
            tick.Interval = 1000;
            tick.Tick += new EventHandler(OnTick);
            tick.Start();

            loadingUi = true;
            startupCheck.Checked = IsStartupEnabled();
            loadingUi = false;

            RefreshUi();
        }

        protected override void SetVisibleCore(bool value)
        {
            // Start hidden in the tray when launched with /tray (Windows startup).
            if (startHidden)
            {
                startHidden = false;
                base.SetVisibleCore(false);
                return;
            }
            base.SetVisibleCore(value);
        }

        // ---------- UI ----------

        private void BuildUi()
        {
            Text = "StayAwake";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(400, 448);
            BackColor = Color.White;
            Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterScreen;
            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (Exception)
            {
                Icon = onIcon;
            }

            // Brand header band
            Panel header = new Panel();
            header.Location = new Point(0, 0);
            header.Size = new Size(400, 64);
            header.BackColor = BrandBlue;
            Controls.Add(header);

            Label title = new Label();
            title.Location = new Point(18, 10);
            title.Size = new Size(220, 28);
            title.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            title.ForeColor = Color.White;
            title.BackColor = BrandBlue;
            title.Text = "StayAwake";
            header.Controls.Add(title);

            Label subtitle = new Label();
            subtitle.Location = new Point(20, 38);
            subtitle.Size = new Size(220, 18);
            subtitle.Font = new Font("Segoe UI", 8.5f);
            subtitle.ForeColor = Color.FromArgb(191, 219, 254);
            subtitle.BackColor = BrandBlue;
            subtitle.Text = "Keep your PC awake";
            header.Controls.Add(subtitle);

            headerStatus = new Label();
            headerStatus.Location = new Point(250, 20);
            headerStatus.Size = new Size(132, 24);
            headerStatus.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            headerStatus.ForeColor = Color.White;
            headerStatus.BackColor = BrandBlueDark;
            headerStatus.TextAlign = ContentAlignment.MiddleCenter;
            headerStatus.Text = "OFF";
            header.Controls.Add(headerStatus);

            // Status + main toggle
            statusText = new Label();
            statusText.Location = new Point(20, 78);
            statusText.Size = new Size(360, 30);
            statusText.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            statusText.ForeColor = InkNavy;
            statusText.Text = "Off";
            Controls.Add(statusText);

            toggleButton = new Button();
            toggleButton.Location = new Point(20, 114);
            toggleButton.Size = new Size(360, 40);
            toggleButton.FlatStyle = FlatStyle.Flat;
            toggleButton.FlatAppearance.BorderSize = 0;
            toggleButton.BackColor = BrandBlue;
            toggleButton.ForeColor = Color.White;
            toggleButton.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            toggleButton.Text = "Turn On (indefinite)";
            toggleButton.Click += new EventHandler(OnToggleClick);
            Controls.Add(toggleButton);

            AddLine(168);

            Label cap1 = MakeCaption("QUICK TIMER  -  CLICK TO ADD HOURS", 20, 180);
            Controls.Add(cap1);

            // 1h..8h grid (2 rows x 4)
            for (int i = 0; i < 8; i++)
            {
                int col = i % 4;
                int row = i / 4;
                Button b = new Button();
                b.Location = new Point(20 + col * 92, 202 + row * 40);
                b.Size = new Size(84, 34);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = LineGray;
                b.BackColor = Color.White;
                b.ForeColor = InkNavy;
                b.Text = "+" + (i + 1).ToString() + "h";
                b.Tag = (double)(i + 1);
                b.Click += new EventHandler(OnHourButton);
                Controls.Add(b);
            }

            customHoursBox = new TextBox();
            customHoursBox.Location = new Point(20, 290);
            customHoursBox.Size = new Size(256, 28);
            customHoursBox.Font = new Font("Segoe UI", 10f);
            SetPlaceholder(customHoursBox, "Custom hours (e.g. 1.5)");
            Controls.Add(customHoursBox);

            Button startBtn = new Button();
            startBtn.Location = new Point(288, 288);
            startBtn.Size = new Size(92, 30);
            startBtn.FlatStyle = FlatStyle.Flat;
            startBtn.FlatAppearance.BorderSize = 0;
            startBtn.BackColor = BrandBlueDark;
            startBtn.ForeColor = Color.White;
            startBtn.Text = "Start";
            startBtn.Click += new EventHandler(OnCustomStart);
            Controls.Add(startBtn);

            AddLine(332);

            startupCheck = new CheckBox();
            startupCheck.Location = new Point(20, 344);
            startupCheck.Size = new Size(360, 24);
            startupCheck.ForeColor = InkNavy;
            startupCheck.Text = "Launch on Windows startup (starts in tray)";
            startupCheck.CheckedChanged += new EventHandler(OnStartupChanged);
            Controls.Add(startupCheck);

            Label note = new Label();
            note.Location = new Point(20, 374);
            note.Size = new Size(360, 20);
            note.ForeColor = SlateGray;
            note.Text = "Closing the window keeps it running in the system tray.";
            Controls.Add(note);

            Label hint = new Label();
            hint.Location = new Point(20, 396);
            hint.Size = new Size(360, 40);
            hint.ForeColor = SlateGray;
            hint.Text = "Right-click the tray icon for quick timers. Blue bolt = on, gray bolt = off. Timer buttons add time; when it runs out, StayAwake turns off.";
            Controls.Add(hint);
        }

        private void AddLine(int y)
        {
            Panel line = new Panel();
            line.Location = new Point(20, y);
            line.Size = new Size(360, 1);
            line.BackColor = LineGray;
            Controls.Add(line);
        }

        private Label MakeCaption(string text, int x, int y)
        {
            Label l = new Label();
            l.Location = new Point(x, y);
            l.Size = new Size(340, 18);
            l.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            l.ForeColor = SlateGray;
            l.Text = text;
            return l;
        }

        private void SetPlaceholder(TextBox box, string placeholder)
        {
            box.ForeColor = Color.Gray;
            box.Text = placeholder;
            box.GotFocus += delegate(object s, EventArgs e)
            {
                if (box.ForeColor == Color.Gray)
                {
                    box.Text = "";
                    box.ForeColor = InkNavy;
                }
            };
            box.LostFocus += delegate(object s, EventArgs e)
            {
                if (box.Text.Trim().Length == 0)
                {
                    box.ForeColor = Color.Gray;
                    box.Text = placeholder;
                }
            };
        }

        // ---------- Tray ----------

        private void BuildTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            trayToggleItem = new ToolStripMenuItem("Turn On (indefinite)");
            trayToggleItem.Click += new EventHandler(OnToggleClick);
            menu.Items.Add(trayToggleItem);
            menu.Items.Add(new ToolStripSeparator());

            for (int h = 1; h <= 8; h++)
            {
                ToolStripMenuItem mi = new ToolStripMenuItem("+" + h.ToString() + " hour" + (h > 1 ? "s" : ""));
                mi.Tag = (double)h;
                mi.Click += new EventHandler(OnHourButton);
                menu.Items.Add(mi);
            }

            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem open = new ToolStripMenuItem("Open");
            open.Click += new EventHandler(OnOpen);
            menu.Items.Add(open);
            ToolStripMenuItem exit = new ToolStripMenuItem("Exit");
            exit.Click += new EventHandler(OnExit);
            menu.Items.Add(exit);

            tray = new NotifyIcon();
            tray.Icon = offIcon;
            tray.Text = "StayAwake - Off";
            tray.Visible = true;
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += new EventHandler(OnOpen);
        }

        private Icon MakeBoltIcon(Color c)
        {
            Bitmap bmp = new Bitmap(32, 32);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush br = new SolidBrush(c))
                {
                    g.FillEllipse(br, 1, 1, 30, 30);
                }
                Point[] bolt = new Point[]
                {
                    new Point(18, 4), new Point(9, 18), new Point(15, 18),
                    new Point(13, 28), new Point(23, 13), new Point(16, 13)
                };
                using (SolidBrush wb = new SolidBrush(Color.White))
                {
                    g.FillPolygon(wb, bolt);
                }
            }
            return Icon.FromHandle(bmp.GetHicon());
        }

        // ---------- Actions ----------

        private void OnToggleClick(object sender, EventArgs e)
        {
            if (active)
            {
                Deactivate();
            }
            else
            {
                ActivateAwake(false, 0);
            }
        }

        private void OnHourButton(object sender, EventArgs e)
        {
            double h = 1;
            Control ctl = sender as Control;
            if (ctl != null && ctl.Tag is double) h = (double)ctl.Tag;
            ToolStripMenuItem mi = sender as ToolStripMenuItem;
            if (mi != null && mi.Tag is double) h = (double)mi.Tag;
            AddHours(h);
        }

        private void OnCustomStart(object sender, EventArgs e)
        {
            string raw = customHoursBox.ForeColor == Color.Gray ? "" : customHoursBox.Text.Trim();
            double h;
            bool ok = double.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out h);
            if (!ok)
            {
                ok = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out h);
            }
            if (!ok || h <= 0 || h > 240)
            {
                MessageBox.Show(this, "Enter a number of hours between 0 and 240 (e.g. 1.5).",
                    "StayAwake", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            ActivateAwake(true, h);
        }

        private void AddHours(double h)
        {
            if (active && hasTimer)
            {
                endTime = endTime.AddHours(h);
            }
            else
            {
                endTime = DateTime.Now.AddHours(h);
                hasTimer = true;
            }
            if (!active) SetAwake(true);
            active = true;
            RefreshUi();
        }

        private void ActivateAwake(bool timed, double h)
        {
            hasTimer = timed;
            if (timed) endTime = DateTime.Now.AddHours(h);
            SetAwake(true);
            active = true;
            RefreshUi();
        }

        private void Deactivate()
        {
            SetAwake(false);
            active = false;
            hasTimer = false;
            RefreshUi();
        }

        private void SetAwake(bool on)
        {
            if (on)
            {
                SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
            }
            else
            {
                SetThreadExecutionState(ES_CONTINUOUS);
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (active)
            {
                // Re-assert each second; harmless and robust.
                SetAwake(true);
                if (hasTimer && DateTime.Now >= endTime)
                {
                    Deactivate();
                    tray.ShowBalloonTip(3000, "StayAwake", "Timer finished. Normal power settings resumed.", ToolTipIcon.Info);
                    return;
                }
            }
            RefreshUi();
        }

        private void RefreshUi()
        {
            string status;
            if (!active)
            {
                status = "Off";
            }
            else if (!hasTimer)
            {
                status = "On - indefinite";
            }
            else
            {
                TimeSpan left = endTime - DateTime.Now;
                if (left.TotalSeconds < 0) left = TimeSpan.Zero;
                status = string.Format("On - {0}h {1:00}m {2:00}s left",
                    (int)left.TotalHours, left.Minutes, left.Seconds);
            }

            statusText.Text = status;
            headerStatus.Text = active ? "ON" : "OFF";
            headerStatus.BackColor = active ? Color.FromArgb(22, 163, 74) : BrandBlueDark;
            toggleButton.Text = active ? "Turn Off" : "Turn On (indefinite)";
            toggleButton.BackColor = active ? DangerRed : BrandBlue;
            trayToggleItem.Text = active ? "Turn Off" : "Turn On (indefinite)";
            tray.Icon = active ? onIcon : offIcon;

            string tip = "StayAwake - " + status;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            tray.Text = tip;
        }

        // ---------- Startup ----------

        private bool IsStartupEnabled()
        {
            RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            if (key == null) return false;
            object v = key.GetValue(AppRegName);
            key.Close();
            return v != null;
        }

        private void OnStartupChanged(object sender, EventArgs e)
        {
            if (loadingUi) return;
            try
            {
                RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                if (key == null) return;
                if (startupCheck.Checked)
                {
                    key.SetValue(AppRegName, "\"" + Application.ExecutablePath + "\" /tray");
                }
                else
                {
                    key.DeleteValue(AppRegName, false);
                }
                key.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not update startup setting: " + ex.Message,
                    "StayAwake", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ---------- Window / exit ----------

        private void OnOpen(object sender, EventArgs e)
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void OnExit(object sender, EventArgs e)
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
            SetAwake(false);
            tray.Visible = false;
            base.OnFormClosing(e);
        }
    }
}
