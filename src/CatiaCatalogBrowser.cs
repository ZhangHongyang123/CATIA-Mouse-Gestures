using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CatiaGestures
{
    public class CatiaCatalogEntry
    {
        public string Module { get; set; }
        public string CommandId { get; set; }
        public string TitleZh { get; set; }
        public string TitleEn { get; set; }
        public string Icon { get; set; }
        public string Category { get; set; }
    }

    /// <summary>
    /// Built-in searchable CATIA V5 Command Browser!
    /// Reads CATIA's local msgcatalog (*.CATRsc / *.CATNls / Simplified_Chinese\*.CATNls)
    /// so any user can search & pick ANY CATIA command + official icon in one click.
    /// </summary>
    public class CatiaCatalogBrowserForm : Form
    {
        private static List<CatiaCatalogEntry> _cachedEntries;
        private static string _cachedDir;

        private readonly IconCache _icons;
        private readonly string _msgCatalogDir;
        private TextBox _txtSearch;
        private ComboBox _cmbCat;
        private ListView _list;
        private PictureBox _picPreview;
        private Label _lblInfo;
        private List<CatiaCatalogEntry> _filtered = new List<CatiaCatalogEntry>();

        public CatiaCatalogEntry SelectedEntry { get; private set; }

        public CatiaCatalogBrowserForm(string msgCatalogDir, IconCache icons, string initialCategory)
        {
            _msgCatalogDir = msgCatalogDir ?? "";
            _icons = icons;

            Text = "从 CATIA V5 本机命令库选取命令";
            Size = new Size(760, 520);
            MinimumSize = new Size(680, 440);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9.0f);
            BackColor = Color.FromArgb(246, 248, 252);

            BuildUi();
            LoadCatalog();

            if (!string.IsNullOrEmpty(initialCategory))
            {
                for (int i = 0; i < _cmbCat.Items.Count; i++)
                {
                    if (_cmbCat.Items[i].ToString().Contains(initialCategory))
                    {
                        _cmbCat.SelectedIndex = i;
                        break;
                    }
                }
            }
            ApplyFilter();
        }

        private void BuildUi()
        {
            var top = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(10, 10, 10, 6) };
            top.Controls.Add(new Label { Text = "搜索命令：", Location = new Point(10, 14), AutoSize = true });
            _txtSearch = new TextBox { Location = new Point(80, 11), Width = 320 };
            _txtSearch.TextChanged += (s, e) => ApplyFilter();

            top.Controls.Add(new Label { Text = "分类筛选：", Location = new Point(416, 14), AutoSize = true });
            _cmbCat = new ComboBox
            {
                Location = new Point(486, 11),
                Width = 230,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbCat.Items.AddRange(new object[]
            {
                "全部常用模块",
                "零件设计 (Part)",
                "草图编辑器 (Sketch)",
                "装配设计 (Assembly)",
                "工程制图 (Drawing)",
                "创成式曲面 (GSD)",
                "视图与通用 (Common)"
            });
            _cmbCat.SelectedIndex = 0;
            _cmbCat.SelectedIndexChanged += (s, e) => ApplyFilter();

            top.Controls.Add(_txtSearch);
            top.Controls.Add(_cmbCat);
            Controls.Add(top);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, Padding = new Padding(10) };
            _picPreview = new PictureBox
            {
                Location = new Point(12, 10),
                Size = new Size(34, 34),
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.CenterImage,
                BackColor = Color.White
            };
            _lblInfo = new Label
            {
                Location = new Point(56, 10),
                Size = new Size(460, 36),
                ForeColor = Color.FromArgb(51, 65, 85),
                Text = "提示：输入中英文关键词（如：倒圆角、孔、阵列、抽壳、Fillet、Hole），双击即可填入槽位。"
            };

            var btnOk = new Button
            {
                Text = "选用此命令",
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                Location = new Point(540, 11),
                Size = new Size(100, 32),
                BackColor = Color.FromArgb(37, 122, 253),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Click += (s, e) => ConfirmSelection();

            var btnCancel = new Button
            {
                Text = "取消",
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                Location = new Point(648, 11),
                Size = new Size(84, 32),
                FlatStyle = FlatStyle.System
            };
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            bottom.Controls.AddRange(new Control[] { _picPreview, _lblInfo, btnOk, btnCancel });
            Controls.Add(bottom);

            _list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false,
                VirtualMode = true
            };
            _list.Columns.Add("中文命令 (StartCommand)", 180);
            _list.Columns.Add("英文命令", 210);
            _list.Columns.Add("官方图标名", 160);
            _list.Columns.Add("所属分类 / 模块", 160);
            _list.RetrieveVirtualItem += (s, e) =>
            {
                if (e.ItemIndex >= 0 && e.ItemIndex < _filtered.Count)
                {
                    var item = _filtered[e.ItemIndex];
                    var lv = new ListViewItem(item.TitleZh);
                    lv.SubItems.Add(item.TitleEn);
                    lv.SubItems.Add(item.Icon);
                    lv.SubItems.Add(item.Category + " · " + item.Module);
                    e.Item = lv;
                }
            };
            _list.SelectedIndexChanged += (s, e) =>
            {
                if (_list.SelectedIndices.Count > 0)
                {
                    int idx = _list.SelectedIndices[0];
                    if (idx >= 0 && idx < _filtered.Count)
                    {
                        var en = _filtered[idx];
                        _picPreview.Image = _icons != null ? _icons.GetIcon(en.Icon) : null;
                        _lblInfo.Text = string.Format("中文: {0}  |  英文: {1}  |  图标: {2}", en.TitleZh, en.TitleEn, en.Icon);
                    }
                }
            };
            _list.DoubleClick += (s, e) => ConfirmSelection();

            Controls.Add(_list);
            _list.BringToFront();
        }

        private void ConfirmSelection()
        {
            if (_list.SelectedIndices.Count == 0) return;
            int idx = _list.SelectedIndices[0];
            if (idx >= 0 && idx < _filtered.Count)
            {
                SelectedEntry = _filtered[idx];
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        private void LoadCatalog()
        {
            if (_cachedEntries != null && string.Equals(_cachedDir, _msgCatalogDir, StringComparison.OrdinalIgnoreCase))
                return;

            var entries = new List<CatiaCatalogEntry>();
            if (string.IsNullOrWhiteSpace(_msgCatalogDir) || !Directory.Exists(_msgCatalogDir))
            {
                _cachedEntries = entries;
                _cachedDir = _msgCatalogDir;
                _lblInfo.Text = "未检测到本机 CATIA msgcatalog 目录，请先在设置中指定 CATIA 图标目录。";
                return;
            }

            string zhDir = Path.Combine(_msgCatalogDir, "Simplified_Chinese");
            Encoding gbk = Encoding.GetEncoding(936);

            // Key core CATIA V5 catalogs (fast & clean, avoids thousands of internal debug headers)
            var catalogMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "CATPrtModelHeader", "Part" },
                { "CATPrtDefaultHeader", "Part" },
                { "CATPrtHeader", "Part" },
                { "DYSCommandHeader", "Sketch" },
                { "CATDYSHeaderWithCSO", "Sketch" },
                { "CATAssembly", "Assembly" },
                { "CATDrwHeader", "Drawing" },
                { "CATDrwIconBoxHeader", "Drawing" },
                { "CATShapeDesignCommandHeader", "GSD" },
                { "CATHybridPartCommandHeader", "GSD" },
                { "CATFrmCmdHeader", "Common" },
                { "CATFrameHeader", "Common" },
                { "CATStandardNamedViews", "Common" },
                { "CATTrapSelectionHeader", "Common" },
                { "CATUnstackWorkbenchHeader", "Common" }
            };

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in catalogMap)
            {
                string mod = kv.Key;
                string cat = kv.Value;
                string enPath = Path.Combine(_msgCatalogDir, mod + ".CATNls");
                if (!File.Exists(enPath)) continue;

                var enDict = ParseCatFile(enPath, Encoding.GetEncoding("iso-8859-1"));
                var zhDict = ParseCatFile(Path.Combine(zhDir, mod + ".CATNls"), gbk);
                var rscDict = ParseCatFile(Path.Combine(_msgCatalogDir, mod + ".CATRsc"), Encoding.GetEncoding("iso-8859-1"));

                foreach (var pair in enDict)
                {
                    if (!pair.Key.EndsWith(".Title", StringComparison.Ordinal)) continue;
                    string baseKey = pair.Key.Substring(0, pair.Key.Length - 6);
                    string enTitle = CleanCmdTitle(pair.Value);
                    if (string.IsNullOrWhiteSpace(enTitle)) continue;

                    string zhTitle = "";
                    string zhRaw;
                    if (zhDict.TryGetValue(pair.Key, out zhRaw))
                        zhTitle = CleanCmdTitle(zhRaw);

                    string icon = "";
                    rscDict.TryGetValue(baseKey + ".Icon.Normal", out icon);

                    // Skip entries without icons unless they are standard views / unstack
                    if (string.IsNullOrWhiteSpace(icon) && cat != "Common")
                        continue;

                    string dedup = cat + "|" + zhTitle + "|" + enTitle;
                    if (!seen.Add(dedup)) continue;

                    int dot = baseKey.LastIndexOf('.');
                    string cmdId = dot >= 0 ? baseKey.Substring(dot + 1) : baseKey;

                    entries.Add(new CatiaCatalogEntry
                    {
                        Module = mod,
                        Category = cat,
                        CommandId = cmdId,
                        TitleZh = string.IsNullOrWhiteSpace(zhTitle) ? enTitle : zhTitle,
                        TitleEn = enTitle,
                        Icon = icon ?? ""
                    });
                }
            }

            entries.Sort((a, b) => string.Compare(a.TitleZh, b.TitleZh, StringComparison.CurrentCultureIgnoreCase));
            _cachedEntries = entries;
            _cachedDir = _msgCatalogDir;
        }

        private void ApplyFilter()
        {
            _filtered.Clear();
            if (_cachedEntries == null) return;

            string q = (_txtSearch.Text ?? "").Trim().ToLowerInvariant();
            string catFilter = "";
            switch (_cmbCat.SelectedIndex)
            {
                case 1: catFilter = "Part"; break;
                case 2: catFilter = "Sketch"; break;
                case 3: catFilter = "Assembly"; break;
                case 4: catFilter = "Drawing"; break;
                case 5: catFilter = "GSD"; break;
                case 6: catFilter = "Common"; break;
            }

            foreach (var e in _cachedEntries)
            {
                if (!string.IsNullOrEmpty(catFilter) && !string.Equals(e.Category, catFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = (e.TitleZh != null && e.TitleZh.ToLowerInvariant().Contains(q)) ||
                               (e.TitleEn != null && e.TitleEn.ToLowerInvariant().Contains(q)) ||
                               (e.Icon != null && e.Icon.ToLowerInvariant().Contains(q)) ||
                               (e.CommandId != null && e.CommandId.ToLowerInvariant().Contains(q));
                    if (!hit) continue;
                }
                _filtered.Add(e);
            }

            _list.VirtualListSize = _filtered.Count;
            _list.Invalidate();
            _lblInfo.Text = string.Format("共匹配到 {0} 条 CATIA 原生命令（双击任一项即可一键填入）", _filtered.Count);
        }

        private static string CleanCmdTitle(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            while (s.EndsWith("...") || s.EndsWith("…"))
            {
                s = s.EndsWith("...") ? s.Substring(0, s.Length - 3).Trim() : s.Substring(0, s.Length - 1).Trim();
            }
            return s;
        }

        private static readonly Regex LineRx = new Regex(@"^\s*([A-Za-z0-9_.\-]+)\s*=\s*""(.*)""\s*;\s*$", RegexOptions.Compiled);

        private static Dictionary<string, string> ParseCatFile(string path, Encoding enc)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!File.Exists(path)) return dict;
            try
            {
                foreach (var line in File.ReadAllLines(path, enc))
                {
                    var m = LineRx.Match(line);
                    if (m.Success)
                        dict[m.Groups[1].Value] = m.Groups[2].Value;
                }
            }
            catch { }
            return dict;
        }
    }
}
