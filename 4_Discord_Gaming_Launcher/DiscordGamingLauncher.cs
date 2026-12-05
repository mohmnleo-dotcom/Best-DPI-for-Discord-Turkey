using System;
using System.IO;
using System.Net.Sockets;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using System.Management;
using Microsoft.Win32;

namespace DiscordGamingHub
{
    public class CustomGameItem
    {
        public string Name { get; set; }
        public string ExePath { get; set; }
    }

    public class MainForm : Form
    {
        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        private const string APP_VERSION = "v1.1";
        private const string INTERNET_SETTINGS_KEY = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        private const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
        // Excludes local & major game/Google domains from temporary WinINet proxy; pythonanywhere & discord stay routed via http_bridge
        private const string PROXY_OVERRIDE_LIST = "<local>;*.google.*;*.googleapis.com;*.gstatic.com;*.googleusercontent.com;*.youtube.*;*.gmail.com;*.epicgames.*;*.unrealengine.com;*.steampowered.*;*.steamcommunity.com;*.steamstatic.com;*.riotgames.*;*.pvp.net;*.playvalorant.com;*.leagueoflegends.com;*.activision.*;*.callofduty.*;*.battle.net;*.demonware.net;*.ubisoft.*;*.ubisoftconnect.com;*.ubi.com;*.ea.*";

        private static readonly string[] ENGINE_PROFILES = new string[]
        {
            "-i 127.0.0.1 -p 1080 --split 2",
            "-i 127.0.0.1 -p 1080 --tlsrec 1+s --split 2",
            "-i 127.0.0.1 -p 1080 --disoob 1",
            "-i 127.0.0.1 -p 1080 --split 2 --disorder 1+s"
        };

        private static readonly string[] ENGINE_PROFILE_NAMES = new string[]
        {
            "--split 2",
            "--tlsrec 1+s --split 2",
            "--disoob 1",
            "--split 2 --disorder 1+s"
        };

        private class ClientMonitorState
        {
            public string Label;
            public string AppFolderName;
            public string ExeName;
            public string ProcessName;
            public string UpdaterLogPath;
            public string RendererLogPath;
            public long UpdaterOffset;
            public long RendererOffset;
            public bool AlreadyHealthy;
            public bool LaunchRequested;
            public bool UpdaterComplete;
            public bool RendererReady;
            public bool Downloading;
            public bool HasError;
            public string LastErrorSnippet;
            public int ReadyTick;
        }

        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private Label lblSystemStatus;
        private Label lblLog;
        private CheckBox chkToast;
        private CheckBox chkMinimizeToTray;
        private CheckBox chkPriorityBoost;
        private Button btnBothDiscords;
        private Button btnDiscordOnly;
        private Button btnDiscordPTB;
        private RadioButton rbDiscordBoth;
        private RadioButton rbDiscordStable;
        private RadioButton rbDiscordPTB;
        private Button btnValorant;
        private Button btnAddCustomGame;
        private Button btnCheck;
        private Button btnRepair;
        private Button btnStop;
        private FlowLayoutPanel pnlCustomGamesList;
        private System.Windows.Forms.Timer statusTimer;
        private System.Windows.Forms.Timer handshakeTimer;

        private bool isStoppedByUser = false;
        private bool isHandshakeActive = false;
        private bool isTuningEngine = false;
        private int activeProfileIndex = 0;
        private readonly object engineLock = new object();
        private string baseDir;
        private string customGamesJsonPath;
        private string profileConfigPath;
        private List<CustomGameItem> customGames = new List<CustomGameItem>();

        public MainForm()
        {
            baseDir = AppDomain.CurrentDomain.BaseDirectory;
            customGamesJsonPath = Path.Combine(baseDir, "custom_games.json");
            profileConfigPath = Path.Combine(baseDir, "engine_profile.txt");
            LoadSavedProfile();

            InitializeComponent();
            LoadCustomGames();
            RenderCustomGamesList();
            EnsureBootCleaner();
            RestoreCleanProxy();
            StartEngines(true);
            UpdateStatus();
            VerifyOrRetuneEngineAsync(false);

            statusTimer = new System.Windows.Forms.Timer();
            statusTimer.Interval = 3000;
            statusTimer.Tick += (s, e) => UpdateStatus();
            statusTimer.Start();
        }

        private void InitializeComponent()
        {
            this.Text = "Discord Safe Bypass - Gaming Hub " + APP_VERSION;
            this.ClientSize = new Size(570, 760);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.BackColor = Color.FromArgb(13, 13, 19);
            this.ForeColor = Color.White;
            this.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            this.RightToLeft = RightToLeft.Yes;
            this.RightToLeftLayout = true;

            string iconPath = Path.Combine(baseDir, "discord_purple_black.ico");
            if (File.Exists(iconPath))
            {
                try { this.Icon = new Icon(iconPath); } catch { }
            }

            // --- Header Panel ---
            Panel pnlHeader = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(570, 80),
                BackColor = Color.FromArgb(22, 19, 34)
            };
            pnlHeader.Paint += (s, e) =>
            {
                using (Pen p = new Pen(Color.FromArgb(124, 58, 237), 2))
                {
                    e.Graphics.DrawLine(p, 0, pnlHeader.Height - 1, pnlHeader.Width, pnlHeader.Height - 1);
                }
            };

            string pngPath = Path.Combine(baseDir, "discord_purple_black.png");
            PictureBox picLogo = new PictureBox
            {
                Size = new Size(54, 54),
                Location = new Point(14, 13),
                SizeMode = PictureBoxSizeMode.Zoom
            };
            if (File.Exists(pngPath))
            {
                try
                {
                    byte[] imgBytes = File.ReadAllBytes(pngPath);
                    using (MemoryStream ms = new MemoryStream(imgBytes))
                    {
                        picLogo.Image = Image.FromStream(ms);
                    }
                }
                catch { }
            }

            Label lblTitle = new Label
            {
                Text = "Discord Safe Bypass - Gaming Hub " + APP_VERSION,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(78, 16),
                AutoSize = true
            };

            Label lblSubtitle = new Label
            {
                Text = "مشغل ديسكورد والألعاب الذكي (ضبط تلقائي + مراقبة حقيقية للتحديث + عزل 0ms بنق)",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(196, 181, 253),
                Location = new Point(78, 44),
                AutoSize = true
            };

            pnlHeader.Controls.Add(picLogo);
            pnlHeader.Controls.Add(lblTitle);
            pnlHeader.Controls.Add(lblSubtitle);
            this.Controls.Add(pnlHeader);

            int y = 92;

            // --- Status Banner ---
            Panel pnlStatus = new Panel
            {
                Location = new Point(15, y),
                Size = new Size(540, 56),
                BackColor = Color.FromArgb(22, 21, 32)
            };
            pnlStatus.Paint += (s, e) =>
            {
                using (Pen p = new Pen(Color.FromArgb(48, 42, 70), 1))
                {
                    e.Graphics.DrawRectangle(p, 0, 0, pnlStatus.Width - 1, pnlStatus.Height - 1);
                }
            };

            Label lblStatusTitle = new Label
            {
                Text = "حالة اتصال النظام والمحرك:",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(196, 181, 253),
                Location = new Point(10, 6),
                AutoSize = true
            };

            lblSystemStatus = new Label
            {
                Text = "جاري التحقق من المحرك والاتصال...",
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                ForeColor = Color.FromArgb(52, 211, 153),
                Location = new Point(10, 26),
                AutoSize = true
            };

            pnlStatus.Controls.Add(lblStatusTitle);
            pnlStatus.Controls.Add(lblSystemStatus);
            this.Controls.Add(pnlStatus);
            y += 66;

            // ==========================================
            // 1. الزر الرئيسي في الأعلى (نيلي): تشغيل الاثنين معاً
            // ==========================================
            btnBothDiscords = new Button
            {
                Text = "►  تشغيل ديسكورد الرسمي و PTB معاً (فتح الاثنين)",
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(79, 70, 229),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(540, 42),
                Location = new Point(15, y),
                Cursor = Cursors.Hand
            };
            btnBothDiscords.FlatAppearance.BorderSize = 0;
            btnBothDiscords.Click += (s, e) => { if (rbDiscordBoth != null) rbDiscordBoth.Checked = true; LaunchDiscordCore("both", null, null, false); };
            this.Controls.Add(btnBothDiscords);
            y += 46;

