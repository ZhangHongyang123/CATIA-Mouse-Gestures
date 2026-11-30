using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace CatiaGestures
{
    public class GestureSlot
    {
        public string Label { get; set; }
        public string ActionType { get; set; } // "command", "hotkey", or "none"
        public string CommandZh { get; set; }
        public string CommandEn { get; set; }
        public string Hotkey { get; set; }
        public string Icon { get; set; }
        public string Note { get; set; }

        public GestureSlot()
        {
            Label = "";
            ActionType = "command";
            CommandZh = "";
            CommandEn = "";
            Hotkey = "";
            Icon = "";
            Note = "";
        }

        public bool IsEmpty
        {
            get
            {
                if (string.Equals(ActionType, "none", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(ActionType, "hotkey", StringComparison.OrdinalIgnoreCase))
                    return string.IsNullOrWhiteSpace(Hotkey);
                return string.IsNullOrWhiteSpace(CommandZh) && string.IsNullOrWhiteSpace(CommandEn);
            }
        }

        public static GestureSlot Cmd(string label, string zh, string en, string icon, string note = "")
        {
            return new GestureSlot
            {
                Label = label,
                ActionType = "command",
                CommandZh = zh,
                CommandEn = en,
                Icon = icon,
                Note = note
            };
        }

        public static GestureSlot Key(string label, string hotkey, string icon, string note = "")
        {
            return new GestureSlot
            {
                Label = label,
                ActionType = "hotkey",
                Hotkey = hotkey,
                Icon = icon,
                Note = note
            };
        }

        public static GestureSlot Empty()
        {
            return new GestureSlot
            {
                Label = "",
                ActionType = "none",
                Note = "空槽位"
            };
        }
    }

    public class ModeWheelConfig
    {
        public string ModeKey { get; set; }     // "Part", "Sketch", "Assembly", "Drawing"
        public string DisplayName { get; set; } // "零件", "草图", "装配体", "工程图"
        public string CenterIcon { get; set; }
        public List<GestureSlot> Slots { get; set; }

        public ModeWheelConfig()
        {
            Slots = new List<GestureSlot>();
        }
    }

    public class AppConfig
    {
        public bool Enabled { get; set; }
        public bool SwNavigationEnabled { get; set; } // SolidWorks-style 3D navigation: Wheel zoom, MMB rotate, Ctrl+MMB pan
        public bool SwZoomInvert { get; set; }        // false: WheelUp=ZoomOut, WheelDown=ZoomIn (SolidWorks default)
        public string TriggerMode { get; set; }     // "RightDrag", "XButton1Drag", "XButton2Drag", "AltRightDrag"
        public string ForceMode { get; set; }       // "Auto", "Part", "Sketch", "Assembly", "Drawing"
        public bool SweepTrigger { get; set; }      // SolidWorks style: trigger immediately when crossing outer rim
        public bool PreferChineseCommand { get; set; }
        public int DragThresholdPx { get; set; }
        public int InnerRadiusPx { get; set; }
        public int OuterRadiusPx { get; set; }
        public int SweepRadiusOffsetPx { get; set; }
        public string CatiaIconsDir { get; set; }
        public List<ModeWheelConfig> Wheels { get; set; }

        public AppConfig()
        {
            Enabled = true;
            SwNavigationEnabled = true;
            SwZoomInvert = false;
            TriggerMode = "RightDrag";
            ForceMode = "Auto";
            SweepTrigger = true;
            PreferChineseCommand = true;
            DragThresholdPx = 14;
            InnerRadiusPx = 52;
            OuterRadiusPx = 148;
            SweepRadiusOffsetPx = 16;
            CatiaIconsDir = "";
            Wheels = new List<ModeWheelConfig>();
        }

        public ModeWheelConfig GetWheel(string modeKey)
        {
            if (Wheels != null)
            {
                foreach (var w in Wheels)
                {
                    if (string.Equals(w.ModeKey, modeKey, StringComparison.OrdinalIgnoreCase))
                        return w;
                }
                if (Wheels.Count > 0) return Wheels[0];
            }
            return null;
        }

        /// <summary>
        /// Auto-detect CATIA V5 platform root (e.g. ...\intel_a or ...\win_b64) on any machine.
        /// </summary>
        public static string DetectCatiaRoot()
        {
            // 1. Check running CNEXT.exe process
            try
            {
                var procs = Process.GetProcessesByName("CNEXT");
                foreach (var p in procs)
                {
                    try
                    {
                        string exe = p.MainModule.FileName;
                        string root = ExtractPlatformRootFromExe(exe);
                        if (!string.IsNullOrEmpty(root)) return root;
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }

            // 2. Check CATIA.Application COM LocalServer32 in Registry (both 64-bit & WOW6432Node)
            string[] regPaths =
            {
                @"CLSID\{87fd6f40-e252-11d5-8040-0010b5fa1031}\LocalServer32",
                @"WOW6432Node\CLSID\{87fd6f40-e252-11d5-8040-0010b5fa1031}\LocalServer32"
            };
            foreach (var rp in regPaths)
            {
                try
                {
                    using (var key = Registry.ClassesRoot.OpenSubKey(rp))
                    {
                        if (key != null)
                        {
                            string val = key.GetValue("") as string;
                            if (!string.IsNullOrEmpty(val))
                            {
                                string exe = ExtractExePath(val);
                                string root = ExtractPlatformRootFromExe(exe);
                                if (!string.IsNullOrEmpty(root)) return root;
                            }
                        }
                    }
                }
                catch { }
            }

            // 3. Probe common installation folders
            string[] commonBases =
            {
                @"C:\Program Files\Dassault Systemes",
                @"C:\Program Files (x86)\Dassault Systemes",
                @"D:\Program Files\Dassault Systemes",
                @"E:\Program Files\Dassault Systemes"
            };
            foreach (var b in commonBases)
            {
                try
                {
                    if (!Directory.Exists(b)) continue;
                    foreach (var sub in Directory.GetDirectories(b))
                    {
                        foreach (var arch in new[] { "win_b64", "intel_a" })
                        {
                            string cand = Path.Combine(sub, arch);
                            if (Directory.Exists(Path.Combine(cand, @"resources\graphic\icons\normal")))
                                return cand;
                        }
                    }
                }
                catch { }
            }

            return "";
        }

        public static string DetectCatiaIconsDir()
        {
            string root = DetectCatiaRoot();
            if (!string.IsNullOrEmpty(root))
            {
                string icons = Path.Combine(root, @"resources\graphic\icons\normal");
                if (Directory.Exists(icons)) return icons;
            }
            return "";
        }

        public static string DetectCatiaMsgCatalogDir(string currentIconsDir)
        {
            // Derive from currentIconsDir first (...\resources\graphic\icons\normal -> ...\resources\msgcatalog)
            if (!string.IsNullOrWhiteSpace(currentIconsDir))
            {
                try
                {
                    var d = new DirectoryInfo(currentIconsDir);
                    if (d.Parent != null && d.Parent.Parent != null && d.Parent.Parent.Parent != null)
                    {
                        string cand = Path.Combine(d.Parent.Parent.Parent.FullName, "msgcatalog");
                        if (Directory.Exists(cand)) return cand;
                    }
                }
                catch { }
            }
            string root = DetectCatiaRoot();
            if (!string.IsNullOrEmpty(root))
            {
                string cand = Path.Combine(root, @"resources\msgcatalog");
                if (Directory.Exists(cand)) return cand;
            }
            return "";
        }

        private static string ExtractExePath(string cmdLine)
        {
            string s = (cmdLine ?? "").Trim();
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) return s.Substring(1, end - 1);
            }
            int sp = s.IndexOf(' ');
            return sp > 0 ? s.Substring(0, sp) : s;
        }

        private static string ExtractPlatformRootFromExe(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return "";
            try
            {
                // ...\intel_a\code\bin\CNEXT.exe -> ...\intel_a
                var binDir = Directory.GetParent(exePath);
                if (binDir != null && binDir.Parent != null && binDir.Parent.Parent != null)
                {
                    string root = binDir.Parent.Parent.FullName;
                    if (Directory.Exists(Path.Combine(root, @"resources\graphic\icons\normal")))
                        return root;
                }
            }
            catch { }
            return "";
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    if (key == null) return false;
                    object v = key.GetValue("CatiaMouseGestures");
                    return v != null && !string.IsNullOrWhiteSpace(v.ToString());
                }
            }
            catch { return false; }
        }

        public static void SetAutoStart(bool enable)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        string exe = Process.GetCurrentProcess().MainModule.FileName;
                        key.SetValue("CatiaMouseGestures", "\"" + exe + "\"");
                    }
                    else
                    {
                        key.DeleteValue("CatiaMouseGestures", false);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log("SetAutoStart error: " + ex.Message);
            }
        }

        public static AppConfig CreateDefault()
        {
            var cfg = new AppConfig();
            cfg.CatiaIconsDir = DetectCatiaIconsDir();

            // 1. 零件 (Part) — 12点起顺时针
            cfg.Wheels.Add(new ModeWheelConfig
            {
                ModeKey = "Part",
                DisplayName = "零件",
                CenterIcon = "I_Part",
                Slots = new List<GestureSlot>
                {
                    GestureSlot.Cmd("草图", "草图", "Sketch", "I_Sketcher", "进入草图绘制 (12点)"),
                    GestureSlot.Cmd("凸台", "凸台", "Pad", "I_Pad", "拉伸凸台 (1点)"),
                    GestureSlot.Cmd("凹槽", "凹槽", "Pocket", "I_Pocket", "拉伸切除 (2点)"),
                    GestureSlot.Cmd("多截面实体", "多截面实体", "Multi-sections Solid", "I_PositiveLoft", "放样凸台 (3点)"),
                    GestureSlot.Cmd("旋转体", "旋转体", "Shaft", "I_Shaft", "旋转凸台 (4点)"),
                    GestureSlot.Cmd("旋转槽", "旋转槽", "Groove", "I_Groove", "旋转切除 (5点)"),
                    GestureSlot.Cmd("镜像", "镜像", "Mirror", "I_Mirror", "零件 3D 镜像 (6点)"),
                    GestureSlot.Cmd("基准轴/线", "直线", "Line", "I_AxisLine", "参考直线/基准轴 (7点)"),
                    GestureSlot.Cmd("基准面", "平面", "Plane", "I_Plane", "参考基准面 (8点)"),
                    GestureSlot.Cmd("多截面切除", "已移除的多截面实体", "Removed Multi-sections Solid", "I_NegativeLoft", "放样切除 (9点)"),
                    GestureSlot.Cmd("肋(扫描)", "肋", "Rib", "I_Rib", "扫描凸台 (10点)"),
                    GestureSlot.Cmd("开槽(扫切)", "开槽", "Slot", "I_Slot", "扫描切除 (11点)")
                }
            });

            // 2. 草图 (Sketch) — 12点起顺时针
            cfg.Wheels.Add(new ModeWheelConfig
            {
                ModeKey = "Sketch",
                DisplayName = "草图",
                CenterIcon = "I_Sketcher",
                Slots = new List<GestureSlot>
                {
                    GestureSlot.Cmd("直线", "直线", "Line", "I_Line", "绘制直线 (12点)"),
                    GestureSlot.Cmd("矩形", "矩形", "Rectangle", "I_Rectangle", "边角矩形 (1点)"),
                    GestureSlot.Cmd("圆角", "圆角", "Corner", "I_SktCorner", "草图圆角 (2点)"),
                    GestureSlot.Cmd("延长孔", "延长孔", "Elongated Hole", "I_Oblong", "直槽口 (3点)"),
                    GestureSlot.Cmd("旋转阵列", "旋转", "Rotate", "I_SktRotate", "草图旋转/圆周阵列 (4点)"),
                    GestureSlot.Cmd("三点弧", "三点弧", "Three Point Arc", "I_ArcCircle3Pt", "三点圆弧 (5点)"),
                    GestureSlot.Cmd("圆", "圆", "Circle", "I_CircleCtrRad", "绘制圆 (6点)"),
                    GestureSlot.Cmd("智能约束", "约束", "Constraint", "I_Constraint", "尺寸/几何约束 (7点)"),
                    GestureSlot.Cmd("套索选择", "手绘选择框", "Free Hand Selection Trap", "I_TrapLassoMode", "套索选取 (8点)"),
                    GestureSlot.Cmd("快速修剪", "快速修剪", "Quick Trim", "I_Erase", "剪裁实体 (9点)"),
                    GestureSlot.Cmd("投影3D元素", "投影 3D 元素", "Project 3D Elements", "I_Use3DProjection", "转换实体引用 (10点)"),
                    GestureSlot.Cmd("镜像", "镜像", "Mirror", "I_SktMirror", "草图镜像 (11点)")
                }
            });

            // 3. 装配体 (Assembly) — 12点起顺时针
            cfg.Wheels.Add(new ModeWheelConfig
            {
                ModeKey = "Assembly",
                DisplayName = "装配体",
                CenterIcon = "I_Product",
                Slots = new List<GestureSlot>
                {
                    GestureSlot.Cmd("快速约束", "快速约束", "Quick Constraint", "I_Coincidence", "智能配合 (12点)"),
                    GestureSlot.Cmd("相合约束", "相合", "Coincidence", "I_AxisLine", "相合约束 (1点)"),
                    GestureSlot.Cmd("命名视图", "已命名的视图", "Named Views", "I_DefinedViews", "视图定向 (2点)"),
                    GestureSlot.Cmd("右视图", "* 右", "* right", "I_StdRightView", "右视图 (3点)"),
                    GestureSlot.Cmd("全部适应", "全部适应", "Fit All In", "I_Reframe", "整屏显示全图 (4点)"),
                    GestureSlot.Cmd("缩放区域", "缩放区域", "Zoom Area", "I_ZoomIn", "局部放大 (5点)"),
                    GestureSlot.Cmd("仰视图", "* 仰", "* bottom", "I_StdBottomView", "仰视图 (6点)"),
                    GestureSlot.Cmd("背视图", "* 背", "* back", "I_StdBackView", "背视图 (7点)"),
                    GestureSlot.Cmd("平移", "平移", "Pan", "I_Translate", "视图平移 (8点)"),
                    GestureSlot.Cmd("左视图", "* 左", "* left", "I_StdLeftView", "左视图 (9点)"),
                    GestureSlot.Key("重做", "Ctrl+Y", "I_Redo", "重做 (10点)"),
                    GestureSlot.Cmd("正视图", "* 正", "* front", "I_StdFrontView", "正视图 (11点)")
                }
            });

            // 4. 工程图 (Drawing) — 12点起顺时针
            cfg.Wheels.Add(new ModeWheelConfig
            {
                ModeKey = "Drawing",
                DisplayName = "工程图",
                CenterIcon = "I_Drawing",
                Slots = new List<GestureSlot>
                {
                    GestureSlot.Cmd("尺寸", "尺寸", "Dimensions", "I_DrwDim", "工程图尺寸 (12点)"),
                    GestureSlot.Cmd("圆", "圆", "Circle", "I_CircleCtrRad", "绘制圆 (1点)"),
                    GestureSlot.Cmd("链式尺寸", "链式尺寸", "Chained Dimensions", "I_DrwDimChained", "尺寸链 (2点)"),
                    GestureSlot.Cmd("零件序号", "零件序号", "Balloon", "I_DrwBalloon", "零件序号 (3点)"),
                    GestureSlot.Cmd("矩形", "矩形", "Rectangle", "I_Rectangle", "矩形 (4点)"),
                    GestureSlot.Cmd("直线", "直线", "Line", "I_Line", "直线 (5点)"),
                    GestureSlot.Cmd("文本注释", "文本", "Text", "I_DrwText", "注释文本 (6点)"),
                    GestureSlot.Cmd("剖视图", "偏移剖视图", "Offset Section View", "I_DrwSectionView", "剖面视图 (7点)"),
                    GestureSlot.Cmd("局部视图", "详细信息", "Detail", "I_DrwDetailView", "局部放大视图 (8点)"),
                    GestureSlot.Cmd("孔/直径标注", "直径尺寸", "Diameter Dimensions", "I_DrwDimDiameterAll", "直径/孔标注 (9点)"),
                    GestureSlot.Cmd("物料清单", "物料清单", "Bill of Material", "I_DrwBOMCmd", "材料明细表 (10点)"),
                    GestureSlot.Cmd("正视图", "正视图", "Front View", "I_DrwFrontView", "模型正视图 (11点)")
                }
            });

            return cfg;
        }

        public static string GetConfigPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gestures_config.json");
        }

        public static AppConfig Load()
        {
            return LoadFrom(GetConfigPath(), true);
        }

        public static AppConfig LoadFrom(string path, bool createDefaultIfMissing)
        {
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    var ser = new JavaScriptSerializer();
                    var cfg = ser.Deserialize<AppConfig>(json);
                    if (cfg != null && cfg.Wheels != null && cfg.Wheels.Count >= 4)
                    {
                        if (cfg.DragThresholdPx < 6) cfg.DragThresholdPx = 14;
                        if (cfg.InnerRadiusPx < 24) cfg.InnerRadiusPx = 52;
                        if (cfg.OuterRadiusPx < 80) cfg.OuterRadiusPx = 148;
                        if (string.IsNullOrWhiteSpace(cfg.CatiaIconsDir) || !Directory.Exists(cfg.CatiaIconsDir))
                        {
                            string autoDir = DetectCatiaIconsDir();
                            if (!string.IsNullOrEmpty(autoDir)) cfg.CatiaIconsDir = autoDir;
                        }
                        return cfg;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log("Config load error: " + ex.Message);
            }

            if (!createDefaultIfMissing) return null;

            var def = CreateDefault();
            def.Save();
            return def;
        }

        public void Save()
        {
            SaveTo(GetConfigPath());
        }

        public void SaveTo(string path)
        {
            try
            {
                var ser = new JavaScriptSerializer();
                string raw = ser.Serialize(this);
                string pretty = PrettyJson(raw);
                File.WriteAllText(path, pretty, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Logger.Log("Config save error: " + ex.Message);
            }
        }

        private static string PrettyJson(string json)
        {
            var sb = new StringBuilder(json.Length * 2);
            bool inStr = false;
            int indent = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '"' && (i == 0 || json[i - 1] != '\\'))
                {
                    inStr = !inStr;
                    sb.Append(c);
                }
                else if (!inStr)
                {
                    if (c == '{' || c == '[')
                    {
                        sb.Append(c);
                        sb.AppendLine();
                        indent++;
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (c == '}' || c == ']')
                    {
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(new string(' ', indent * 2));
                        sb.Append(c);
                    }
                    else if (c == ',')
                    {
                        sb.Append(c);
                        sb.AppendLine();
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (c == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(c))
                    {
                        sb.Append(c);
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }

    public static class Logger
    {
        private static readonly object _lock = new object();
        public static string LogPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "catia_gestures.log"); }
        }

        public static void Log(string msg)
        {
            try
            {
                lock (_lock)
                {
                    string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + Environment.NewLine;
                    File.AppendAllText(LogPath, line, Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
