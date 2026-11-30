using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CatiaGestures
{
    public class SettingsForm : Form
    {
        private readonly AppConfig _config;
        private readonly CatiaBridge _catia;
        private readonly IconCache _icons;
        private readonly MouseHook _hook;

        private Label _lblStatus;
        private ComboBox _cmbTrigger;
        private ComboBox _cmbForceMode;
        private CheckBox _chkSweep;
        private CheckBox _chkZh;
        private CheckBox _chkAutoStart;
        private CheckBox _chkSwNav;
        private CheckBox _chkSwZoomInvert;
        private NumericUpDown _numDrag;
        private NumericUpDown _numRadius;

        private TabControl _tabs;
        private Panel _wheelCanvas;
        private Label _lblPreviewFeedback;

        private string _selectedModeKey = "Part";
        private int _selectedSlotIdx = 0;

        private Label _lblSlotHeader;
        private Label _lblSlotNote;
        private TextBox _txtLabel;
        private ComboBox _cmbActionType;
        private TextBox _txtCmdZh;
        private TextBox _txtCmdEn;
        private TextBox _txtHotkey;
        private TextBox _txtIcon;
        private PictureBox _picIconPreview;
        private bool _loadingSlot = false;

        private static readonly string[] ClockNames =
        {
            "12点 (正上)", "1点 (右上偏上)", "2点 (右上偏右)", "3点 (正右)",
            "4点 (右下偏右)", "5点 (右下偏下)", "6点 (正下)", "7点 (左下偏下)",
            "8点 (左下偏左)", "9点 (正左)", "10点 (左上偏左)", "11点 (左上偏上)"
        };

        public SettingsForm(AppConfig config, CatiaBridge catia, IconCache icons, MouseHook hook)
        {
            _config = config;
            _catia = catia;
            _icons = icons;
            _hook = hook;

            Text = "CATIA 鼠标笔势设置 · SolidWorks 12向轮盘自定义器";
            Size = new Size(920, 690);
            MinimumSize = new Size(860, 640);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9.0f);
            BackColor = Color.FromArgb(246, 248, 252);

            BuildUi();
            LoadConfigToUi();
            LoadSelectedSlotToEditor();
            UpdateStatusText();

            _catia.StatusChanged += OnCatiaStatusChanged;
            _hook.PreviewModeProvider = () => _selectedModeKey;
            _hook.PreviewSlotTriggered += OnPreviewSlotTriggered;
            _hook.PreviewTestHwnd = _wheelCanvas.Handle;

            FormClosed += (s, e) =>
            {
                _catia.StatusChanged -= OnCatiaStatusChanged;
                _hook.PreviewSlotTriggered -= OnPreviewSlotTriggered;
                _hook.PreviewTestHwnd = IntPtr.Zero;
            };
        }

        private void BuildUi()
        {
            // Top status bar
            var topBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 44,
                BackColor = Color.FromArgb(234, 242, 255),
                Padding = new Padding(12, 8, 12, 8)
            };
            _lblStatus = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(24, 62, 138),
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
                Text = "正在检测 CATIA V5..."
            };
            var btnRefresh = new Button
            {
                Text = "刷新连接",
                Dock = DockStyle.Right,
                Width = 84,
                FlatStyle = FlatStyle.System
            };
            btnRefresh.Click += (s, e) => _catia.RequestRefresh();
            var btnIconsDir = new Button
            {
                Text = "图标目录...",
                Dock = DockStyle.Right,
                Width = 88,
                FlatStyle = FlatStyle.System
            };
            btnIconsDir.Click += (s, e) => PickIconsFolder();
            var btnLog = new Button
            {
                Text = "运行日志",
                Dock = DockStyle.Right,
                Width = 80,
                FlatStyle = FlatStyle.System
            };
            btnLog.Click += (s, e) =>
            {
                try
                {
                    if (!File.Exists(Logger.LogPath)) Logger.Log("Log opened.");
                    Process.Start("notepad.exe", Logger.LogPath);
                }
                catch { }
            };
            topBar.Controls.Add(_lblStatus);
            topBar.Controls.Add(btnRefresh);
            topBar.Controls.Add(btnIconsDir);
            topBar.Controls.Add(btnLog);
            Controls.Add(topBar);

            // Global settings group
            var grpGlobal = new GroupBox
            {
                Text = "全局触发与手感设置",
                Dock = DockStyle.Top,
                Height = 124,
                Padding = new Padding(10, 6, 10, 6)
            };

            var lblTrig = new Label { Text = "触发按键：", Location = new Point(14, 26), AutoSize = true };
            _cmbTrigger = new ComboBox
            {
                Location = new Point(82, 22),
                Width = 266,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbTrigger.Items.AddRange(new object[]
            {
                "右键拖动 (SolidWorks模式，避让中键旋转)",
                "鼠标侧键1 (XButton1) 拖动",
                "鼠标侧键2 (XButton2) 拖动",
                "Alt + 右键拖动"
            });

            var lblMode = new Label { Text = "轮盘模式：", Location = new Point(362, 26), AutoSize = true };
            _cmbForceMode = new ComboBox
            {
                Location = new Point(430, 22),
                Width = 166,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbForceMode.Items.AddRange(new object[]
            {
                "自动识别工作台 (推荐)",
                "强制: 零件 (Part)",
                "强制: 草图 (Sketch)",
                "强制: 装配体 (Assembly)",
                "强制: 工程图 (Drawing)"
            });

            _chkAutoStart = new CheckBox
            {
                Text = "开机自启动",
                Location = new Point(612, 24),
                AutoSize = true
            };
            _chkAutoStart.CheckedChanged += (s, e) =>
            {
                if (!_loadingSlot) AppConfig.SetAutoStart(_chkAutoStart.Checked);
            };

            _chkSweep = new CheckBox
            {
                Text = "划出外圈立刻触发 (SW甩手手感)",
                Location = new Point(14, 58),
                AutoSize = true
            };
            _chkZh = new CheckBox
            {
                Text = "优先中文 CATIA 命令",
                Location = new Point(254, 58),
                AutoSize = true
            };

            var lblDrag = new Label { Text = "起步距离(px)：", Location = new Point(430, 60), AutoSize = true };
            _numDrag = new NumericUpDown { Location = new Point(522, 56), Width = 54, Minimum = 6, Maximum = 40 };

            var lblRad = new Label { Text = "轮盘半径(px)：", Location = new Point(592, 60), AutoSize = true };
            _numRadius = new NumericUpDown { Location = new Point(684, 56), Width = 58, Minimum = 95, Maximum = 210 };

            _chkSwNav = new CheckBox
            {
                Text = "启用 SW 同款视角操控（滚轮上/下=缩小/放大 · 中键拖动=旋转 · Ctrl+中键拖动=平移）",
                Location = new Point(14, 90),
                AutoSize = true
            };
            _chkSwNav.CheckedChanged += (s, e) =>
            {
                if (!_loadingSlot) { _config.SwNavigationEnabled = _chkSwNav.Checked; _config.Save(); }
            };
            _chkSwZoomInvert = new CheckBox
            {
                Text = "反转滚轮方向",
                Location = new Point(612, 90),
                AutoSize = true
            };
            _chkSwZoomInvert.CheckedChanged += (s, e) =>
            {
                if (!_loadingSlot) { _config.SwZoomInvert = _chkSwZoomInvert.Checked; _config.Save(); }
            };

            grpGlobal.Controls.AddRange(new Control[]
            {
                lblTrig, _cmbTrigger, lblMode, _cmbForceMode, _chkAutoStart,
                _chkSweep, _chkZh, lblDrag, _numDrag, lblRad, _numRadius,
                _chkSwNav, _chkSwZoomInvert
            });
            Controls.Add(grpGlobal);
            grpGlobal.BringToFront();

            // Footer credit bar
            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                BackColor = Color.FromArgb(236, 240, 247),
                Padding = new Padding(12, 0, 12, 0)
            };
            var lblCredit = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(100, 116, 139),
                Font = new Font("Microsoft YaHei UI", 8.0f),
                Text = "作者：极其猫 (gemini 4 Neon/Hydrogen) & ZhangHongyang  |  开源协议：CC BY-NC-SA 4.0（自由修改 · 衍生开源 · 禁止商用）"
            };
            footer.Controls.Add(lblCredit);
            Controls.Add(footer);

            // Main split area
            var mainPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            Controls.Add(mainPanel);
            mainPanel.BringToFront();

            // Right side editor panel
            var rightPanel = new GroupBox
            {
                Text = "自定义选中方向命令",
                Dock = DockStyle.Right,
                Width = 376,
                Padding = new Padding(12)
            };

            _lblSlotHeader = new Label
            {
                Location = new Point(14, 24),
                Size = new Size(346, 24),
                Font = new Font("Microsoft YaHei UI", 10.0f, FontStyle.Bold),
                ForeColor = Color.FromArgb(24, 62, 138)
            };
            _lblSlotNote = new Label
            {
                Location = new Point(14, 48),
                Size = new Size(346, 20),
                ForeColor = Color.FromArgb(100, 116, 139)
            };

            int y = 76;
            // Big prominent "Browse CATIA Command Catalog" button!
            var btnBrowseCatalog = new Button
            {
                Text = "🔍 从本机 CATIA 命令库搜索并一键填入...",
                Location = new Point(14, y),
                Size = new Size(342, 34),
                BackColor = Color.FromArgb(234, 244, 255),
                ForeColor = Color.FromArgb(18, 68, 168),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold)
            };
            btnBrowseCatalog.FlatAppearance.BorderColor = Color.FromArgb(147, 197, 253);
            btnBrowseCatalog.Click += (s, e) => OpenCatalogBrowser();
            y += 44;

            rightPanel.Controls.Add(new Label { Text = "显示名称：", Location = new Point(14, y + 3), AutoSize = true });
            _txtLabel = new TextBox { Location = new Point(108, y), Width = 248 };
            y += 32;

            rightPanel.Controls.Add(new Label { Text = "动作类型：", Location = new Point(14, y + 3), AutoSize = true });
            _cmbActionType = new ComboBox { Location = new Point(108, y), Width = 248, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbActionType.Items.AddRange(new object[]
            {
                "CATIA 内部命令 (StartCommand)",
                "模拟快捷键 (Hotkey)",
                "空槽位 (禁用此方向)"
            });
            _cmbActionType.SelectedIndexChanged += (s, e) => UpdateEditorFieldStates();
            y += 32;

            rightPanel.Controls.Add(new Label { Text = "中文命令名：", Location = new Point(14, y + 3), AutoSize = true });
            _txtCmdZh = new TextBox { Location = new Point(108, y), Width = 248 };
            y += 32;

            rightPanel.Controls.Add(new Label { Text = "英文命令名：", Location = new Point(14, y + 3), AutoSize = true });
            _txtCmdEn = new TextBox { Location = new Point(108, y), Width = 248 };
            y += 32;

            rightPanel.Controls.Add(new Label { Text = "快捷键组合：", Location = new Point(14, y + 3), AutoSize = true });
            _txtHotkey = new TextBox { Location = new Point(108, y), Width = 248 };
            y += 32;

            rightPanel.Controls.Add(new Label { Text = "图标文件名：", Location = new Point(14, y + 3), AutoSize = true });
            _txtIcon = new TextBox { Location = new Point(108, y), Width = 206 };
            _picIconPreview = new PictureBox
            {
                Location = new Point(322, y - 4),
                Size = new Size(34, 34),
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.CenterImage,
                BackColor = Color.White
            };
            y += 42;

            var btnApplySlot = new Button
            {
                Text = "保存此格与全部设置",
                Location = new Point(14, y),
                Size = new Size(166, 34),
                BackColor = Color.FromArgb(37, 122, 253),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnApplySlot.FlatAppearance.BorderSize = 0;
            btnApplySlot.Click += (s, e) =>
            {
                ApplyEditorToSlot();
                SaveGlobalFromUi();
                _wheelCanvas.Invalidate();
                _lblPreviewFeedback.Text = "已保存到 gestures_config.json！";
            };

            var btnTest = new Button
            {
                Text = "在 CATIA 中测试执行",
                Location = new Point(190, y),
                Size = new Size(166, 34),
                FlatStyle = FlatStyle.System
            };
            btnTest.Click += (s, e) =>
            {
                ApplyEditorToSlot();
                var slot = GetSelectedSlot();
                if (slot != null)
                {
                    _catia.ExecuteSlot(slot, msg =>
                    {
                        BeginInvoke((Action)(() => _lblPreviewFeedback.Text = "测试结果: " + msg));
                    });
                }
            };
            y += 42;

            var btnClearSlot = new Button
            {
                Text = "清空此格",
                Location = new Point(14, y),
                Size = new Size(108, 30),
                FlatStyle = FlatStyle.System
            };
            btnClearSlot.Click += (s, e) =>
            {
                _cmbActionType.SelectedIndex = 2;
                _txtLabel.Text = "";
                _txtCmdZh.Text = "";
                _txtCmdEn.Text = "";
                _txtHotkey.Text = "";
                _txtIcon.Text = "";
                ApplyEditorToSlot();
                _config.Save();
                _wheelCanvas.Invalidate();
                _lblPreviewFeedback.Text = "已清空此方向槽位。";
            };

            var btnExport = new Button
            {
                Text = "导出配置...",
                Location = new Point(130, y),
                Size = new Size(108, 30),
                FlatStyle = FlatStyle.System
            };
            btnExport.Click += (s, e) => ExportConfig();

            var btnImport = new Button
            {
                Text = "导入配置...",
                Location = new Point(248, y),
                Size = new Size(108, 30),
                FlatStyle = FlatStyle.System
            };
            btnImport.Click += (s, e) => ImportConfig();
            y += 38;

            var btnReset = new Button
            {
                Text = "恢复默认 4套×12向 笔势配置",
                Location = new Point(14, y),
                Size = new Size(342, 30),
                FlatStyle = FlatStyle.System
            };
            btnReset.Click += (s, e) =>
            {
                if (MessageBox.Show("确定恢复为默认的 4套×12向 笔势配置吗？", "确认重置",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    var def = AppConfig.CreateDefault();
                    _config.Wheels = def.Wheels;
                    _config.Save();
                    LoadSelectedSlotToEditor();
                    _wheelCanvas.Invalidate();
                    _lblPreviewFeedback.Text = "已恢复默认 4套×12向 笔势配置。";
                }
            };

            _txtIcon.TextChanged += (s, e) => RefreshIconPreview();

            rightPanel.Controls.AddRange(new Control[]
            {
                _lblSlotHeader, _lblSlotNote, btnBrowseCatalog,
                _txtLabel, _cmbActionType, _txtCmdZh, _txtCmdEn, _txtHotkey, _txtIcon, _picIconPreview,
                btnApplySlot, btnTest, btnClearSlot, btnExport, btnImport, btnReset
            });
            mainPanel.Controls.Add(rightPanel);

            // Left side: 4 mode tabs + clickable / right-drag testable wheel canvas
            var leftPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 10, 0) };
            _tabs = new TabControl { Dock = DockStyle.Top, Height = 28 };
            _tabs.TabPages.Add("Part", "零件 (Part)");
            _tabs.TabPages.Add("Sketch", "草图 (Sketch)");
            _tabs.TabPages.Add("Assembly", "装配体 (Assembly)");
            _tabs.TabPages.Add("Drawing", "工程图 (Drawing)");
            _tabs.SelectedIndexChanged += (s, e) =>
            {
                _selectedModeKey = _tabs.SelectedTab.Name;
                LoadSelectedSlotToEditor();
                _wheelCanvas.Invalidate();
            };

            _lblPreviewFeedback = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 32,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(37, 99, 235),
                BackColor = Color.FromArgb(238, 244, 255),
                Text = "提示：左键点击任意扇区自定义命令；在此画布上按住右键拖动可直接试滑真实轮盘！"
            };

            _wheelCanvas = new DoubleBufferedPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Cursor = Cursors.Hand
            };
            _wheelCanvas.Paint += OnWheelCanvasPaint;
            _wheelCanvas.MouseDown += OnWheelCanvasMouseDown;

            leftPanel.Controls.Add(_wheelCanvas);
            leftPanel.Controls.Add(_tabs);
            leftPanel.Controls.Add(_lblPreviewFeedback);
            mainPanel.Controls.Add(leftPanel);
        }

        private void OpenCatalogBrowser()
        {
            string msgDir = AppConfig.DetectCatiaMsgCatalogDir(_config.CatiaIconsDir);
            using (var dlg = new CatiaCatalogBrowserForm(msgDir, _icons, _selectedModeKey))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.SelectedEntry != null)
                {
                    var en = dlg.SelectedEntry;
                    _cmbActionType.SelectedIndex = 0;
                    _txtLabel.Text = en.TitleZh.Length <= 6 ? en.TitleZh : en.TitleZh.Substring(0, 6);
                    _txtCmdZh.Text = en.TitleZh;
                    _txtCmdEn.Text = en.TitleEn;
                    _txtIcon.Text = en.Icon;
                    ApplyEditorToSlot();
                    _config.Save();
                    _wheelCanvas.Invalidate();
                    _lblPreviewFeedback.Text = "已从 CATIA 命令库填入并保存：" + en.TitleZh + " (" + en.TitleEn + ")";
                }
            }
        }

        private void PickIconsFolder()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "请选择 CATIA V5 图标目录（通常为 ...\\resources\\graphic\\icons\\normal）";
                if (!string.IsNullOrEmpty(_config.CatiaIconsDir) && Directory.Exists(_config.CatiaIconsDir))
                    dlg.SelectedPath = _config.CatiaIconsDir;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _config.CatiaIconsDir = dlg.SelectedPath;
                    _config.Save();
                    _icons.SetIconsDir(dlg.SelectedPath);
                    RefreshIconPreview();
                    _wheelCanvas.Invalidate();
                    _lblPreviewFeedback.Text = "已切换 CATIA 图标目录：" + dlg.SelectedPath;
                }
            }
        }

        private void ExportConfig()
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "JSON 配置文件 (*.json)|*.json";
                dlg.FileName = "catia_gestures_custom.json";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    ApplyEditorToSlot();
                    SaveGlobalFromUi();
                    _config.SaveTo(dlg.FileName);
                    _lblPreviewFeedback.Text = "已导出配置到：" + dlg.FileName;
                }
            }
        }

        private void ImportConfig()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "JSON 配置文件 (*.json)|*.json";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    var loaded = AppConfig.LoadFrom(dlg.FileName, false);
                    if (loaded == null)
                    {
                        MessageBox.Show("无法解析该 JSON 配置文件，请检查文件格式。", "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    _config.Wheels = loaded.Wheels;
                    _config.TriggerMode = loaded.TriggerMode;
                    _config.SweepTrigger = loaded.SweepTrigger;
                    _config.PreferChineseCommand = loaded.PreferChineseCommand;
                    _config.DragThresholdPx = loaded.DragThresholdPx;
                    _config.OuterRadiusPx = loaded.OuterRadiusPx;
                    _config.InnerRadiusPx = loaded.InnerRadiusPx;
                    _config.Save();
                    LoadConfigToUi();
                    LoadSelectedSlotToEditor();
                    _wheelCanvas.Invalidate();
                    _lblPreviewFeedback.Text = "已成功导入配置：" + Path.GetFileName(dlg.FileName);
                }
            }
        }

        private void OnWheelCanvasPaint(object sender, PaintEventArgs e)
        {
            var wheel = _config.GetWheel(_selectedModeKey);
            float cx = _wheelCanvas.Width / 2f;
            float cy = _wheelCanvas.Height / 2f;
            float outerR = Math.Min(_wheelCanvas.Width, _wheelCanvas.Height) * 0.42f;
            float innerR = outerR * 0.36f;

            WheelRenderer.DrawWheel(e.Graphics, cx, cy, innerR, outerR, wheel, _icons, _selectedSlotIdx, null, "左键选格 / 右键试滑", false);
        }

        private void OnWheelCanvasMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var wheel = _config.GetWheel(_selectedModeKey);
            if (wheel == null || wheel.Slots.Count == 0) return;

            float cx = _wheelCanvas.Width / 2f;
            float cy = _wheelCanvas.Height / 2f;
            double dx = e.X - cx;
            double dy = e.Y - cy;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            float outerR = Math.Min(_wheelCanvas.Width, _wheelCanvas.Height) * 0.42f;
            float innerR = outerR * 0.36f;

            if (dist >= innerR && dist <= outerR + 12)
            {
                double deg = Math.Atan2(dx, -dy) * 180.0 / Math.PI;
                if (deg < 0) deg += 360.0;
                double sweep = 360.0 / wheel.Slots.Count;
                int idx = (int)Math.Floor(((deg + sweep / 2.0) % 360.0) / sweep);
                if (idx >= 0 && idx < wheel.Slots.Count)
                {
                    _selectedSlotIdx = idx;
                    LoadSelectedSlotToEditor();
                    _wheelCanvas.Invalidate();
                }
            }
        }

        private void LoadConfigToUi()
        {
            _loadingSlot = true;
            switch (_config.TriggerMode)
            {
                case "XButton1Drag": _cmbTrigger.SelectedIndex = 1; break;
                case "XButton2Drag": _cmbTrigger.SelectedIndex = 2; break;
                case "AltRightDrag": _cmbTrigger.SelectedIndex = 3; break;
                default: _cmbTrigger.SelectedIndex = 0; break;
            }
            switch (_config.ForceMode)
            {
                case "Part": _cmbForceMode.SelectedIndex = 1; break;
                case "Sketch": _cmbForceMode.SelectedIndex = 2; break;
                case "Assembly": _cmbForceMode.SelectedIndex = 3; break;
                case "Drawing": _cmbForceMode.SelectedIndex = 4; break;
                default: _cmbForceMode.SelectedIndex = 0; break;
            }
            _chkSweep.Checked = _config.SweepTrigger;
            _chkZh.Checked = _config.PreferChineseCommand;
            _chkAutoStart.Checked = AppConfig.IsAutoStartEnabled();
            _chkSwNav.Checked = _config.SwNavigationEnabled;
            _chkSwZoomInvert.Checked = _config.SwZoomInvert;
            _numDrag.Value = Math.Max(_numDrag.Minimum, Math.Min(_numDrag.Maximum, _config.DragThresholdPx));
            _numRadius.Value = Math.Max(_numRadius.Minimum, Math.Min(_numRadius.Maximum, _config.OuterRadiusPx));
            _loadingSlot = false;
        }

        private void SaveGlobalFromUi()
        {
            string[] trigs = { "RightDrag", "XButton1Drag", "XButton2Drag", "AltRightDrag" };
            string[] modes = { "Auto", "Part", "Sketch", "Assembly", "Drawing" };
            _config.TriggerMode = trigs[Math.Max(0, _cmbTrigger.SelectedIndex)];
            _config.ForceMode = modes[Math.Max(0, _cmbForceMode.SelectedIndex)];
            _config.SweepTrigger = _chkSweep.Checked;
            _config.PreferChineseCommand = _chkZh.Checked;
            _config.SwNavigationEnabled = _chkSwNav.Checked;
            _config.SwZoomInvert = _chkSwZoomInvert.Checked;
            _config.DragThresholdPx = (int)_numDrag.Value;
            _config.OuterRadiusPx = (int)_numRadius.Value;
            _config.InnerRadiusPx = Math.Max(34, (int)Math.Round(_config.OuterRadiusPx * 0.35));
            _config.Save();
        }

        private GestureSlot GetSelectedSlot()
        {
            var w = _config.GetWheel(_selectedModeKey);
            if (w == null || _selectedSlotIdx < 0 || _selectedSlotIdx >= w.Slots.Count) return null;
            return w.Slots[_selectedSlotIdx];
        }

        private void LoadSelectedSlotToEditor()
        {
            _loadingSlot = true;
            var w = _config.GetWheel(_selectedModeKey);
            var slot = GetSelectedSlot();
            if (w != null && slot != null)
            {
                string clock = _selectedSlotIdx < ClockNames.Length ? ClockNames[_selectedSlotIdx] : ("格 " + _selectedSlotIdx);
                _lblSlotHeader.Text = w.DisplayName + " · " + clock;
                _lblSlotNote.Text = string.IsNullOrEmpty(slot.Note) ? "自定义命令槽位" : slot.Note;
                _txtLabel.Text = slot.Label ?? "";
                if (string.Equals(slot.ActionType, "none", StringComparison.OrdinalIgnoreCase))
                    _cmbActionType.SelectedIndex = 2;
                else if (string.Equals(slot.ActionType, "hotkey", StringComparison.OrdinalIgnoreCase))
                    _cmbActionType.SelectedIndex = 1;
                else
                    _cmbActionType.SelectedIndex = 0;

                _txtCmdZh.Text = slot.CommandZh ?? "";
                _txtCmdEn.Text = slot.CommandEn ?? "";
                _txtHotkey.Text = slot.Hotkey ?? "";
                _txtIcon.Text = slot.Icon ?? "";
                UpdateEditorFieldStates();
                RefreshIconPreview();
            }
            _loadingSlot = false;
        }

        private void ApplyEditorToSlot()
        {
            if (_loadingSlot) return;
            var slot = GetSelectedSlot();
            if (slot == null) return;
            slot.Label = _txtLabel.Text.Trim();
            if (_cmbActionType.SelectedIndex == 2) slot.ActionType = "none";
            else if (_cmbActionType.SelectedIndex == 1) slot.ActionType = "hotkey";
            else slot.ActionType = "command";
            slot.CommandZh = _txtCmdZh.Text.Trim();
            slot.CommandEn = _txtCmdEn.Text.Trim();
            slot.Hotkey = _txtHotkey.Text.Trim();
            slot.Icon = _txtIcon.Text.Trim();
        }

        private void UpdateEditorFieldStates()
        {
            int idx = _cmbActionType.SelectedIndex;
            bool isCmd = (idx == 0);
            bool isKey = (idx == 1);
            _txtLabel.Enabled = (idx != 2);
            _txtCmdZh.Enabled = isCmd;
            _txtCmdEn.Enabled = isCmd;
            _txtHotkey.Enabled = isKey;
            _txtIcon.Enabled = (idx != 2);
        }

        private void RefreshIconPreview()
        {
            var bmp = _icons.GetIcon(_txtIcon.Text.Trim());
            _picIconPreview.Image = bmp;
        }

        private void OnCatiaStatusChanged()
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)UpdateStatusText); } catch { }
        }

        private void UpdateStatusText()
        {
            if (_catia.IsConnected)
            {
                string wb = string.IsNullOrEmpty(_catia.WorkbenchId) ? "未知" : _catia.WorkbenchId;
                _lblStatus.Text = string.Format("● 已连接 CATIA V5  |  工作台: {0}  |  自动轮盘: {1}  |  {2}",
                    wb, ModeDisplay(_catia.DetectedMode), _catia.ActiveDocName);
                _lblStatus.ForeColor = Color.FromArgb(16, 118, 62);
            }
            else
            {
                _lblStatus.Text = "○ 等待连接 CATIA V5 COM（打开 CATIA V5 后自动连接，或点击右侧刷新）";
                _lblStatus.ForeColor = Color.FromArgb(168, 88, 16);
            }
        }

        private void OnPreviewSlotTriggered(GestureSlot slot)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    string target = slot.ActionType == "hotkey" ? ("快捷键 " + slot.Hotkey) : ("StartCommand: " + slot.CommandZh);
                    _lblPreviewFeedback.Text = "试滑触发成功 -> [" + slot.Label + "] (" + target + ")";
                }));
            }
            catch { }
        }

        private static string ModeDisplay(string key)
        {
            switch (key)
            {
                case "Sketch": return "草图";
                case "Assembly": return "装配体";
                case "Drawing": return "工程图";
                default: return "零件";
            }
        }

        private class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }
        }
    }
}