            // ==========================================
            // 2. أزرار التشغيل المستقلة (الأخضر والبنفسجي جنباً إلى جنب)
            // ==========================================
            btnDiscordOnly = new Button
            {
                Text = "►  الرسمي فقط (Stable)",
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(5, 150, 105),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(265, 38),
                Location = new Point(15, y),
                Cursor = Cursors.Hand
            };
            btnDiscordOnly.FlatAppearance.BorderSize = 0;
            btnDiscordOnly.Click += (s, e) => { if (rbDiscordStable != null) rbDiscordStable.Checked = true; LaunchDiscordCore("discord", null, null, false); };
            this.Controls.Add(btnDiscordOnly);

            btnDiscordPTB = new Button
            {
                Text = "►  التجريبي فقط (PTB)",
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(109, 40, 217),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(265, 38),
                Location = new Point(290, y),
                Cursor = Cursors.Hand
            };
            btnDiscordPTB.FlatAppearance.BorderSize = 0;
            btnDiscordPTB.Click += (s, e) => { if (rbDiscordPTB != null) rbDiscordPTB.Checked = true; LaunchDiscordCore("ptb", null, null, false); };
            this.Controls.Add(btnDiscordPTB);
            y += 44;

            // ==========================================
            // شريط اختيار إصدار ديسكورد المعتمد مع الألعاب
            // ==========================================
            Panel pnlPtbChoice = new Panel
            {
                Location = new Point(15, y),
                Size = new Size(540, 26),
                BackColor = Color.Transparent
            };

            Label lblChoiceTitle = new Label
            {
                Text = "إصدار ديسكورد مع الألعاب:",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(216, 180, 254),
                Location = new Point(0, 3),
                AutoSize = true
            };

            rbDiscordStable = new RadioButton
            {
                Text = "الرسمي (Stable)",
                Checked = true,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(235, 235, 255),
                Location = new Point(190, 1),
                AutoSize = true,
                Cursor = Cursors.Hand
            };

            rbDiscordPTB = new RadioButton
            {
                Text = "التجريبي (PTB)",
                Checked = false,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(235, 235, 255),
                Location = new Point(310, 1),
                AutoSize = true,
                Cursor = Cursors.Hand
            };

            rbDiscordBoth = new RadioButton
            {
                Text = "كلاهما معاً",
                Checked = false,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(235, 235, 255),
                Location = new Point(425, 1),
                AutoSize = true,
                Cursor = Cursors.Hand
            };

            pnlPtbChoice.Controls.Add(lblChoiceTitle);
            pnlPtbChoice.Controls.Add(rbDiscordStable);
            pnlPtbChoice.Controls.Add(rbDiscordPTB);
            pnlPtbChoice.Controls.Add(rbDiscordBoth);
            this.Controls.Add(pnlPtbChoice);
            y += 28;

            // ==========================================
            // 3. الزر الثالث (أحمر): تشغيل فالورانت معاً
            // ==========================================
            btnValorant = new Button
            {
                Text = "►  تشغيل ديسكورد + لعبة VALORANT معاً",
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(190, 18, 60),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(540, 44),
                Location = new Point(15, y),
                Cursor = Cursors.Hand
            };
            btnValorant.FlatAppearance.BorderSize = 0;
            btnValorant.Click += (s, e) => LaunchValorantDuo();
            this.Controls.Add(btnValorant);
            y += 50;

            // ==========================================
            // 4. القسم الأزرق: الألعاب المخصصة
            // ==========================================
            Panel pnlCustomHeader = new Panel
            {
                Location = new Point(15, y),
                Size = new Size(540, 36)
            };

            Label lblCustomTitle = new Label
            {
                Text = "الألعاب المخصصة (Custom Games):",
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = Color.FromArgb(147, 197, 253),
                Location = new Point(0, 7),
                AutoSize = true
            };

            btnAddCustomGame = new Button
            {
                Text = "+  إضافة لعبة جديدة",
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(29, 78, 216),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(160, 32),
                Location = new Point(380, 2),
                Cursor = Cursors.Hand
            };
            btnAddCustomGame.FlatAppearance.BorderSize = 0;
            btnAddCustomGame.Click += (s, e) => AddNewCustomGame();

            pnlCustomHeader.Controls.Add(lblCustomTitle);
            pnlCustomHeader.Controls.Add(btnAddCustomGame);
            this.Controls.Add(pnlCustomHeader);
            y += 40;

            pnlCustomGamesList = new FlowLayoutPanel
            {
                Location = new Point(15, y),
                Size = new Size(540, 160),
                AutoScroll = true,
                BackColor = Color.FromArgb(20, 19, 29),
                BorderStyle = BorderStyle.FixedSingle,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(5)
            };
            this.Controls.Add(pnlCustomGamesList);
            y += 168;

