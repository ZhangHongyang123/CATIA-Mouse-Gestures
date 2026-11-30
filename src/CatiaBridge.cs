using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CatiaGestures
{
    public class CatiaBridge : IDisposable
    {
        private readonly AppConfig _config;
        private readonly Thread _staThread;
        private readonly AutoResetEvent _workEvent = new AutoResetEvent(false);
        private readonly ConcurrentQueue<Action> _queue = new ConcurrentQueue<Action>();
        private volatile bool _disposed = false;

        private object _catiaObj = null;
        private volatile bool _connected = false;
        private volatile string _workbenchId = "";
        private volatile string _activeDocName = "";
        private volatile string _detectedMode = "Part";
        private volatile string _lastStatus = "等待 CATIA V5...";
        private DateTime _lastPollUtc = DateTime.MinValue;
        private int _pendingZoomSteps = 0;

        public static readonly IntPtr INJECTED_MAGIC = new IntPtr(0x43415447); // "CATG"

        public bool IsConnected { get { return _connected; } }
        public string WorkbenchId { get { return _workbenchId; } }
        public string ActiveDocName { get { return _activeDocName; } }
        public string DetectedMode { get { return _detectedMode; } }
        public string LastStatus { get { return _lastStatus; } }

        public event Action StatusChanged;

        public CatiaBridge(AppConfig config)
        {
            _config = config;
            _staThread = new Thread(StaLoop);
            _staThread.IsBackground = true;
            _staThread.SetApartmentState(ApartmentState.STA);
            _staThread.Name = "CatiaComStaThread";
            _staThread.Start();
        }

        public string GetEffectiveMode()
        {
            if (!string.IsNullOrEmpty(_config.ForceMode) &&
                !string.Equals(_config.ForceMode, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                return _config.ForceMode;
            }
            return _detectedMode;
        }

        public void RequestRefresh()
        {
            _queue.Enqueue(() => PollCatia(true));
            _workEvent.Set();
        }

        /// <summary>
        /// Coalesced smooth zoom request safe to call from WH_MOUSE_LL (&lt;0.001ms).
        /// steps &gt; 0 zooms in, steps &lt; 0 zooms out.
        /// </summary>
        public void RequestZoom(int steps)
        {
            if (steps == 0) return;
            Interlocked.Add(ref _pendingZoomSteps, steps);
            _workEvent.Set();
        }

        public void ExecuteSlot(GestureSlot slot, Action<string> onResult = null)
        {
            if (slot == null) return;
            _queue.Enqueue(() =>
            {
                string msg = ExecuteSlotInternal(slot);
                Logger.Log("EXEC [" + slot.Label + "] -> " + msg);
                _lastStatus = msg;
                NotifyStatus();
                if (onResult != null)
                {
                    try { onResult(msg); } catch { }
                }
            });
            _workEvent.Set();
        }

        private void StaLoop()
        {
            while (!_disposed)
            {
                int zoomSteps = Interlocked.Exchange(ref _pendingZoomSteps, 0);
                if (zoomSteps != 0)
                {
                    try { ExecuteZoom(zoomSteps); }
                    catch (Exception ex) { Logger.Log("Zoom error: " + ex.Message); }
                }

                Action act;
                while (_queue.TryDequeue(out act))
                {
                    try { act(); }
                    catch (Exception ex) { Logger.Log("STA action error: " + ex.Message); }
                }

                // Poll CATIA state every ~320ms when CATIA is foreground, or every 2000ms otherwise
                IntPtr fgHwnd;
                string fgTitle;
                bool isCatiaFg = IsCatiaForeground(out fgHwnd, out fgTitle);
                double intervalMs = isCatiaFg ? 180.0 : 2000.0;
                if ((DateTime.UtcNow - _lastPollUtc).TotalMilliseconds >= intervalMs)
                {
                    PollCatia(false, fgTitle, isCatiaFg);
                    _lastPollUtc = DateTime.UtcNow;
                }

                _workEvent.WaitOne(80);
            }

            ReleaseCom();
        }

        private bool EnsureConnected()
        {
            if (_catiaObj != null)
            {
                try
                {
                    // Light probe
                    object cap = InvokeGet(_catiaObj, "Caption");
                    if (cap != null)
                    {
                        _connected = true;
                        return true;
                    }
                }
                catch
                {
                    ReleaseCom();
                }
            }

            try
            {
                _catiaObj = Marshal.GetActiveObject("CATIA.Application");
                _connected = (_catiaObj != null);
                if (_connected)
                {
                    Logger.Log("Connected to CATIA.Application via COM!");
                    _lastStatus = "已连接 CATIA V5";
                    NotifyStatus();
                }
                return _connected;
            }
            catch
            {
                _connected = false;
                return false;
            }
        }

        private void ReleaseCom()
        {
            if (_catiaObj != null)
            {
                try { Marshal.ReleaseComObject(_catiaObj); } catch { }
                _catiaObj = null;
            }
            _connected = false;
        }

        private void PollCatia(bool forceLog, string fgTitle = "", bool isCatiaFg = false)
        {
            string prevMode = _detectedMode;
            string prevWb = _workbenchId;
            bool prevConn = _connected;

            if (EnsureConnected())
            {
                string wb = "";
                string docName = "";
                try
                {
                    object wbObj = InvokeMethod(_catiaObj, "GetWorkbenchId");
                    if (wbObj != null) wb = wbObj.ToString();
                }
                catch { }

                try
                {
                    object doc = InvokeGet(_catiaObj, "ActiveDocument");
                    if (doc != null)
                    {
                        object n = InvokeGet(doc, "Name");
                        if (n != null) docName = n.ToString();
                        try { Marshal.ReleaseComObject(doc); } catch { }
                    }
                }
                catch { }

                _workbenchId = wb;
                _activeDocName = docName;
                _detectedMode = ResolveMode(wb, docName, fgTitle);
                if (forceLog)
                {
                    Logger.Log("Poll: connected=true wb=" + wb + " doc=" + docName + " mode=" + _detectedMode);
                }
            }
            else
            {
                _workbenchId = "";
                if (isCatiaFg && !string.IsNullOrEmpty(fgTitle))
                {
                    _detectedMode = ResolveMode("", fgTitle, fgTitle);
                }
                if (forceLog)
                {
                    Logger.Log("Poll: connected=false (CATIA not running or COM unavailable)");
                }
            }

            if (prevMode != _detectedMode || prevWb != _workbenchId || prevConn != _connected)
            {
                if (_connected)
                    Logger.Log("State: wb=" + _workbenchId + " mode=" + _detectedMode + " doc=" + _activeDocName);
                NotifyStatus();
            }
        }

        private static string ResolveMode(string wb, string docName, string windowTitle)
        {
            string w = (wb ?? "").ToLowerInvariant();
            string d = ((docName ?? "") + " " + (windowTitle ?? "")).ToLowerInvariant();

            // 1. Sketcher ALWAYS has highest priority (in CATIA V5R21 Sketcher ID is "CS0WKS"!)
            if (w == "cs0wks" || w.Contains("cs0wks") || w.Contains("sketch") || w.Contains("dys"))
                return "Sketch";

            // 2. Drafting / Drawing ("Drw", "DrwBG", "DRWFRAME", "DRWBGFRAME", "DrwCalloutWB")
            if (w.Contains("drw") || w.Contains("draft") || d.Contains(".catdrawing"))
                return "Drawing";

            // 3. Assembly / Product / DMU ("Assembly", "PRDWorkshop", "PrsConfiguration", etc.)
            if (w.Contains("assembly") || w.Contains("asm") || w.Contains("prdworkshop") ||
                w.Contains("prsconfiguration") || w.Contains("product") || w.Contains("dmu") ||
                d.Contains(".catproduct"))
                return "Assembly";

            // 4. Part Design / GSD / Wireframe / Sheetmetal (default: "PrtCfg", "CATShapeDesignWorkbench", etc.)
            return "Part";
        }

        private string ExecuteSlotInternal(GestureSlot slot)
        {
            if (slot == null || slot.IsEmpty)
                return "空槽位（已忽略）";

            if (string.Equals(slot.ActionType, "hotkey", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(slot.Hotkey))
            {
                bool ok = SendHotkey(slot.Hotkey);
                return ok ? ("已发送快捷键: " + slot.Hotkey) : ("快捷键解析失败: " + slot.Hotkey);
            }

            string primary = _config.PreferChineseCommand
                ? (!string.IsNullOrWhiteSpace(slot.CommandZh) ? slot.CommandZh : slot.CommandEn)
                : (!string.IsNullOrWhiteSpace(slot.CommandEn) ? slot.CommandEn : slot.CommandZh);
            string secondary = _config.PreferChineseCommand ? slot.CommandEn : slot.CommandZh;

            if (string.IsNullOrWhiteSpace(primary))
                return "未配置命令";

            if (!EnsureConnected())
            {
                return "未连接到 CATIA COM（请确认 CATIA V5 已打开且与本工具权限一致）";
            }

            try
            {
                InvokeMethod(_catiaObj, "StartCommand", primary);
                return "已执行命令: " + primary;
            }
            catch (Exception ex1)
            {
                Logger.Log("StartCommand(" + primary + ") failed: " + ex1.Message);
                if (!string.IsNullOrWhiteSpace(secondary) && secondary != primary)
                {
                    try
                    {
                        InvokeMethod(_catiaObj, "StartCommand", secondary);
                        return "已执行备用命令: " + secondary;
                    }
                    catch (Exception ex2)
                    {
                        Logger.Log("StartCommand(" + secondary + ") failed: " + ex2.Message);
                        return "执行失败: " + primary + " (" + ex2.Message + ")";
                    }
                }
                return "执行失败: " + primary + " (" + ex1.Message + ")";
            }
        }

        private void NotifyStatus()
        {
            var h = StatusChanged;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        private static object InvokeGet(object target, string prop)
        {
            return target.GetType().InvokeMember(prop, BindingFlags.GetProperty, null, target, null);
        }

        private static void InvokeSet(object target, string prop, object val)
        {
            target.GetType().InvokeMember(prop, BindingFlags.SetProperty, null, target, new[] { val });
        }

        private static object InvokeMethod(object target, string method, params object[] args)
        {
            return target.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, target, args);
        }

        private bool _loggedZoomMode = false;

        private void ExecuteZoom(int steps)
        {
            // Clamp burst steps to avoid extreme single-frame jumps
            if (steps > 6) steps = 6;
            if (steps < -6) steps = -6;

            if (TryComZoom(steps))
            {
                if (!_loggedZoomMode)
                {
                    _loggedZoomMode = true;
                    Logger.Log("SW-NAV: Zoom using CATIA COM Viewpoint.Zoom (smooth mode)");
                }
                return;
            }

            if (!_loggedZoomMode)
            {
                _loggedZoomMode = true;
                Logger.Log("SW-NAV: Zoom using native MMB+RMB fallback");
            }
            // Fallback when a modal/dialog temporarily blocks CATIA COM
            NativeMouseZoom(steps);
        }

        private bool TryComZoom(int steps)
        {
            if (!EnsureConnected() || _catiaObj == null) return false;
            try
            {
                object win = InvokeGet(_catiaObj, "ActiveWindow");
                if (win == null) return false;
                object viewer = InvokeGet(win, "ActiveViewer");
                if (viewer == null) return false;

                object vp = null;
                try { vp = InvokeGet(viewer, "Viewpoint3D"); } catch { }
                if (vp == null)
                {
                    try { vp = InvokeGet(viewer, "Viewpoint2D"); } catch { }
                }
                if (vp == null) return false;

                double curZoom = Convert.ToDouble(InvokeGet(vp, "Zoom"));
                double factor = Math.Pow(1.16, steps);
                double nextZoom = curZoom * factor;
                if (nextZoom < 1e-6) nextZoom = 1e-6;
                if (nextZoom > 1e6) nextZoom = 1e6;

                InvokeSet(vp, "Zoom", nextZoom);
                InvokeMethod(viewer, "Update");
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void NativeMouseZoom(int steps)
        {
            // CATIA native zoom gesture: Hold MMB -> click RMB -> drag up (ZoomIn) / down (ZoomOut) -> release MMB
            POINT orig;
            bool gotPos = GetCursorPos(out orig);
            int dy = -steps * 22; // negative dy = drag up = Zoom In; positive dy = drag down = Zoom Out

            SendMouseInput(MOUSEEVENTF_MIDDLEDOWN, 0, 0);
            SendMouseInput(MOUSEEVENTF_RIGHTDOWN, 0, 0);
            SendMouseInput(MOUSEEVENTF_RIGHTUP, 0, 0);
            Thread.Sleep(12);
            SendMouseInput(MOUSEEVENTF_MOVE, 0, dy);
            Thread.Sleep(12);
            SendMouseInput(MOUSEEVENTF_MIDDLEUP, 0, 0);

            if (gotPos)
            {
                SetCursorPos(orig.X, orig.Y);
            }
        }

        private static void SendMouseInput(uint flags, int dx, int dy)
        {
            INPUT[] inp = new INPUT[1];
            inp[0].type = INPUT_MOUSE;
            inp[0].U.mi.dx = dx;
            inp[0].U.mi.dy = dy;
            inp[0].U.mi.dwFlags = flags;
            inp[0].U.mi.dwExtraInfo = INJECTED_MAGIC;
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        public void Dispose()
        {
            _disposed = true;
            _workEvent.Set();
            try { _staThread.Join(500); } catch { }
            _workEvent.Dispose();
        }

        // ============ Win32 Foreground & Hotkey Helpers ============

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private static IntPtr _cachedFgHwnd = IntPtr.Zero;
        private static bool _cachedFgIsCatia = false;
        private static bool _cachedFgIsDialog = false;

        /// <summary>
        /// Ultra-fast, zero-allocation foreground check safe to call inside WH_MOUSE_LL!
        /// </summary>
        public static bool IsCatiaForegroundFast()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            if (hwnd == _cachedFgHwnd) return _cachedFgIsCatia;

            bool isCatia = false;
            bool isDialog = false;
            try
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid != 0)
                {
                    IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                    if (hProc != IntPtr.Zero)
                    {
                        try
                        {
                            var sb = new StringBuilder(260);
                            uint sz = (uint)sb.Capacity;
                            if (QueryFullProcessImageName(hProc, 0, sb, ref sz))
                            {
                                string path = sb.ToString();
                                isCatia = path.EndsWith("\\CNEXT.exe", StringComparison.OrdinalIgnoreCase);
                            }
                        }
                        finally
                        {
                            CloseHandle(hProc);
                        }
                    }
                }
                if (isCatia)
                {
                    var clsSb = new StringBuilder(64);
                    GetClassName(hwnd, clsSb, clsSb.Capacity);
                    string cls = clsSb.ToString();
                    isDialog = (cls == "#32770" || cls == "#32768");
                }
            }
            catch { }

            _cachedFgHwnd = hwnd;
            _cachedFgIsCatia = isCatia;
            _cachedFgIsDialog = isDialog;
            return isCatia;
        }

        public static bool IsCatiaForeground(out IntPtr hwnd, out string title)
        {
            hwnd = GetForegroundWindow();
            title = "";
            if (!IsCatiaForegroundFast()) return false;
            try
            {
                var sb = new StringBuilder(256);
                GetWindowText(hwnd, sb, sb.Capacity);
                title = sb.ToString();
                return true;
            }
            catch
            {
                return true;
            }
        }

        public static bool IsPopupMenuWindowUnderCursor(int x, int y)
        {
            POINT pt = new POINT { X = x, Y = y };
            IntPtr h = WindowFromPoint(pt);
            if (h == IntPtr.Zero) return false;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, cls.Capacity);
            return cls.ToString() == "#32768"; // Win32 popup menu
        }

        /// <summary>
        /// Zero-blocking check safe to call inside WH_MOUSE_LL (NO WindowFromPoint / WM_NCHITTEST!).
        /// Returns true when CATIA is foreground and cursor is in the 3D/2D viewport area.
        /// </summary>
        public static bool IsCatiaViewportUnderCursor(int x, int y)
        {
            if (!IsCatiaForegroundFast()) return false;
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;

            RECT r;
            if (!GetWindowRect(fg, out r)) return false;

            if (_cachedFgIsDialog)
            {
                // Foreground is a CATIA dialog (e.g. Pad Definition or Tools->Options).
                // If cursor is INSIDE the dialog, do NOT intercept wheel/MMB so lists & spinboxes scroll normally.
                // If cursor is OUTSIDE the dialog (over the 3D viewport behind it), allow SW zoom/rotate!
                bool insideDialog = (x >= r.Left && x <= r.Right && y >= r.Top && y <= r.Bottom);
                return !insideDialog;
            }

            // Main CATIA frame is foreground: exclude titlebar/menubar top band and statusbar bottom band
            return (x >= r.Left && x <= r.Right && y >= r.Top + 56 && y <= r.Bottom - 26);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT pt);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int X, int Y);

        private const uint INPUT_MOUSE = 0;
        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;

        // SendInput for Hotkeys
        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx, dy;
            public uint mouseData, dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk, wScan;
            public uint dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        public static bool SendHotkey(string combo)
        {
            if (string.IsNullOrWhiteSpace(combo)) return false;
            string[] parts = combo.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            var mods = new List<ushort>();
            ushort mainVk = 0;

            foreach (var raw in parts)
            {
                string p = raw.Trim().ToUpperInvariant();
                if (p == "CTRL" || p == "CONTROL") mods.Add(0x11);
                else if (p == "ALT") mods.Add(0x12);
                else if (p == "SHIFT") mods.Add(0x10);
                else mainVk = ParseVk(p);
            }

            if (mainVk == 0) return false;

            var inputs = new List<INPUT>();
            foreach (ushort m in mods) inputs.Add(MakeKey(m, false));
            inputs.Add(MakeKey(mainVk, false));
            inputs.Add(MakeKey(mainVk, true));
            for (int i = mods.Count - 1; i >= 0; i--) inputs.Add(MakeKey(mods[i], true));

            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
            return true;
        }

        private static INPUT MakeKey(ushort vk, bool up)
        {
            var inp = new INPUT { type = INPUT_KEYBOARD };
            inp.U.ki = new KEYBDINPUT
            {
                wVk = vk,
                dwFlags = up ? KEYEVENTF_KEYUP : 0
            };
            return inp;
        }

        private static ushort ParseVk(string key)
        {
            if (key.Length == 1)
            {
                char c = key[0];
                if (c >= 'A' && c <= 'Z') return (ushort)c;
                if (c >= '0' && c <= '9') return (ushort)c;
            }
            if (key.StartsWith("F"))
            {
                int fn;
                if (int.TryParse(key.Substring(1), out fn) && fn >= 1 && fn <= 24)
                    return (ushort)(0x6F + fn); // VK_F1 = 0x70
            }
            switch (key)
            {
                case "ESC":
                case "ESCAPE": return 0x1B;
                case "ENTER":
                case "RETURN": return 0x0D;
                case "SPACE": return 0x20;
                case "TAB": return 0x09;
                case "DEL":
                case "DELETE": return 0x2E;
                case "BACKSPACE": return 0x08;
            }
            return 0;
        }
    }
}
