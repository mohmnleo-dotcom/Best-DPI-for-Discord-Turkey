using System;
using System.IO;
using System.Net.Sockets;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading;
using System.Text;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DiscordSafeGUI
{
    public class MainForm : Form
    {
        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        private const string APP_VERSION = "v1.1";
        private const string INTERNET_SETTINGS_KEY = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        private const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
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

        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private Label lblDirectVal;
        private Label lblEngineVal;
        private Label lblLog;
        private Button btnLaunch;
        private Button btnCheck;
        private Button btnStop;
        private CheckBox chkAutostart;
        private CheckBox chkMinimize;
        private System.Windows.Forms.Timer statusTimer;
        private System.Windows.Forms.Timer handshakeTimer;

        private string baseDir;
        private int activeProfileIndex = 0;
        private bool isStoppedByUser = false;
        private bool isHandshakeActive = false;
        private readonly object engineLock = new object();

        public MainForm(bool startMinimized)
        {
            baseDir = AppDomain.CurrentDomain.BaseDirectory;
            InitializeComponent();
            EnsureBootCleaner();
            RestoreCleanProxy();
            StartEngines(true);
            UpdateStatus();
            VerifyEngineAsync();

            statusTimer = new System.Windows.Forms.Timer();
            statusTimer.Interval = 3000;
            statusTimer.Tick += (s, e) => UpdateStatus();
            statusTimer.Start();

            if (startMinimized)
            {
                this.WindowState = FormWindowState.Minimized;
                this.ShowInTaskbar = false;
                this.Hide();
            }
        }

        private void InitializeComponent()
        {
            this.Text = "Discord Safe Bypass - الإصدار الفاخر " + APP_VERSION;
            this.ClientSize = new Size(490, 520);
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

            // Header
            Panel pnlHeader = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(490, 82),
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
                Size = new Size(52, 52),
                Location = new Point(14, 15),
                SizeMode = PictureBoxSizeMode.Zoom
            };
            if (File.Exists(pngPath))
            {
                try
                {
                    byte[] imgBytes = File.ReadAllBytes(pngPath);
                    using (MemoryStream ms = new MemoryStream(imgBytes)) { picLogo.Image = Image.FromStream(ms); }
                }
                catch { }
            }

            Label lblHeaderTitle = new Label
            {
                Text = "Discord Safe Bypass (Luxury Edition " + APP_VERSION + ")",
                Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(76, 16),
                AutoSize = true
            };
            Label lblHeaderSub = new Label
            {
                Text = "نظام العزل الحصري: ديسكورد فقط مفكوك الحجب + كل ألعاب العالم DIRECT 100%",
                Font = new Font("Segoe UI", 8.2f, FontStyle.Regular),
                ForeColor = Color.FromArgb(196, 181, 253),
                Location = new Point(76, 44),
                AutoSize = true
            };
            pnlHeader.Controls.Add(picLogo);
            pnlHeader.Controls.Add(lblHeaderTitle);
            pnlHeader.Controls.Add(lblHeaderSub);
            this.Controls.Add(pnlHeader);

            int y = 98;
            lblDirectVal = AddCard("اتصال الألعاب والمتصفحات (Direct Connection)", "[●] مباشر ونظيف 100% (Proxy: OFF) - ألعابك وكروم معزولة تماماً", Color.FromArgb(52, 211, 153), y);
            y += 66;
            lblEngineVal = AddCard("مسار ديسكورد المستقل (Discord Bypass Engine)", "[●] محرك فك الحجب نشط محلياً على المنفذين (1080 و 8080)", Color.FromArgb(196, 181, 253), y);
            y += 66;
            AddCard("أمان مكافحة الغش (Riot Vanguard & Ricochet)", "[●] آمن تماماً (Zero Kernel Drivers) - متوافق مع Vanguard و Ricochet", Color.FromArgb(52, 211, 153), y);
            y += 72;

            btnLaunch = new Button
            {
                Text = "►  تشغيل / فتح ديسكورد (Launch Discord)",
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(109, 40, 217),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(450, 44),
                Location = new Point(20, y),
                Cursor = Cursors.Hand
            };
            btnLaunch.FlatAppearance.BorderSize = 0;
            btnLaunch.Click += (s, e) => LaunchDiscord();
            this.Controls.Add(btnLaunch);
            y += 54;

            btnCheck = new Button
            {
                Text = "فحص الاتصال المباشر",
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(30, 30, 42),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(218, 36),
                Location = new Point(20, y),
                Cursor = Cursors.Hand
            };
            btnCheck.FlatAppearance.BorderColor = Color.FromArgb(60, 60, 85);
            btnCheck.Click += (s, e) => CheckConnection();
            this.Controls.Add(btnCheck);

            btnStop = new Button
            {
                Text = "إيقاف واستعادة الوضع النظيف",
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = Color.FromArgb(254, 202, 202),
                BackColor = Color.FromArgb(65, 20, 25),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(218, 36),
                Location = new Point(252, y),
                Cursor = Cursors.Hand
            };
            btnStop.FlatAppearance.BorderColor = Color.FromArgb(115, 30, 40);
            btnStop.Click += (s, e) => StopAndRestore();
            this.Controls.Add(btnStop);
            y += 48;

            chkAutostart = new CheckBox
            {
                Text = "التشغيل التلقائي مع إقلاع الويندوز (Autostart with Windows)",
                Checked = IsAutostartEnabled(),
                ForeColor = Color.FromArgb(215, 215, 235),
                Location = new Point(22, y),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
            chkAutostart.CheckedChanged += (s, e) => ToggleAutostart(chkAutostart.Checked);
            this.Controls.Add(chkAutostart);
            y += 26;

            chkMinimize = new CheckBox
            {
                Text = "التصغير إلى جانب الساعة في شريط المهام (Minimize to Tray)",
                Checked = true,
                ForeColor = Color.FromArgb(215, 215, 235),
                Location = new Point(22, y),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
            this.Controls.Add(chkMinimize);
            y += 30;

            lblLog = new Label
            {
                Text = "الأداة جاهزة، محرك كسر الحجب يعمل محلياً في طبقة المستخدم.",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(165, 165, 195),
                Location = new Point(20, y),
                Size = new Size(450, 36),
                TextAlign = ContentAlignment.TopRight
            };
            this.Controls.Add(lblLog);

            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("فتح النافذة", null, (s, e) => RestoreFromTray());
            trayMenu.Items.Add("تشغيل ديسكورد (Launch Discord)", null, (s, e) => LaunchDiscord());
            trayMenu.Items.Add("-");
            trayMenu.Items.Add("إيقاف وخروج", null, (s, e) => { StopAndRestore(); Application.Exit(); });

            trayIcon = new NotifyIcon { Text = "Discord Safe Bypass " + APP_VERSION, ContextMenuStrip = trayMenu, Visible = true };
            if (File.Exists(iconPath)) { try { trayIcon.Icon = new Icon(iconPath); } catch { } }
            trayIcon.DoubleClick += (s, e) => RestoreFromTray();

            this.Resize += (s, e) =>
            {
                if (this.WindowState == FormWindowState.Minimized && chkMinimize.Checked) { this.Hide(); }
            };

            this.FormClosing += (s, e) =>
            {
                CancelHandshakeTimer();
                if (isHandshakeActive) { RestoreCleanProxy(); isHandshakeActive = false; }
                if (statusTimer != null) { statusTimer.Stop(); statusTimer.Dispose(); }
                if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); }
            };
        }

        private Label AddCard(string title, string initialVal, Color valColor, int y)
        {
            Panel p = new Panel { Location = new Point(20, y), Size = new Size(450, 56), BackColor = Color.FromArgb(22, 21, 32) };
            p.Paint += (s, e) => { using (Pen pen = new Pen(Color.FromArgb(48, 42, 70), 1)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
            Label l1 = new Label { Text = title, Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = Color.White, Location = new Point(12, 7), AutoSize = true };
            Label l2 = new Label { Text = initialVal, Font = new Font("Segoe UI", 8.5f, FontStyle.Regular), ForeColor = valColor, Location = new Point(12, 29), AutoSize = true };
            p.Controls.Add(l1);
            p.Controls.Add(l2);
            this.Controls.Add(p);
            return l2;
        }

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

        private bool IsAutostartEnabled()
        {
            try
            {
                using (RegistryKey runKey = Registry.CurrentUser.OpenSubKey(RUN_KEY))
                {
                    return runKey != null && runKey.GetValue("DiscordSafeBypassGUI") != null;
                }
            }
            catch { return false; }
        }

        private void ToggleAutostart(bool enable)
        {
            try
            {
                using (RegistryKey runKey = Registry.CurrentUser.OpenSubKey(RUN_KEY, true))
                {
                    if (runKey != null)
                    {
                        if (enable) runKey.SetValue("DiscordSafeBypassGUI", "\"" + Application.ExecutablePath + "\" -minimized", RegistryValueKind.String);
                        else runKey.DeleteValue("DiscordSafeBypassGUI", false);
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
                    if (!File.Exists(ciadpi) || !File.Exists(bridge)) return false;

                    if (forceRestart)
                    {
                        KillProcesses("ciadpi");
                        KillProcesses("http_bridge");
                        Thread.Sleep(250);
                    }

                    if (!IsProcessRunning("ciadpi"))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo { FileName = ciadpi, Arguments = ENGINE_PROFILES[activeProfileIndex], WorkingDirectory = baseDir, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                        using (Process p = Process.Start(psi)) { }
                    }
                    if (!IsProcessRunning("http_bridge"))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo { FileName = bridge, WorkingDirectory = baseDir, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                        using (Process p = Process.Start(psi)) { }
                    }
                    return WaitForPort(1080, 3000) && WaitForPort(8080, 3000);
                }
                catch { return false; }
            }
        }

        private void VerifyEngineAsync()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                for (int i = 0; i < ENGINE_PROFILES.Length; i++)
                {
                    activeProfileIndex = i;
                    if (i > 0) { StartEngines(true); Thread.Sleep(300); }
                    string code = RunCurlStatus("-s -o NUL -w \"%{http_code}\" --ssl-no-revoke -x http://127.0.0.1:8080 --connect-timeout 5 --max-time 7 \"https://updates.discord.com/distributions/app/manifests/latest?channel=stable&platform=win&arch=x64\"");
                    if (code == "200" || code == "304")
                    {
                        SetLogSafe("تم التحقق من محرك كسر الحجب (" + ENGINE_PROFILE_NAMES[i] + ") ✔");
                        return;
                    }
                }
                activeProfileIndex = 0;
                StartEngines(true);
            });
        }

        private void UpdateStatus()
        {
            try
            {
                int proxyEnable = 0;
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(INTERNET_SETTINGS_KEY))
                {
                    if (key != null) proxyEnable = Convert.ToInt32(key.GetValue("ProxyEnable", 0));
                }
                bool daemons = IsProcessRunning("ciadpi") && IsProcessRunning("http_bridge");

                if (proxyEnable == 0)
                {
                    lblDirectVal.Text = "[●] مباشر ونظيف 100% (Proxy: OFF) - ألعابك وكروم معزولة تماماً";
                    lblDirectVal.ForeColor = Color.FromArgb(52, 211, 153);
                }
                else
                {
                    lblDirectVal.Text = "[●] مصافحة التحديث المؤقتة قيد العمل (الألعاب مستثناة)...";
                    lblDirectVal.ForeColor = Color.FromArgb(251, 191, 36);
                }

                if (daemons)
                {
                    lblEngineVal.Text = "[●] محرك فك الحجب نشط (" + ENGINE_PROFILE_NAMES[activeProfileIndex] + ") على (1080 و 8080)";
                    lblEngineVal.ForeColor = Color.FromArgb(196, 181, 253);
                }
                else if (!isStoppedByUser)
                {
                    lblEngineVal.Text = "[●] جاري إعادة تشغيل محرك كسر الحجب...";
                    lblEngineVal.ForeColor = Color.FromArgb(248, 113, 113);
                    StartEngines(false);
                }
                else
                {
                    lblEngineVal.Text = "[●] متوقف بناءً على طلبك";
                    lblEngineVal.ForeColor = Color.FromArgb(160, 160, 185);
                }
            }
            catch { }
        }

        private void LaunchDiscord()
        {
            try
            {
                isStoppedByUser = false;
                if (!StartEngines(false))
                {
                    lblLog.Text = "تعذر تشغيل المحرك على المنفذ 8080.";
                    return;
                }

                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string appDir = Path.Combine(localApp, "Discord");
                string rootExe = Path.Combine(appDir, "Discord.exe");
                string updateExe = Path.Combine(appDir, "Update.exe");

                if (!Directory.Exists(appDir))
                {
                    MessageBox.Show("لم يتم العثور على تطبيق Discord في AppData\\Local.", "تنبيه", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // Kill stuck or unproxied Discord instances before launching
                if (IsProcessRunning("Discord"))
                {
                    KillProcesses("Discord");
                    KillProcesses("Update");
                    Thread.Sleep(400);
                }

                btnLaunch.Enabled = false;
                string logsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"discord\logs");
                string updaterLog = Path.Combine(logsDir, "Discord_updater_rCURRENT.log");
                string rendererLog = Path.Combine(logsDir, "renderer_js.log");
                long updOff = GetFileLengthSafe(updaterLog);
                long renOff = GetFileLengthSafe(rendererLog);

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

                if (File.Exists(rootExe))
                {
                    Process.Start(new ProcessStartInfo { FileName = rootExe, Arguments = "--proxy-server=http://127.0.0.1:8080", WorkingDirectory = appDir, UseShellExecute = true });
                }
                else if (File.Exists(updateExe))
                {
                    Process.Start(new ProcessStartInfo { FileName = updateExe, Arguments = "--processStart Discord.exe --process-start-args=\"--proxy-server=http://127.0.0.1:8080\"", WorkingDirectory = appDir, UseShellExecute = true });
                }

                CancelHandshakeTimer();
                int elapsed = 0;
                bool updOk = false, renOk = false, downloading = false, hasErr = false;
                int renTick = 0;

                handshakeTimer = new System.Windows.Forms.Timer();
                handshakeTimer.Interval = 1000;
                handshakeTimer.Tick += (s, ev) =>
                {
                    elapsed++;
                    string uc = ReadAppendedText(updaterLog, ref updOff);
                    if (uc.IndexOf("Downloading ", StringComparison.OrdinalIgnoreCase) >= 0 || uc.IndexOf("Installing ", StringComparison.OrdinalIgnoreCase) >= 0) downloading = true;
                    if (uc.IndexOf("Update to latest complete", StringComparison.Ordinal) >= 0 || uc.IndexOf("Already up to date", StringComparison.Ordinal) >= 0) { updOk = true; hasErr = false; }
                    if (uc.IndexOf("ERROR [updater_client]", StringComparison.Ordinal) >= 0 && !updOk) hasErr = true;

                    string rc = ReadAppendedText(rendererLog, ref renOff);
                    if (rc.IndexOf("\"status\":\"launching\"", StringComparison.Ordinal) >= 0 || rc.IndexOf("FAST CONNECT", StringComparison.Ordinal) >= 0 || rc.IndexOf("READY_SUPPLEMENTAL", StringComparison.Ordinal) >= 0)
                    {
                        renOk = true;
                        hasErr = false;
                        if (renTick == 0) renTick = elapsed;
                    }

                    bool ready = IsProcessRunning("Discord") && ((renOk && elapsed >= renTick + 3) || (updOk && !downloading && elapsed >= 12));
                    int timeout = downloading ? 150 : 45;

                    if (!ready && elapsed < timeout)
                    {
                        lblLog.Text = downloading ? ("جاري تحميل تحديث ديسكورد بأمان (" + elapsed + "ث)...") : ("جاري مصافحة التحديث وفتح ديسكورد (" + elapsed + "ث)...");
                        return;
                    }

                    CancelHandshakeTimer();
                    RestoreCleanProxy();
                    isHandshakeActive = false;
                    UpdateStatus();
                    btnLaunch.Enabled = true;

                    if (ready && !hasErr)
                    {
                        lblLog.Text = "تم فتح ديسكورد واجتياز التحديث بنجاح! النظام مباشر 100%.";
                        if (chkMinimize.Checked) this.Hide();
                    }
                    else
                    {
                        lblLog.Text = "تعذر تأكيد اكتمال التحديث خلال المهلة. تأكد من الإنترنت وأعد المحاولة.";
                    }
                };
                handshakeTimer.Start();
            }
            catch (Exception ex)
            {
                RestoreCleanProxy();
                isHandshakeActive = false;
                btnLaunch.Enabled = true;
                lblLog.Text = "خطأ: " + ex.Message;
            }
        }

        private void CheckConnection()
        {
            lblLog.Text = "جاري فحص ديسكورد + PythonAnywhere + Google مباشرة...";
            btnCheck.Enabled = false;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string dCode = RunCurlStatus("-s -o NUL -w \"%{http_code}\" --ssl-no-revoke -x http://127.0.0.1:8080 --connect-timeout 5 --max-time 7 https://updates.discord.com/distributions/app/manifests/latest?channel=stable&platform=win&arch=x64");
                string gCode = RunCurlStatus("-s -o NUL -w \"%{http_code}\" --connect-timeout 4 --max-time 6 https://www.google.com");
                try
                {
                    if (!this.IsDisposed && this.IsHandleCreated)
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            if (this.IsDisposed) return;
                            lblLog.Text = string.Format("النتيجة: تحديث ديسكورد ({0}) | Google مباشر ({1})",
                                (dCode == "200" || dCode == "304") ? "ممتاز 200 OK" : ("فشل " + dCode),
                                (gCode == "200" || gCode == "301" || gCode == "302") ? ("مباشر 100% (" + gCode + ")") : ("فشل " + gCode));
                            btnCheck.Enabled = true;
                        }));
                    }
                }
                catch { }
            });
        }

        private void StopAndRestore()
        {
            isStoppedByUser = true;
            CancelHandshakeTimer();
            isHandshakeActive = false;
            RestoreCleanProxy();
            KillProcesses("ciadpi");
            KillProcesses("http_bridge");
            btnLaunch.Enabled = true;
            lblLog.Text = "تم إيقاف الأداة وإعادة النظام للوضع النظيف 100%.";
            UpdateStatus();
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

        private void CancelHandshakeTimer()
        {
            if (handshakeTimer != null) { handshakeTimer.Stop(); handshakeTimer.Dispose(); handshakeTimer = null; }
        }

        private void SetLogSafe(string text)
        {
            try { if (!this.IsDisposed && this.IsHandleCreated) this.BeginInvoke((Action)(() => { if (!this.IsDisposed) lblLog.Text = text; })); } catch { }
        }

        private static string RunCurlStatus(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("curl.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (Process p = Process.Start(psi)) { string r = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(8000); return string.IsNullOrEmpty(r) ? "000" : r; }
            }
            catch { return "ERR"; }
        }

        private static long GetFileLengthSafe(string path) { try { return File.Exists(path) ? new FileInfo(path).Length : 0; } catch { return 0; } }

        private static string ReadAppendedText(string path, ref long offset)
        {
            try
            {
                if (!File.Exists(path)) return "";
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length < offset) offset = 0;
                    if (fs.Length == offset) return "";
                    int toRead = (int)Math.Min(fs.Length - offset, 131072);
                    fs.Seek(offset, SeekOrigin.Begin);
                    byte[] buf = new byte[toRead];
                    int r = fs.Read(buf, 0, toRead);
                    offset += r;
                    return Encoding.UTF8.GetString(buf, 0, r);
                }
            }
            catch { return ""; }
        }

        private static void KillProcesses(string name)
        {
            foreach (Process p in Process.GetProcessesByName(name)) { try { p.Kill(); } catch { } finally { try { p.Dispose(); } catch { } } }
        }

        private static bool IsProcessRunning(string name)
        {
            Process[] procs = Process.GetProcessesByName(name);
            bool running = procs.Length > 0;
            foreach (Process p in procs) { try { p.Dispose(); } catch { } }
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
                        if (ar.AsyncWaitHandle.WaitOne(200, false)) { tcp.EndConnect(ar); return true; }
                    }
                }
                catch { }
                Thread.Sleep(200); elapsed += 200;
            }
            return false;
        }

        private void RestoreFromTray() { this.Show(); this.ShowInTaskbar = true; this.WindowState = FormWindowState.Normal; this.BringToFront(); }

        private void RefreshWinINet() { try { InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); } catch { } }

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool min = args != null && args.Length > 0 && args[0].Equals("-minimized", StringComparison.OrdinalIgnoreCase);
            Application.Run(new MainForm(min));
        }
    }
}