            // --- Checkboxes Row ---
            chkToast = new CheckBox
            {
                Text = "إظهار إشعار ويندوز المنبثق عند الجاهزية (Toast Notification)",
                Checked = true,
                ForeColor = Color.FromArgb(215, 215, 235),
                Location = new Point(18, y),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
            this.Controls.Add(chkToast);
            y += 24;

            chkPriorityBoost = new CheckBox
            {
                Text = "منح اللعبة أولوية معالج عالية تلقائياً (High CPU Priority Boost)",
                Checked = true,
                ForeColor = Color.FromArgb(215, 215, 235),
                Location = new Point(18, y),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
            this.Controls.Add(chkPriorityBoost);
            y += 24;

            chkMinimizeToTray = new CheckBox
            {
                Text = "التصغير إلى جانب الساعة في شريط المهام بهدوء (Minimize to Tray)",
                Checked = true,
                ForeColor = Color.FromArgb(215, 215, 235),
                Location = new Point(18, y),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
            this.Controls.Add(chkMinimizeToTray);
            y += 30;

            // --- Utility Action Buttons (3 active buttons across 540px) ---
            btnCheck = new Button
            {
                Text = "فحص الاتصال المباشر",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(32, 32, 45),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(174, 34),
                Location = new Point(15, y),
                Cursor = Cursors.Hand
            };
            btnCheck.FlatAppearance.BorderColor = Color.FromArgb(60, 60, 85);
            btnCheck.Click += (s, e) => CheckConnection();
            this.Controls.Add(btnCheck);

            btnRepair = new Button
            {
                Text = "إصلاح العالق وإعادة الضبط",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(191, 219, 254),
                BackColor = Color.FromArgb(23, 45, 78),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(174, 34),
                Location = new Point(198, y),
                Cursor = Cursors.Hand
            };
            btnRepair.FlatAppearance.BorderColor = Color.FromArgb(59, 130, 246);
            btnRepair.Click += (s, e) => RepairAndRelaunch();
            this.Controls.Add(btnRepair);

            btnStop = new Button
            {
                Text = "إيقاف واستعادة النظافة",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(254, 202, 202),
                BackColor = Color.FromArgb(65, 20, 25),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(174, 34),
                Location = new Point(381, y),
                Cursor = Cursors.Hand
            };
            btnStop.FlatAppearance.BorderColor = Color.FromArgb(115, 30, 40);
            btnStop.Click += (s, e) => StopAndRestore();
            this.Controls.Add(btnStop);
            y += 40;

            // --- Log Label ---
            lblLog = new Label
            {
                Text = "مشغل ديسكورد " + APP_VERSION + " جاهز. جاري اختبار إعداد كسر الحجب...",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(180, 180, 205),
                Location = new Point(15, y),
                Size = new Size(540, 44),
                TextAlign = ContentAlignment.TopRight
            };
            this.Controls.Add(lblLog);

            // --- Tray Setup ---
            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("فتح مشغل الألعاب", null, (s, e) => RestoreFromTray());
            trayMenu.Items.Add("تشغيل الاثنين معاً (Stable + PTB)", null, (s, e) => LaunchDiscordCore("both", null, null, false));
            trayMenu.Items.Add("تشغيل ديسكورد الرسمي (Stable)", null, (s, e) => LaunchDiscordCore("discord", null, null, false));
            trayMenu.Items.Add("تشغيل ديسكورد التجريبي (PTB)", null, (s, e) => LaunchDiscordCore("ptb", null, null, false));
            trayMenu.Items.Add("إصلاح العالق وإعادة التشغيل", null, (s, e) => RepairAndRelaunch());
            trayMenu.Items.Add("-");
            trayMenu.Items.Add("إيقاف وخروج", null, (s, e) => { StopAndRestore(); Application.Exit(); });

            trayIcon = new NotifyIcon
            {
                Text = "Discord Safe Gaming Hub " + APP_VERSION,
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            if (File.Exists(iconPath))
            {
                try { trayIcon.Icon = new Icon(iconPath); } catch { }
            }
            trayIcon.DoubleClick += (s, e) => RestoreFromTray();

            this.Resize += (s, e) =>
            {
                if (this.WindowState == FormWindowState.Minimized && chkMinimizeToTray.Checked)
                {
                    this.Hide();
                }
            };

            this.FormClosing += (s, e) =>
            {
                CancelHandshakeTimer();
                if (isHandshakeActive)
                {
                    RestoreCleanProxy();
                    isHandshakeActive = false;
                }
                if (statusTimer != null)
                {
                    statusTimer.Stop();
                    statusTimer.Dispose();
                }
                if (trayIcon != null)
                {
                    trayIcon.Visible = false;
                    trayIcon.Dispose();
                }
            };
        }

        // --- Profile Persistence & Custom Games Management ---
        private void LoadSavedProfile()
        {
            try
            {
                if (File.Exists(profileConfigPath))
                {
                    string txt = File.ReadAllText(profileConfigPath, Encoding.UTF8).Trim();
                    int idx;
                    if (int.TryParse(txt, out idx) && idx >= 0 && idx < ENGINE_PROFILES.Length)
                    {
                        activeProfileIndex = idx;
                    }
                }
            }
            catch { activeProfileIndex = 0; }
        }

        private void SaveActiveProfile()
        {
            try
            {
                File.WriteAllText(profileConfigPath, activeProfileIndex.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        private void LoadCustomGames()
        {
            try
            {
                if (File.Exists(customGamesJsonPath))
                {
                    string json = File.ReadAllText(customGamesJsonPath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    customGames = ser.Deserialize<List<CustomGameItem>>(json) ?? new List<CustomGameItem>();
                }
                else
                {
                    customGames = new List<CustomGameItem>();
                }
            }
            catch
            {
                customGames = new List<CustomGameItem>();
            }
        }

        private void SaveCustomGames()
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(customGames);
                File.WriteAllText(customGamesJsonPath, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private void RenderCustomGamesList()
        {
            pnlCustomGamesList.SuspendLayout();
            pnlCustomGamesList.Controls.Clear();

            if (customGames.Count == 0)
            {
                Label lblEmpty = new Label
                {
                    Text = "لم تقم بإضافة أي ألعاب مخصصة بعد.\nاضغط على زر (+ إضافة لعبة جديدة) بالأزرق أعلاه لاختيار أي لعبة تريد تشغيلها.",
                    ForeColor = Color.FromArgb(140, 140, 160),
                    Font = new Font("Segoe UI", 9f, FontStyle.Italic),
                    Size = new Size(510, 50),
                    TextAlign = ContentAlignment.MiddleCenter
                };
                pnlCustomGamesList.Controls.Add(lblEmpty);
            }
            else
            {
                foreach (CustomGameItem item in customGames)
                {
                    Panel card = new Panel
                    {
                        Size = new Size(510, 58),
                        Margin = new Padding(3, 4, 3, 4),
                        BackColor = Color.FromArgb(25, 23, 35)
                    };
                    card.Paint += (s, e) =>
                    {
                        using (Pen p = new Pen(Color.FromArgb(50, 45, 70), 1))
                        {
                            e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
                        }
                    };

                    Button btnDelete = new Button
                    {
                        Text = "✕",
                        Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                        ForeColor = Color.White,
                        BackColor = Color.FromArgb(153, 27, 27),
                        FlatStyle = FlatStyle.Flat,
                        Size = new Size(28, 22),
                        Location = new Point(474, 5),
                        Cursor = Cursors.Hand
                    };
                    btnDelete.FlatAppearance.BorderSize = 0;
                    btnDelete.MouseEnter += (s, e) => { btnDelete.BackColor = Color.FromArgb(220, 38, 38); };
                    btnDelete.MouseLeave += (s, e) => { btnDelete.BackColor = Color.FromArgb(153, 27, 27); };
                    CustomGameItem currentItem = item;
                    btnDelete.Click += (s, e) => DeleteCustomGame(currentItem);

                    Label lblName = new Label
                    {
                        Text = item.Name,
                        Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                        ForeColor = Color.FromArgb(245, 245, 255),
                        Location = new Point(10, 5),
                        Size = new Size(455, 20),
                        AutoEllipsis = true
                    };

                    Label lblPath = new Label
                    {
                        Text = item.ExePath,
                        Font = new Font("Segoe UI", 8f, FontStyle.Regular),
                        ForeColor = Color.FromArgb(145, 145, 175),
                        Location = new Point(10, 30),
                        Size = new Size(330, 20),
                        AutoEllipsis = true
                    };

                    Button btnLaunchGame = new Button
                    {
                        Text = "►  تشغيل مع ديسكورد",
                        Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                        ForeColor = Color.White,
                        BackColor = Color.FromArgb(29, 78, 216),
                        FlatStyle = FlatStyle.Flat,
                        Size = new Size(150, 26),
                        Location = new Point(352, 26),
                        Cursor = Cursors.Hand
                    };
                    btnLaunchGame.FlatAppearance.BorderSize = 0;
                    btnLaunchGame.MouseEnter += (s, e) => { btnLaunchGame.BackColor = Color.FromArgb(37, 99, 235); };
                    btnLaunchGame.MouseLeave += (s, e) => { btnLaunchGame.BackColor = Color.FromArgb(29, 78, 216); };
                    btnLaunchGame.Click += (s, e) => LaunchDiscordCore(currentItem);

                    card.Controls.Add(btnDelete);
                    card.Controls.Add(lblName);
                    card.Controls.Add(lblPath);
                    card.Controls.Add(btnLaunchGame);

                    pnlCustomGamesList.Controls.Add(card);
                }
            }

            pnlCustomGamesList.ResumeLayout();
        }

        private void AddNewCustomGame()
        {
            using (OpenFileDialog ofd = new OpenFileDialog
            {
                Title = "اختر ملف تشغيل اللعبة (.exe)",
                Filter = "ملفات تشغيل الألعاب (*.exe)|*.exe|جميع الملفات (*.*)|*.*"
            })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    string path = ofd.FileName;
                    string defaultName = Path.GetFileNameWithoutExtension(path);

                    foreach (var g in customGames)
                    {
                        if (g.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase))
                        {
                            MessageBox.Show("هذه اللعبة مضافة بالفعل في القائمة!", "تنبيه", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }
                    }

                    customGames.Add(new CustomGameItem
                    {
                        Name = defaultName,
                        ExePath = path
                    });

                    SaveCustomGames();
                    RenderCustomGamesList();
                    lblLog.Text = "تمت إضافة اللعبة [" + defaultName + "] بنجاح إلى القائمة المخصصة ✔";
                }
            }
        }

        private void DeleteCustomGame(CustomGameItem item)
        {
            DialogResult dr = MessageBox.Show(
                "هل أنت متأكد من حذف لعبة [" + item.Name + "] من القائمة المخصصة؟",
                "تأكيد الحذف",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            );

            if (dr == DialogResult.Yes)
            {
                customGames.Remove(item);
                SaveCustomGames();
                RenderCustomGamesList();
                lblLog.Text = "تم حذف اللعبة [" + item.Name + "] من القائمة المخصصة.";
            }
        }

        // --- Core Engines & Auto-Tune Logic ---
        private void EnsureBootCleaner()
        {
            try
            {
                using (RegistryKey runKey = Registry.CurrentUser.OpenSubKey(RUN_KEY, true))
                {
                    if (runKey != null)
                    {
                        string bootCmd = "cmd.exe /c reg add \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings\" /v ProxyEnable /t REG_DWORD /d 0 /f >nul 2>&1";
                        runKey.SetValue("DiscordSafeBootCleaner", bootCmd, RegistryValueKind.String);
                    }
                }
            }
            catch { }
        }

        private bool StartEngines(bool forceRestart)
        {
            lock (engineLock)
            {
                try
                {
                    string ciadpi = Path.Combine(baseDir, "ciadpi.exe");
                    string bridge = Path.Combine(baseDir, "http_bridge.exe");

                    if (!File.Exists(ciadpi) || !File.Exists(bridge))
                    {
                        SetLogSafe("خطأ: ملفات المحرك (ciadpi.exe أو http_bridge.exe) مفقودة في مجلد البرنامج!");
                        return false;
                    }

                    bool ciaRunning = IsProcessRunning("ciadpi");
                    bool brdRunning = IsProcessRunning("http_bridge");

                    if (forceRestart || (ciaRunning && !IsOurProcess("ciadpi", ciadpi)) || (brdRunning && !IsOurProcess("http_bridge", bridge)))
                    {
                        KillProcesses("ciadpi");
                        KillProcesses("http_bridge");
                        Thread.Sleep(250);
                        ciaRunning = false;
                        brdRunning = false;
                    }

                    if (!ciaRunning)
                    {
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = ciadpi,
                            Arguments = ENGINE_PROFILES[activeProfileIndex],
                            WorkingDirectory = baseDir,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WindowStyle = ProcessWindowStyle.Hidden
                        };
                        using (Process p = Process.Start(psi)) { }
                    }

                    if (!brdRunning)
                    {
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = bridge,
                            WorkingDirectory = baseDir,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WindowStyle = ProcessWindowStyle.Hidden
                        };
                        using (Process p = Process.Start(psi)) { }
                    }

                    return WaitForPort(1080, 3000) && WaitForPort(8080, 3000);
                }
                catch (Exception ex)
                {
                    SetLogSafe("خطأ في بدء المحرك: " + ex.Message);
                    return false;
                }
            }
        }

        private static bool IsOurProcess(string procName, string expectedExePath)
        {
            try
            {
                string query = "SELECT ExecutablePath FROM Win32_Process WHERE Name = '" + procName + ".exe'";
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        object pathObj = obj["ExecutablePath"];
                        if (pathObj != null)
                        {
                            string runningPath = pathObj.ToString();
                            if (runningPath.Equals(expectedExePath, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private void VerifyOrRetuneEngineAsync(bool forceRetuneAll)
        {
            if (isTuningEngine) return;
            isTuningEngine = true;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    bool currentOk = !forceRetuneAll && TestUpdatesEndpointViaBridge();
                    if (currentOk)
                    {
                        SetLogSafe("المحرك جاهز ويعمل بنجاح بإعداد (" + ENGINE_PROFILE_NAMES[activeProfileIndex] + ") ✔");
                        UpdateStatusSafe();
                        return;
                    }

                    SetLogSafe("جاري اختبار وضبط أفضل إعداد لكسر الحجب على شبكة الإنترنت...");
                    int startIdx = forceRetuneAll ? (activeProfileIndex + 1) % ENGINE_PROFILES.Length : 0;

                    for (int attempt = 0; attempt < ENGINE_PROFILES.Length; attempt++)
                    {
                        int idx = (startIdx + attempt) % ENGINE_PROFILES.Length;
                        activeProfileIndex = idx;
                        if (StartEngines(true))
                        {
                            Thread.Sleep(350);
                            if (TestUpdatesEndpointViaBridge())
                            {
                                SaveActiveProfile();
                                SetLogSafe("تم الضبط التلقائي بنجاح على إعداد (" + ENGINE_PROFILE_NAMES[idx] + ") ✔");
                                UpdateStatusSafe();
                                return;
                            }
                        }
                    }

                    activeProfileIndex = 0;
                    StartEngines(true);
                    SetLogSafe("تنبيه: تعذر الوصول لسيرفر تحديث ديسكورد أثناء الفحص التلقائي. تأكد من اتصالك بالإنترنت.");
                    UpdateStatusSafe();
                }
                finally
                {
                    isTuningEngine = false;
                }
            });
        }

        private bool TrySwitchToNextWorkingProfile()
        {
            for (int attempt = 1; attempt < ENGINE_PROFILES.Length; attempt++)
            {
                int idx = (activeProfileIndex + attempt) % ENGINE_PROFILES.Length;
                activeProfileIndex = idx;
                if (StartEngines(true))
                {
                    Thread.Sleep(300);
                    if (TestUpdatesEndpointViaBridge())
                    {
                        SaveActiveProfile();
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TestUpdatesEndpointViaBridge()
        {
            string code = RunCurlStatus("-s -o NUL -w \"%{http_code}\" --ssl-no-revoke -x http://127.0.0.1:8080 --connect-timeout 5 --max-time 7 \"https://updates.discord.com/distributions/app/manifests/latest?channel=stable&platform=win&arch=x64\"");
            return (code == "200" || code == "304");
        }

        private static void KillProcesses(string procName)
        {
            Process[] procs = Process.GetProcessesByName(procName);
            foreach (Process p in procs)
            {
                try { p.Kill(); } catch { }
                finally { try { p.Dispose(); } catch { } }
            }
        }

        private static bool IsProcessRunning(string name)
        {
            Process[] procs = Process.GetProcessesByName(name);
            bool running = procs.Length > 0;
            foreach (Process p in procs)
            {
                try { p.Dispose(); } catch { }
            }
            return running;
        }

        private static bool WaitForPort(int port, int timeoutMs)
        {
            int elapsed = 0;
            while (elapsed < timeoutMs)
            {
                try
                {
                    using (TcpClient tcp = new TcpClient())
                    {
                        IAsyncResult ar = tcp.BeginConnect("127.0.0.1", port, null, null);
                        if (ar.AsyncWaitHandle.WaitOne(200, false))
                        {
                            tcp.EndConnect(ar);
                            return true;
                        }
                    }
                }
                catch { }
                Thread.Sleep(200);
                elapsed += 200;
            }
            return false;
        }

        private void SetLogSafe(string text)
        {
            try
            {
                if (!this.IsDisposed && this.IsHandleCreated)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (!this.IsDisposed && lblLog != null)
                        {
                            lblLog.Text = text;
                        }
                    }));
                }
            }
            catch { }
        }

        private void UpdateStatusSafe()
        {
            try
            {
                if (!this.IsDisposed && this.IsHandleCreated)
                {
                    this.BeginInvoke((Action)(() => UpdateStatus()));
                }
            }
            catch { }
        }

        private void UpdateStatus()
        {
            try
            {
                int proxyEnable = 0;
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(INTERNET_SETTINGS_KEY))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("ProxyEnable", 0);
                        if (val != null) proxyEnable = Convert.ToInt32(val);
                    }
                }

                bool daemons = IsProcessRunning("ciadpi") && IsProcessRunning("http_bridge");
                string profileTag = ENGINE_PROFILE_NAMES[activeProfileIndex];

                if (isStoppedByUser && !daemons)
                {
                    lblSystemStatus.Text = "[●] متوقف بناءً على طلبك | الاتصال مباشر ونظيف 100% (Proxy = OFF)";
                    lblSystemStatus.ForeColor = Color.FromArgb(160, 160, 185);
                }
                else if (isHandshakeActive || proxyEnable == 1)
                {
                    lblSystemStatus.Text = "[●] مصافحة التحديث قيد العمل (" + profileTag + ") | الألعاب مستثناة...";
                    lblSystemStatus.ForeColor = Color.FromArgb(251, 191, 36);
                }
                else if (proxyEnable == 0 && daemons)
                {
                    lblSystemStatus.Text = "[●] جاهز 100% (" + profileTag + ") | الألعاب مباشرة (0ms Ping) | ديسكورد معزول";
                    lblSystemStatus.ForeColor = Color.FromArgb(52, 211, 153);
                }
                else if (!isStoppedByUser)
                {
                    lblSystemStatus.Text = "[●] جاري إعادة تشغيل محركات كسر الحجب المحلية...";
                    lblSystemStatus.ForeColor = Color.FromArgb(248, 113, 113);
                    StartEngines(false);
                }
            }
            catch { }
        }

        private void CancelHandshakeTimer()
        {
            if (handshakeTimer != null)
            {
                handshakeTimer.Stop();
                handshakeTimer.Dispose();
                handshakeTimer = null;
            }
        }

        private void RestoreCleanProxy()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(INTERNET_SETTINGS_KEY, true))
                {
                    if (key != null)
                    {
                        key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                        key.SetValue("ProxyServer", "", RegistryValueKind.String);
                        key.SetValue("ProxyOverride", "", RegistryValueKind.String);
                        key.DeleteValue("AutoConfigURL", false);
                    }
                }
                RefreshWinINet();
            }
            catch { }
        }

