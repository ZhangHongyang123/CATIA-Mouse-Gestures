using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CatiaGestures
{
    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static Mutex _singleInstanceMutex;

        [STAThread]
        static void Main(string[] args)
        {
            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "CatiaMouseGestures_SingleInstance_V1", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("CATIA 鼠标笔势已经在后台运行啦！\n请查看屏幕右下角系统托盘图标。",
                    "CATIA 鼠标笔势", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool openSettingsOnStart = false;
            if (args != null)
            {
                foreach (var a in args)
                {
                    if (string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase))
                        openSettingsOnStart = true;
                }
            }

            Logger.Log("=== CATIA Mouse Gestures Started ===");
            Application.Run(new TrayAppContext(openSettingsOnStart));
        }
    }

    public class TrayAppContext : ApplicationContext
    {
        private readonly AppConfig _config;
        private readonly IconCache _icons;
        private readonly CatiaBridge _catia;
        private readonly WheelOverlay _overlay;
        private readonly MouseHook _hook;
        private readonly NotifyIcon _tray;
        private readonly System.Windows.Forms.Timer _watchdogTimer;
        private Point _lastWatchdogCursor = Point.Empty;

        private SettingsForm _settingsForm;
        private ToolStripMenuItem _miStatus;
        private ToolStripMenuItem _miEnabled;
        private ToolStripMenuItem _miSwNav;
        private ToolStripMenuItem _miSweep;

        public TrayAppContext(bool openSettingsOnStart)
        {
            _config = AppConfig.Load();
            _icons = new IconCache(_config.CatiaIconsDir);
            _catia = new CatiaBridge(_config);
            _overlay = new WheelOverlay(_config, _icons);
            _hook = new MouseHook(_config, _catia, _overlay, _overlay);
            _hook.Install();

            _tray = new NotifyIcon
            {
                Icon = CreateTrayIcon(),
                Text = "CATIA 鼠标笔势 (SolidWorks 12向轮盘)",
                Visible = true,
                ContextMenuStrip = BuildTrayMenu()
            };
            _tray.DoubleClick += (s, e) => OpenSettings();

            _catia.StatusChanged += OnCatiaStatusChanged;
            _catia.RequestRefresh();

            // Automatic hook watchdog: if cursor moves but WH_MOUSE_LL hasn't fired for >2.5s, auto-reinstall!
            _lastWatchdogCursor = Cursor.Position;
            _watchdogTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            _watchdogTimer.Tick += (s, e) =>
            {
                Point cur = Cursor.Position;
                bool moved = (cur != _lastWatchdogCursor);
                _lastWatchdogCursor = cur;
                if (moved && _config.Enabled)
                {
                    int silentMs = unchecked(Environment.TickCount - _hook.LastHookTick);
                    if (silentMs > 2500)
                    {
                        Logger.Log("WATCHDOG: Hook silent for " + silentMs + "ms while cursor moved -> auto-reinstalling!");
                        _hook.Reinstall();
                    }
                }
            };
            _watchdogTimer.Start();

            _tray.ShowBalloonTip(3500, "CATIA 鼠标笔势已启动",
                "已启用 SolidWorks 同款 12 向右键轮盘 & 视角操控（滚轮缩放 / 中键旋转 / Ctrl+中键平移）。双击托盘图标可自定义！",
                ToolTipIcon.Info);

            if (openSettingsOnStart)
            {
                OpenSettings();
            }
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();

            _miStatus = new ToolStripMenuItem("状态: 正在检测 CATIA V5...") { Enabled = false };
            menu.Items.Add(_miStatus);
            menu.Items.Add(new ToolStripSeparator());

            _miEnabled = new ToolStripMenuItem("启用鼠标笔势")
            {
                Checked = _config.Enabled,
                CheckOnClick = true
            };
            _miEnabled.CheckedChanged += (s, e) =>
            {
                _config.Enabled = _miEnabled.Checked;
                _config.Save();
            };
            menu.Items.Add(_miEnabled);

            _miSwNav = new ToolStripMenuItem("SW 同款视角操控 (滚轮缩放/中键旋转/Ctrl+中键平移)")
            {
                Checked = _config.SwNavigationEnabled,
                CheckOnClick = true
            };
            _miSwNav.CheckedChanged += (s, e) =>
            {
                _config.SwNavigationEnabled = _miSwNav.Checked;
                _config.Save();
            };
            menu.Items.Add(_miSwNav);

            _miSweep = new ToolStripMenuItem("划出外圈自动触发 (SW手感)")
            {
                Checked = _config.SweepTrigger,
                CheckOnClick = true
            };
            _miSweep.CheckedChanged += (s, e) =>
            {
                _config.SweepTrigger = _miSweep.Checked;
                _config.Save();
            };
            menu.Items.Add(_miSweep);

            var miMode = new ToolStripMenuItem("轮盘模式");
            AddModeItem(miMode, "自动识别工作台", "Auto");
            AddModeItem(miMode, "锁定: 零件 (Part)", "Part");
            AddModeItem(miMode, "锁定: 草图 (Sketch)", "Sketch");
            AddModeItem(miMode, "锁定: 装配体 (Assembly)", "Assembly");
            AddModeItem(miMode, "锁定: 工程图 (Drawing)", "Drawing");
            menu.Items.Add(miMode);

            var miTrigger = new ToolStripMenuItem("触发方式");
            AddTriggerItem(miTrigger, "右键拖动 (SolidWorks模式)", "RightDrag");
            AddTriggerItem(miTrigger, "鼠标侧键1 (XButton1) 拖动", "XButton1Drag");
            AddTriggerItem(miTrigger, "鼠标侧键2 (XButton2) 拖动", "XButton2Drag");
            AddTriggerItem(miTrigger, "Alt + 右键拖动", "AltRightDrag");
            menu.Items.Add(miTrigger);

            menu.Items.Add(new ToolStripSeparator());

            var miSettings = new ToolStripMenuItem("打开可视化设置 / 试滑预览...");
            miSettings.Click += (s, e) => OpenSettings();
            menu.Items.Add(miSettings);

            var miRehook = new ToolStripMenuItem("重新挂载鼠标钩子 (如遇无响应)");
            miRehook.Click += (s, e) => _hook.Reinstall();
            menu.Items.Add(miRehook);

            var miOpenJson = new ToolStripMenuItem("编辑 JSON 配置文件");
            miOpenJson.Click += (s, e) =>
            {
                try { Process.Start("notepad.exe", AppConfig.GetConfigPath()); } catch { }
            };
            menu.Items.Add(miOpenJson);

            var miOpenLog = new ToolStripMenuItem("查看运行日志");
            miOpenLog.Click += (s, e) =>
            {
                try
                {
                    if (!System.IO.File.Exists(Logger.LogPath)) Logger.Log("Log opened.");
                    Process.Start("notepad.exe", Logger.LogPath);
                }
                catch { }
            };
            menu.Items.Add(miOpenLog);

            menu.Items.Add(new ToolStripSeparator());

            var miExit = new ToolStripMenuItem("退出 CATIA 鼠标笔势");
            miExit.Click += (s, e) => ExitApp();
            menu.Items.Add(miExit);

            menu.Opening += (s, e) =>
            {
                _miEnabled.Checked = _config.Enabled;
                _miSweep.Checked = _config.SweepTrigger;
                foreach (ToolStripMenuItem it in miMode.DropDownItems)
                    it.Checked = string.Equals((string)it.Tag, _config.ForceMode, StringComparison.OrdinalIgnoreCase);
                foreach (ToolStripMenuItem it in miTrigger.DropDownItems)
                    it.Checked = string.Equals((string)it.Tag, _config.TriggerMode, StringComparison.OrdinalIgnoreCase);
            };

            return menu;
        }

        private void AddModeItem(ToolStripMenuItem parent, string text, string tag)
        {
            var item = new ToolStripMenuItem(text) { Tag = tag };
            item.Click += (s, e) =>
            {
                _config.ForceMode = tag;
                _config.Save();
            };
            parent.DropDownItems.Add(item);
        }

        private void AddTriggerItem(ToolStripMenuItem parent, string text, string tag)
        {
            var item = new ToolStripMenuItem(text) { Tag = tag };
            item.Click += (s, e) =>
            {
                _config.TriggerMode = tag;
                _config.Save();
            };
            parent.DropDownItems.Add(item);
        }

        private void OpenSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
                _settingsForm.Activate();
                return;
            }
            _settingsForm = new SettingsForm(_config, _catia, _icons, _hook);
            _settingsForm.Show();
        }

        private void OnCatiaStatusChanged()
        {
            try
            {
                if (_overlay != null && _overlay.IsHandleCreated && !_overlay.IsDisposed)
                {
                    _overlay.BeginInvoke((Action)(() =>
                    {
                        if (_catia.IsConnected)
                        {
                            string txt = "已连接 CATIA | " + _catia.WorkbenchId + " -> " + _catia.DetectedMode;
                            _miStatus.Text = txt;
                            _tray.Text = txt.Length > 60 ? txt.Substring(0, 60) : txt;
                        }
                        else
                        {
                            _miStatus.Text = "状态: 等待 CATIA V5 连接";
                            _tray.Text = "CATIA 鼠标笔势 (等待 CATIA V5)";
                        }
                    }));
                }
            }
            catch { }
        }

        private static Icon CreateTrayIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bg = new SolidBrush(Color.FromArgb(37, 122, 253)))
                    g.FillEllipse(bg, 2, 2, 28, 28);
                using (var ring = new Pen(Color.White, 2.2f))
                    g.DrawEllipse(ring, 5, 5, 22, 22);
                using (var inner = new SolidBrush(Color.White))
                    g.FillEllipse(inner, 11, 11, 10, 10);
                using (var dot = new SolidBrush(Color.FromArgb(37, 122, 253)))
                    g.FillEllipse(dot, 14, 14, 4, 4);
                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private void ExitApp()
        {
            _tray.Visible = false;
            _hook.Dispose();
            _catia.Dispose();
            _overlay.Dispose();
            _icons.Dispose();
            _tray.Dispose();
            Application.Exit();
        }
    }
}