        private static string GetLatestDiscordAppDir(string appDir)
        {
            if (!Directory.Exists(appDir)) return null;
            string[] subDirs = Directory.GetDirectories(appDir, "app-*");
            if (subDirs.Length == 0) return null;

            Array.Sort(subDirs, (a, b) =>
            {
                Version va = ParseAppVersion(Path.GetFileName(a));
                Version vb = ParseAppVersion(Path.GetFileName(b));
                return va.CompareTo(vb);
            });
            return subDirs[subDirs.Length - 1];
        }

        private static Version ParseAppVersion(string folderName)
        {
            try
            {
                if (!string.IsNullOrEmpty(folderName) && folderName.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
                {
                    return new Version(folderName.Substring(4));
                }
            }
            catch { }
            return new Version(0, 0);
        }

        private static bool IsDiscordClientInstalled(string appFolderName, string exeName)
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appDir = Path.Combine(localApp, appFolderName);
            if (!Directory.Exists(appDir)) return false;

            if (File.Exists(Path.Combine(appDir, exeName))) return true;
            if (File.Exists(Path.Combine(appDir, "Update.exe"))) return true;

            string latestDir = GetLatestDiscordAppDir(appDir);
            return !string.IsNullOrEmpty(latestDir) && File.Exists(Path.Combine(latestDir, exeName));
        }

        private static bool HasHealthyProxiedInstance(string exeName, string updaterLogPath, string rendererLogPath)
        {
            try
            {
                string procName = Path.GetFileNameWithoutExtension(exeName);
                if (!IsProcessRunning(procName)) return false;

                bool hasProxyFlag = false;
                string query = "SELECT CommandLine FROM Win32_Process WHERE Name = '" + exeName + "'";
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        object cmdObj = obj["CommandLine"];
                        if (cmdObj != null)
                        {
                            string cmd = cmdObj.ToString();
                            if (cmd.IndexOf("--proxy-server=http://127.0.0.1:8080", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                hasProxyFlag = true;
                                break;
                            }
                        }
                    }
                }

                if (!hasProxyFlag) return false;

                // Ensure the updater isn't currently failing after the last startup
                if (File.Exists(updaterLogPath))
                {
                    string tail = ReadFileTail(updaterLogPath, 8192);
                    int lastInit = tail.LastIndexOf("Logging initialized", StringComparison.Ordinal);
                    string slice = lastInit >= 0 ? tail.Substring(lastInit) : tail;
                    int lastOk = Math.Max(slice.LastIndexOf("Update to latest complete", StringComparison.Ordinal),
                                          slice.LastIndexOf("Already up to date", StringComparison.Ordinal));
                    int lastErr = slice.LastIndexOf("ERROR [updater_client]", StringComparison.Ordinal);
                    if (lastErr > lastOk)
                    {
                        return false;
                    }
                }

                if (File.Exists(rendererLogPath))
                {
                    string rtail = ReadFileTail(rendererLogPath, 8192);
                    int lastSig = rtail.LastIndexOf("splashScreenPreload: signalReady", StringComparison.Ordinal);
                    string rslice = lastSig >= 0 ? rtail.Substring(lastSig) : rtail;
                    if (rslice.IndexOf("update-failure", StringComparison.Ordinal) >= 0 &&
                        rslice.IndexOf("\"status\":\"launching\"", StringComparison.Ordinal) < 0)
                    {
                        return false;
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string ReadFileTail(string path, int maxBytes)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    int count = (int)Math.Min(len, maxBytes);
                    fs.Seek(len - count, SeekOrigin.Begin);
                    byte[] buf = new byte[count];
                    int read = fs.Read(buf, 0, count);
                    return Encoding.UTF8.GetString(buf, 0, read);
                }
            }
            catch
            {
                return "";
            }
        }

        private static long GetFileLengthSafe(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    return new FileInfo(path).Length;
                }
            }
            catch { }
            return 0;
        }

        private static string ReadAppendedText(string path, ref long offset)
        {
            try
            {
                if (!File.Exists(path)) return "";
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    if (len < offset) offset = 0; // File rotated or recreated
                    if (len == offset) return "";
                    int toRead = (int)Math.Min(len - offset, 131072);
                    fs.Seek(offset, SeekOrigin.Begin);
                    byte[] buf = new byte[toRead];
                    int read = fs.Read(buf, 0, toRead);
                    offset += read;
                    return Encoding.UTF8.GetString(buf, 0, read);
                }
            }
            catch
            {
                return "";
            }
        }

        private bool LaunchSingleDiscord(string folder, string exe)
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appDir = Path.Combine(localApp, folder);

            // 1. Prefer root bootstrap exe (updater_bootstrap.exe), which picks newest version from install-state and preserves args
            string rootExe = Path.Combine(appDir, exe);
            if (File.Exists(rootExe))
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = rootExe,
                    Arguments = "--proxy-server=http://127.0.0.1:8080 --multi-instance",
                    WorkingDirectory = appDir,
                    UseShellExecute = true
                };
                using (Process p = Process.Start(psi)) { }
                return true;
            }

            // 2. Fallback to Squirrel Update.exe
            string updateExe = Path.Combine(appDir, "Update.exe");
            if (File.Exists(updateExe))
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = updateExe,
                    Arguments = "--processStart " + exe + " --process-start-args=\"--proxy-server=http://127.0.0.1:8080 --multi-instance\"",
                    WorkingDirectory = appDir,
                    UseShellExecute = true
                };
                using (Process p = Process.Start(psi)) { }
                return true;
            }

            // 3. Fallback directly to latest app-* directory
            string latestDir = GetLatestDiscordAppDir(appDir);
            if (!string.IsNullOrEmpty(latestDir))
            {
                string directExe = Path.Combine(latestDir, exe);
                if (File.Exists(directExe))
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = directExe,
                        Arguments = "--proxy-server=http://127.0.0.1:8080 --multi-instance",
                        WorkingDirectory = latestDir,
                        UseShellExecute = true
                    };
                    using (Process p = Process.Start(psi)) { }
                    return true;
                }
            }
            return false;
        }

        private ClientMonitorState BuildMonitorState(string label, string appFolderName, string exeName, string roamingSubFolder, string updaterLogFile)
        {
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string logsDir = Path.Combine(Path.Combine(roaming, roamingSubFolder), "logs");
            string updaterLog = Path.Combine(logsDir, updaterLogFile);
            string rendererLog = Path.Combine(logsDir, "renderer_js.log");

            return new ClientMonitorState
            {
                Label = label,
                AppFolderName = appFolderName,
                ExeName = exeName,
                ProcessName = Path.GetFileNameWithoutExtension(exeName),
                UpdaterLogPath = updaterLog,
                RendererLogPath = rendererLog,
                UpdaterOffset = GetFileLengthSafe(updaterLog),
                RendererOffset = GetFileLengthSafe(rendererLog)
            };
        }

        private static void UpdateClientMonitorFromLogs(ClientMonitorState m, int elapsedSec)
        {
            if (m.AlreadyHealthy) return;

            string uChunk = ReadAppendedText(m.UpdaterLogPath, ref m.UpdaterOffset);
            if (!string.IsNullOrEmpty(uChunk))
            {
                if (uChunk.IndexOf("Downloading ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    uChunk.IndexOf("Installing ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    uChunk.IndexOf("Finishing pending installation", StringComparison.Ordinal) >= 0)
                {
                    m.Downloading = true;
                }

                if (uChunk.IndexOf("Update to latest complete", StringComparison.Ordinal) >= 0 ||
                    uChunk.IndexOf("Already up to date", StringComparison.Ordinal) >= 0)
                {
                    m.UpdaterComplete = true;
                    m.HasError = false;
                }

                int errIdx = uChunk.LastIndexOf("ERROR [updater_client]", StringComparison.Ordinal);
                if (errIdx >= 0)
                {
                    int okIdx = uChunk.LastIndexOf("Update to latest complete", StringComparison.Ordinal);
                    if (errIdx > okIdx)
                    {
                        m.HasError = true;
                        m.UpdaterComplete = false;
                        m.LastErrorSnippet = ExtractErrorReason(uChunk.Substring(errIdx));
                    }
                }
            }

            string rChunk = ReadAppendedText(m.RendererLogPath, ref m.RendererOffset);
            if (!string.IsNullOrEmpty(rChunk))
            {
                if (rChunk.IndexOf("\"status\":\"downloading-updates\"", StringComparison.Ordinal) >= 0 ||
                    rChunk.IndexOf("\"status\":\"installing-updates\"", StringComparison.Ordinal) >= 0)
                {
                    m.Downloading = true;
                }

                if (rChunk.IndexOf("update-failure", StringComparison.Ordinal) >= 0)
                {
                    m.HasError = true;
                    m.LastErrorSnippet = "update-failure";
                }

                if (rChunk.IndexOf("\"status\":\"launching\"", StringComparison.Ordinal) >= 0 ||
                    rChunk.IndexOf("FAST CONNECT", StringComparison.Ordinal) >= 0 ||
                    rChunk.IndexOf("READY_SUPPLEMENTAL", StringComparison.Ordinal) >= 0 ||
                    rChunk.IndexOf("SESSION_ESTABLISHED", StringComparison.Ordinal) >= 0)
                {
                    m.RendererReady = true;
                    m.HasError = false;
                    if (m.ReadyTick == 0) m.ReadyTick = elapsedSec;
                }
            }
        }

        private static string ExtractErrorReason(string snippet)
        {
            if (snippet.IndexOf("10054", StringComparison.Ordinal) >= 0 || snippet.IndexOf("ConnectionReset", StringComparison.Ordinal) >= 0)
                return "انقطاع الاتصال بالسيرفر (10054)";
            if (snippet.IndexOf("10061", StringComparison.Ordinal) >= 0 || snippet.IndexOf("ConnectionRefused", StringComparison.Ordinal) >= 0)
                return "رفض الاتصال بالمحرك المحلي (10061)";
            if (snippet.IndexOf("UnexpectedEof", StringComparison.Ordinal) >= 0)
                return "فشل مصافحة TLS";
            return "تعذر الاتصال بسيرفر التحديث";
        }

        private void LaunchDiscordCore(CustomGameItem gameToLaunch)
        {
            string target = "discord";
            if (rbDiscordBoth != null && rbDiscordBoth.Checked) target = "both";
            else if (rbDiscordPTB != null && rbDiscordPTB.Checked) target = "ptb";
            LaunchDiscordCore(target, gameToLaunch, null, false);
        }

        private void RepairAndRelaunch()
        {
            string target = "discord";
            if (rbDiscordBoth != null && rbDiscordBoth.Checked) target = "both";
            else if (rbDiscordPTB != null && rbDiscordPTB.Checked) target = "ptb";

            CancelHandshakeTimer();
            RestoreCleanProxy();
            isHandshakeActive = false;
            SetButtonsEnabled(false);
            lblLog.Text = "جاري إغلاق النسخ العالقة وإعادة ضبط محرك كسر الحجب...";

            ThreadPool.QueueUserWorkItem(_ =>
            {
                KillProcesses("Discord");
                KillProcesses("DiscordPTB");
                KillProcesses("Update");
                Thread.Sleep(400);

                // Force test & find the best working ciadpi profile right now
                if (!TestUpdatesEndpointViaBridge())
                {
                    TrySwitchToNextWorkingProfile();
                }

                try
                {
                    if (!this.IsDisposed && this.IsHandleCreated)
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            if (this.IsDisposed) return;
                            LaunchDiscordCore(target, null, null, true);
                        }));
                    }
                }
                catch { }
            });
        }

        private void LaunchDiscordCore(string targetClient, CustomGameItem gameToLaunch, Action<bool> onPostHandshake, bool forceRestartExisting)
        {
            try
            {
                isStoppedByUser = false;
                if (!StartEngines(false))
                {
                    lblLog.Text = "تعذر تشغيل محرك كسر الحجب المحلي (1080/8080). تأكد من وجود ciadpi.exe و http_bridge.exe.";
                    return;
                }

                if (string.IsNullOrEmpty(targetClient))
                {
                    if (rbDiscordBoth != null && rbDiscordBoth.Checked) targetClient = "both";
                    else if (rbDiscordPTB != null && rbDiscordPTB.Checked) targetClient = "ptb";
                    else targetClient = "discord";
                }

                bool isBoth = targetClient.Equals("both", StringComparison.OrdinalIgnoreCase);
                bool isPTB = targetClient.Equals("ptb", StringComparison.OrdinalIgnoreCase);
                string appTitle = isBoth ? "ديسكورد الرسمي و PTB معاً" : (isPTB ? "Discord PTB" : "ديسكورد الرسمي");

                if (gameToLaunch != null && !File.Exists(gameToLaunch.ExePath))
                {
                    MessageBox.Show("ملف اللعبة غير موجود في المسار المحدد:\n" + gameToLaunch.ExePath, "ملف غير موجود", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                bool stableInstalled = (!isPTB) && IsDiscordClientInstalled("Discord", "Discord.exe");
                bool ptbInstalled = (isBoth || isPTB) && IsDiscordClientInstalled("DiscordPTB", "DiscordPTB.exe");

                if ((!isPTB && !isBoth && !stableInstalled) || (isPTB && !ptbInstalled) || (isBoth && !stableInstalled && !ptbInstalled))
                {
                    lblLog.Text = "لم يتم العثور على " + appTitle + " مثبتاً على جهازك.";
                    MessageBox.Show("لم يتم العثور على " + appTitle + " في مجلد AppData\\Local.", "تنبيه", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                SetButtonsEnabled(false);

                List<ClientMonitorState> monitors = new List<ClientMonitorState>();
                if (!isPTB && stableInstalled)
                {
                    monitors.Add(BuildMonitorState("Discord Stable", "Discord", "Discord.exe", "discord", "Discord_updater_rCURRENT.log"));
                }
                if ((isBoth || isPTB) && ptbInstalled)
                {
                    monitors.Add(BuildMonitorState("Discord PTB", "DiscordPTB", "DiscordPTB.exe", "discordptb", "DiscordPTB_updater_rCURRENT.log"));
                }

                // Kill any unproxied or stuck instances of the targeted clients before starting
                bool killedAny = false;
                foreach (ClientMonitorState m in monitors)
                {
                    if (!forceRestartExisting && HasHealthyProxiedInstance(m.ExeName, m.UpdaterLogPath, m.RendererLogPath))
                    {
                        m.AlreadyHealthy = true;
                        m.UpdaterComplete = true;
                        m.RendererReady = true;
                    }
                    else
                    {
                        if (IsProcessRunning(m.ProcessName))
                        {
                            KillProcesses(m.ProcessName);
                            killedAny = true;
                        }
                    }
                }
                if (killedAny)
                {
                    KillProcesses("Update");
                    Thread.Sleep(450);
                    // Re-snapshot offsets after cleanup
                    foreach (ClientMonitorState m in monitors)
                    {
                        if (!m.AlreadyHealthy)
                        {
                            m.UpdaterOffset = GetFileLengthSafe(m.UpdaterLogPath);
                            m.RendererOffset = GetFileLengthSafe(m.RendererLogPath);
                        }
                    }
                }

                bool needAnyLaunch = false;
                foreach (ClientMonitorState m in monitors)
                {
                    if (!m.AlreadyHealthy) needAnyLaunch = true;
                }

                if (!needAnyLaunch)
                {
                    RestoreCleanProxy();
                    isHandshakeActive = false;
                    UpdateStatus();
                    RunPostHandshakeActions(appTitle, gameToLaunch, onPostHandshake, true, "ديسكورد يعمل بالفعل وبحالة سليمة!");
                    return;
                }

                lblLog.Text = "جاري تشغيل " + appTitle + " ومراقبة فحص التحديثات فعلياً...";

                // Enable temporary proxy with game exclusions during Discord updater handshake
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(INTERNET_SETTINGS_KEY, true))
                {
                    if (key != null)
                    {
                        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
                        key.SetValue("ProxyServer", "127.0.0.1:8080", RegistryValueKind.String);
                        key.SetValue("ProxyOverride", PROXY_OVERRIDE_LIST, RegistryValueKind.String);
                    }
                }
                RefreshWinINet();
                isHandshakeActive = true;
                UpdateStatus();

                // Launch targets cleanly (stagger second client if launching both)
                for (int i = 0; i < monitors.Count; i++)
                {
                    ClientMonitorState m = monitors[i];
                    if (m.AlreadyHealthy) continue;

                    if (i == 0 || !isBoth)
                    {
                        m.LaunchRequested = LaunchSingleDiscord(m.AppFolderName, m.ExeName);
                    }
                    else
                    {
                        ClientMonitorState delayed = m;
                        ThreadPool.QueueUserWorkItem(_ =>
                        {
                            try
                            {
                                Thread.Sleep(1200);
                                LaunchSingleDiscord(delayed.AppFolderName, delayed.ExeName);
                                delayed.LaunchRequested = true;
                            }
                            catch { }
                        });
                    }
                }

                // Real log-driven monitor (replaces blind 8.5s timer)
                CancelHandshakeTimer();
                int elapsed = 0;
                bool triedAutoSwitch = false;
                bool errorRetuneInProgress = false;

                handshakeTimer = new System.Windows.Forms.Timer();
                handshakeTimer.Interval = 1000;
                handshakeTimer.Tick += (s, ev) =>
                {
                    elapsed++;

                    bool allReady = true;
                    bool anyDownloading = false;
                    bool anyError = false;
                    string errorDetail = "";

                    foreach (ClientMonitorState m in monitors)
                    {
                        UpdateClientMonitorFromLogs(m, elapsed);

                        bool procUp = IsProcessRunning(m.ProcessName);
                        bool thisReady = m.AlreadyHealthy ||
                                         (procUp && m.RendererReady && elapsed >= (m.ReadyTick + 3)) ||
                                         (procUp && m.UpdaterComplete && !m.Downloading && elapsed >= 12);

                        if (!thisReady) allReady = false;
                        if (m.Downloading && !m.RendererReady) anyDownloading = true;
                        if (m.HasError)
                        {
                            anyError = true;
                            errorDetail = m.Label + ": " + m.LastErrorSnippet;
                        }
                    }

                    // If updater hit an error early, attempt automatic ciadpi profile switch once
                    if (anyError && !triedAutoSwitch && !errorRetuneInProgress && elapsed >= 4)
                    {
                        triedAutoSwitch = true;
                        errorRetuneInProgress = true;
                        lblLog.Text = "رُصد خطأ تحديث (" + errorDetail + ") — جاري تجربة إعداد محرك بديل تلقائياً...";
                        ThreadPool.QueueUserWorkItem(_ =>
                        {
                            TrySwitchToNextWorkingProfile();
                            errorRetuneInProgress = false;
                        });
                        return;
                    }

                    int effectiveTimeout = anyDownloading ? 150 : 45;
                    bool timedOut = (elapsed >= effectiveTimeout);

                    if (!allReady && !timedOut)
                    {
                        if (anyError)
                        {
                            lblLog.Text = "تنبيه مؤقت: " + errorDetail + " | جاري متابعة المحاولة (" + elapsed + "ث)...";
                        }
                        else if (anyDownloading)
                        {
                            lblLog.Text = "جاري تحميل وتثبيت تحديث " + appTitle + " (البروكسي نشط للأمان - " + elapsed + "ث)...";
                        }
                        else
                        {
                            lblLog.Text = "جاري التحقق من تحديثات " + appTitle + " ومصافحة السيرفر (" + elapsed + "ث)...";
                        }
                        return;
                    }

                    CancelHandshakeTimer();
                    RestoreCleanProxy();
                    isHandshakeActive = false;
                    UpdateStatus();

                    bool verifiedSuccess = allReady && !anyError;
                    string summaryNote = verifiedSuccess
                        ? null
                        : ("تعذر تأكيد فتح " + appTitle + (string.IsNullOrEmpty(errorDetail) ? " خلال المهلة" : " (" + errorDetail + ")") + ". اضغط [إصلاح العالق].");

                    RunPostHandshakeActions(appTitle, gameToLaunch, onPostHandshake, verifiedSuccess, summaryNote);
                };
                handshakeTimer.Start();
            }
            catch (Exception ex)
            {
                RestoreCleanProxy();
                isHandshakeActive = false;
                SetButtonsEnabled(true);
                lblLog.Text = "خطأ: " + ex.Message;
            }
        }

        private void RunPostHandshakeActions(string appTitle, CustomGameItem gameToLaunch, Action<bool> onPostHandshake, bool verifiedSuccess, string overrideMessage)
        {
            bool showToast = chkToast.Checked;
            bool boostPriority = chkPriorityBoost.Checked;

            if (gameToLaunch != null && File.Exists(gameToLaunch.ExePath))
            {
                try
                {
                    ProcessStartInfo gamePsi = new ProcessStartInfo(gameToLaunch.ExePath)
                    {
                        WorkingDirectory = Path.GetDirectoryName(gameToLaunch.ExePath),
                        UseShellExecute = true
                    };
                    using (Process gp = Process.Start(gamePsi)) { }

                    if (boostPriority)
                    {
                        OptimizeProcessPriority(Path.GetFileNameWithoutExtension(gameToLaunch.ExePath));
                    }
                }
                catch (Exception ex)
                {
                    lblLog.Text = "تعذر تشغيل اللعبة: " + ex.Message;
                }
            }

            if (onPostHandshake != null)
            {
                onPostHandshake(verifiedSuccess);
            }
            else if (verifiedSuccess)
            {
                if (showToast)
                {
                    string title = (gameToLaunch == null) ? (appTitle + " 🎧") : (appTitle + " + " + gameToLaunch.Name + " 🎮");
                    string msg = !string.IsNullOrEmpty(overrideMessage)
                        ? overrideMessage
                        : ((gameToLaunch == null)
                            ? ("تم تشغيل " + appTitle + " واجتياز التحديث بنجاح! الألعاب مباشرة 100%.")
                            : ("تم إطلاق " + appTitle + " و " + gameToLaunch.Name + " بنجاح!"));
                    trayIcon.ShowBalloonTip(4000, title, msg, ToolTipIcon.Info);
                }

                lblLog.Text = !string.IsNullOrEmpty(overrideMessage)
                    ? overrideMessage
                    : ((gameToLaunch == null)
                        ? ("تم فتح " + appTitle + " واجتياز التحديث بنجاح! النظام مباشر 100%.")
                        : ("تم إطلاق " + appTitle + " و " + gameToLaunch.Name + " بنجاح!"));
            }
            else
            {
                if (showToast)
                {
                    trayIcon.ShowBalloonTip(5000, "تنبيه تحديث ديسكورد", overrideMessage, ToolTipIcon.Warning);
                }
                lblLog.Text = overrideMessage;
            }

            SetButtonsEnabled(true);

            if (verifiedSuccess && chkMinimizeToTray.Checked)
            {
                this.Hide();
            }
        }

        private static string FindRiotClientPath()
        {
            try
            {
                string installsJson = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    @"Riot Games\RiotClientInstalls.json");
                if (File.Exists(installsJson))
                {
                    string content = File.ReadAllText(installsJson);
                    Match m = Regex.Match(content, "\"rc_live\"\\s*:\\s*\"([^\"]+)\"");
                    if (!m.Success) m = Regex.Match(content, "\"rc_default\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success)
                    {
                        string path = m.Groups[1].Value.Replace("\\\\", "\\").Replace("/", "\\");
                        if (File.Exists(path)) return path;
                    }
                }
            }
            catch { }

            string[] drives = new string[] { "M", "C", "D", "E", "F", "G" };
            foreach (string d in drives)
            {
                string candidate = d + @":\Games\Riot Games\Riot Games\Riot Client\RiotClientServices.exe";
                if (File.Exists(candidate)) return candidate;
                candidate = d + @":\Riot Games\Riot Client\RiotClientServices.exe";
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        private void LaunchValorantDuo()
        {
            string riotPath = FindRiotClientPath();

            string client = "discord";
            if (rbDiscordBoth != null && rbDiscordBoth.Checked) client = "both";
            else if (rbDiscordPTB != null && rbDiscordPTB.Checked) client = "ptb";

            string appName = (client == "both") ? "ديسكورد الرسمي و PTB" : ((client == "ptb") ? "Discord PTB" : "ديسكورد الرسمي");

            LaunchDiscordCore(client, null, (discordVerified) =>
            {
                try
                {
                    if (riotPath != null)
                    {
                        using (Process p = Process.Start(riotPath, "--launch-product=valorant --launch-patchline=live")) { }
                    }
                    else
                    {
                        ProcessStartInfo psi = new ProcessStartInfo("riotclient://launch-product=valorant/live")
                        {
                            UseShellExecute = true
                        };
                        using (Process p = Process.Start(psi)) { }
                    }

                    if (chkPriorityBoost.Checked)
                    {
                        OptimizeProcessPriority("VALORANT-Win64-Shipping");
                    }

                    if (chkToast.Checked)
                    {
                        string tTitle = discordVerified ? (appName + " + VALORANT 🎮") : ("VALORANT 🎮 (تحذير ديسكورد)");
                        string tMsg = discordVerified
                            ? ("تم إطلاق " + appName + " وفالورانت معاً بنجاح! بنق 0ms وأولوية للأداء.")
                            : ("تم تشغيل فالورانت، لكن تحديث " + appName + " لم يكتمل بعد.");
                        trayIcon.ShowBalloonTip(4000, tTitle, tMsg, discordVerified ? ToolTipIcon.Info : ToolTipIcon.Warning);
                    }

                    lblLog.Text = discordVerified
                        ? ("تم إطلاق " + appName + " و VALORANT بنجاح! اتصال مباشر 100%.")
                        : ("تم تشغيل VALORANT، لكن تعذر تأكيد تحديث " + appName + ". اضغط [إصلاح العالق].");
                }
                catch (Exception ex)
                {
                    lblLog.Text = "تم فتح ديسكورد، لكن تعذر تشغيل VALORANT: " + ex.Message;
                }
            }, false);
        }

        private void OptimizeProcessPriority(string procName)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (Process dp in Process.GetProcessesByName("Discord"))
                {
                    try { dp.PriorityClass = ProcessPriorityClass.Normal; } catch { }
                    finally { try { dp.Dispose(); } catch { } }
                }
                foreach (Process dp in Process.GetProcessesByName("DiscordPTB"))
                {
                    try { dp.PriorityClass = ProcessPriorityClass.Normal; } catch { }
                    finally { try { dp.Dispose(); } catch { } }
                }

                for (int i = 0; i < 35; i++)
                {
                    Thread.Sleep(1000);
                    Process[] procs = Process.GetProcessesByName(procName);
                    if (procs.Length > 0)
                    {
                        foreach (Process gp in procs)
                        {
                            try { gp.PriorityClass = ProcessPriorityClass.High; } catch { }
                            finally { try { gp.Dispose(); } catch { } }
                        }
                        break;
                    }
                }
            });
        }

        private static string RunCurlStatus(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("curl.exe", args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true
                };
                using (Process p = Process.Start(psi))
                {
                    string res = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(8000);
                    return string.IsNullOrEmpty(res) ? "000" : res;
                }
            }
            catch
            {
                return "ERR";
            }
        }

        private void CheckConnection()
        {
            lblLog.Text = "جاري فحص سيرفر التحديثات + ديسكورد + PythonAnywhere + Steam مباشرة...";
            btnCheck.Enabled = false;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string updCode = RunCurlStatus("-s -o NUL -w \"%{http_code}\" --ssl-no-revoke -x http://127.0.0.1:8080 --connect-timeout 5 --max-time 7 \"https://updates.discord.com/distributions/app/manifests/latest?channel=stable&platform=win&arch=x64\"");
                string pyCode = RunCurlStatus("-s -o NUL -w \"%{http_code}\" --ssl-no-revoke -x http://127.0.0.1:8080 --connect-timeout 5 --max-time 7 https://www.pythonanywhere.com");
                string steamCode = RunCurlStatus("-s -o NUL -w \"%{http_code}\" --connect-timeout 4 --max-time 6 https://store.steampowered.com");

                bool updOk = (updCode == "200" || updCode == "304");
                bool pyOk = (pyCode == "200" || pyCode == "301" || pyCode == "302");
                bool steamOk = (steamCode == "200" || steamCode == "301" || steamCode == "302");

                try
                {
                    if (!this.IsDisposed && this.IsHandleCreated)
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            if (this.IsDisposed) return;
                            lblLog.Text = string.Format("تحديث ديسكورد: {0} | PythonAnywhere: {1} | Steam مباشر: {2}",
                                updOk ? ("ممتاز " + updCode) : ("فشل " + updCode),
                                pyOk ? ("مفتوح " + pyCode) : ("فشل " + pyCode),
                                steamOk ? ("مباشر " + steamCode) : ("فشل " + steamCode));
                            btnCheck.Enabled = true;
                        }));
                    }
                }
                catch { }
            });
        }

        private void StopAndRestore()
        {
            try
            {
                isStoppedByUser = true;
                CancelHandshakeTimer();
                isHandshakeActive = false;
                RestoreCleanProxy();

                KillProcesses("ciadpi");
                KillProcesses("http_bridge");

                SetButtonsEnabled(true);
                lblLog.Text = "تم إيقاف الأداة وإعادة النظام للوضع الافتراضي النظيف 100%.";
                UpdateStatus();
            }
            catch (Exception ex)
            {
                lblLog.Text = "حدث خطأ: " + ex.Message;
            }
        }

        private void SetButtonsEnabled(bool enabled)
        {
            if (btnBothDiscords != null) btnBothDiscords.Enabled = enabled;
            if (btnDiscordOnly != null) btnDiscordOnly.Enabled = enabled;
            if (btnDiscordPTB != null) btnDiscordPTB.Enabled = enabled;
            if (btnValorant != null) btnValorant.Enabled = enabled;
            if (btnAddCustomGame != null) btnAddCustomGame.Enabled = enabled;
            if (btnRepair != null) btnRepair.Enabled = enabled;
        }

        private void RestoreFromTray()
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
            this.BringToFront();
        }

        private void RefreshWinINet()
        {
            try
            {
                InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
            }
            catch { }
        }

        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
