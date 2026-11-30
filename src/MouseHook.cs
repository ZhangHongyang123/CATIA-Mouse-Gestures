using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CatiaGestures
{
    /// <summary>
    /// Runs WH_MOUSE_LL and WH_KEYBOARD_LL on a dedicated high-priority Win32 message thread.
    /// Zero GDI+, zero COM, zero Process enumeration inside the hook => <0.02ms callback time,
    /// immune to Windows LowLevelHooksTimeout even with 1000Hz-8000Hz gaming mice!
    /// </summary>
    public class MouseHook : IDisposable
    {
        private readonly AppConfig _config;
        private readonly CatiaBridge _catia;
        private readonly WheelOverlay _overlay;
        private readonly Control _uiMarshalControl;

        private Thread _hookThread;
        private volatile uint _hookThreadId = 0;
        private IntPtr _mouseHookId = IntPtr.Zero;
        private IntPtr _keyHookId = IntPtr.Zero;
        private LowLevelProc _mouseProc;
        private LowLevelProc _keyProc;
        private volatile bool _disposed = false;

        private enum State { Idle, Pending, WheelActive, SwallowingUp }
        private volatile State _state = State.Idle;
        private Point _downPos;
        private Point _wheelCenter;
        private string _activeTrigger = "";
        private bool _inPreviewTest = false;
        private ModeWheelConfig _activeWheel = null;

        // SolidWorks-style 3D navigation state machine (MMB drag = Rotate, Ctrl+MMB drag = Pan, Wheel = Zoom)
        private enum SwNavState { None, MiddlePending, Rotating, Panning }
        private volatile SwNavState _swNav = SwNavState.None;
        private Point _midDownPos;
        private volatile bool _panCtrlSuppressed = false;
        private volatile ushort _panCtrlVk = 0;

        // Coalesced cursor updates so 1000Hz mouse moves NEVER flood the UI thread
        private volatile int _latestMoveX;
        private volatile int _latestMoveY;
        private int _moveUiPending = 0;

        // Dedicated async SendInput thread so WH_MOUSE_LL / WH_KEYBOARD_LL NEVER call SendInput synchronously!
        private readonly ConcurrentQueue<Action> _injectQueue = new ConcurrentQueue<Action>();
        private readonly AutoResetEvent _injectEvent = new AutoResetEvent(false);
        private Thread _injectThread;

        // Hook heartbeat for automatic watchdog self-healing
        private int _lastHookTick = Environment.TickCount;
        public int LastHookTick { get { return Volatile.Read(ref _lastHookTick); } }

        // Optional preview canvas handle (for testing wheel inside SettingsForm)
        public IntPtr PreviewTestHwnd { get; set; }
        public Func<string> PreviewModeProvider { get; set; }
        public event Action<GestureSlot> PreviewSlotTriggered;

        private static readonly IntPtr INJECTED_MAGIC = new IntPtr(0x43415447); // "CATG"

        public MouseHook(AppConfig config, CatiaBridge catia, WheelOverlay overlay, Control uiMarshalControl)
        {
            _config = config;
            _catia = catia;
            _overlay = overlay;
            _uiMarshalControl = uiMarshalControl;
            _mouseProc = MouseHookCallback;
            _keyProc = KeyHookCallback;
        }

        public void Install()
        {
            if (_hookThread != null && _hookThread.IsAlive) return;
            _disposed = false;
            Volatile.Write(ref _lastHookTick, Environment.TickCount);

            if (_injectThread == null || !_injectThread.IsAlive)
            {
                _injectThread = new Thread(InjectThreadLoop);
                _injectThread.IsBackground = true;
                _injectThread.Priority = ThreadPriority.AboveNormal;
                _injectThread.Name = "AsyncSendInputThread";
                _injectThread.Start();
            }

            _hookThread = new Thread(HookThreadLoop);
            _hookThread.IsBackground = true;
            _hookThread.Priority = ThreadPriority.AboveNormal;
            _hookThread.Name = "LowLevelMouseHookThread";
            _hookThread.Start();
        }

        private void EnqueueInject(Action act)
        {
            _injectQueue.Enqueue(act);
            _injectEvent.Set();
        }

        private void InjectThreadLoop()
        {
            while (!_disposed)
            {
                Action act;
                while (_injectQueue.TryDequeue(out act))
                {
                    try { act(); } catch { }
                }
                _injectEvent.WaitOne(200);
            }
        }

        public void Reinstall()
        {
            StopHookThread();
            _state = State.Idle;
            _swNav = SwNavState.None;
            _panCtrlSuppressed = false;
            _activeTrigger = "";
            MarshalUi(() => _overlay.HideWheel());
            Install();
            Logger.Log("Hooks reinstalled manually.");
        }

        private void HookThreadLoop()
        {
            _hookThreadId = GetCurrentThreadId();
            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                IntPtr hMod = GetModuleHandle(curModule.ModuleName);
                _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
                _keyHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, hMod, 0);
            }
            Logger.Log("Dedicated HookThread started (tid=" + _hookThreadId + ", mouse=" + _mouseHookId + ", key=" + _keyHookId + ")");

            MSG msg;
            while (!_disposed && GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            if (_mouseHookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHookId);
                _mouseHookId = IntPtr.Zero;
            }
            if (_keyHookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_keyHookId);
                _keyHookId = IntPtr.Zero;
            }
            _hookThreadId = 0;
        }

        private IntPtr KeyHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                KBDLLHOOKSTRUCT kinfo = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                if (kinfo.dwExtraInfo == INJECTED_MAGIC)
                    return CallNextHookEx(_keyHookId, nCode, wParam, lParam);

                int msg = wParam.ToInt32();
                int vk = (int)kinfo.vkCode;

                // While SW-Panning (Ctrl+MMB), keep Ctrl invisible to CATIA so key-repeat never switches CATIA to Zoom!
                if (_swNav == SwNavState.Panning && _panCtrlSuppressed && (vk == VK_LCONTROL || vk == VK_RCONTROL || vk == VK_CONTROL))
                {
                    if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                    {
                        return (IntPtr)1; // swallow Ctrl auto-repeat while panning
                    }
                    if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                    {
                        _panCtrlSuppressed = false; // user physically released Ctrl
                        return (IntPtr)1;
                    }
                }

                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    if (vk == 0x1B) // ESC
                    {
                        if (_swNav == SwNavState.Rotating)
                        {
                            _swNav = SwNavState.None;
                            EnqueueInject(() => SendMouseEvent(MOUSEEVENTF_RIGHTUP, 0));
                        }
                        if (_state == State.WheelActive)
                        {
                            _state = State.SwallowingUp;
                            _activeWheel = null;
                            MarshalUi(() => _overlay.HideWheel());
                            return (IntPtr)1;
                        }
                    }
                }
            }
            return CallNextHookEx(_keyHookId, nCode, wParam, lParam);
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            Volatile.Write(ref _lastHookTick, Environment.TickCount);

            if (nCode < 0 || !_config.Enabled)
                return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);

            MSLLHOOKSTRUCT info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
            if (info.dwExtraInfo == INJECTED_MAGIC)
                return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);

            int msg = wParam.ToInt32();
            Point pt = new Point(info.pt.x, info.pt.y);
            string trig = _config.TriggerMode ?? "RightDrag";

            // Self-heal SwNavState if physical middle button is no longer held (e.g. missed WM_MBUTTONUP)
            if (_swNav != SwNavState.None && msg != WM_MBUTTONDOWN && msg != WM_MBUTTONUP && !IsKeyDown(VK_MBUTTON))
            {
                if (_swNav == SwNavState.Rotating)
                    EnqueueInject(() => SendMouseEvent(MOUSEEVENTF_RIGHTUP, 0));
                _swNav = SwNavState.None;
                _panCtrlSuppressed = false;
            }

            // Safety 1: if Middle button pressed during RightDrag Pending (<14px), immediately hand off to CATIA!
            if (msg == WM_MBUTTONDOWN && _state == State.Pending && _activeTrigger == "RightDrag")
            {
                _state = State.Idle;
                _activeTrigger = "";
                EnqueueInject(() => SendMouseEvent(MOUSEEVENTF_RIGHTDOWN, 0));
                return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
            }

            // ============ SolidWorks-style 3D Navigation (Wheel Zoom, MMB Rotate, Ctrl+MMB Pan) ============
            if (_config.SwNavigationEnabled && _state == State.Idle)
            {
                if (msg == WM_MOUSEWHEEL && _swNav == SwNavState.None)
                {
                    // Hold Shift+Wheel to pass through native CATIA wheel behavior if ever needed
                    if (!IsKeyDown(VK_SHIFT) && CatiaBridge.IsCatiaViewportUnderCursor(pt.X, pt.Y))
                    {
                        short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                        if (delta != 0)
                        {
                            // SW default: Wheel Up (delta > 0) = Zoom Out (-1), Wheel Down (delta < 0) = Zoom In (+1)
                            int steps = (delta > 0) ? -1 : 1;
                            if (_config.SwZoomInvert) steps = -steps;
                            _catia.RequestZoom(steps);
                            return (IntPtr)1;
                        }
                    }
                }
                else if (msg == WM_MBUTTONDOWN)
                {
                    if (_swNav == SwNavState.Rotating)
                    {
                        EnqueueInject(() => SendMouseEvent(MOUSEEVENTF_RIGHTUP, 0));
                        _swNav = SwNavState.None;
                    }
                    if (CatiaBridge.IsCatiaViewportUnderCursor(pt.X, pt.Y))
                    {
                        if (IsKeyDown(VK_CONTROL))
                        {
                            // CATIA treats Ctrl+MMB as Zoom, and plain MMB as Pan!
                            // Release Ctrl first, wait 5ms so CATIA processes Ctrl UP cleanly, then press MMB => 100% native Pan!
                            ushort ctrlVk = IsKeyDown(VK_RCONTROL) ? (ushort)VK_RCONTROL : (ushort)VK_LCONTROL;
                            _swNav = SwNavState.Panning;
                            _panCtrlSuppressed = true;
                            _panCtrlVk = ctrlVk;
                            EnqueueInject(() =>
                            {
                                SendKeyEvent(ctrlVk, true);
                                Thread.Sleep(5);
                                SendMouseEvent(MOUSEEVENTF_MIDDLEDOWN, 0);
                            });
                            return (IntPtr)1;
                        }
                        else
                        {
                            // MMB drag (>=3px) => inject RMB down to enter native CATIA MMB+RMB Rotate!
                            // Short MMB click (<3px) => preserves native CATIA Re-center on point!
                            _swNav = SwNavState.MiddlePending;
                            _midDownPos = pt;
                        }
                    }
                    return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                }
                else if (msg == WM_MOUSEMOVE && _swNav == SwNavState.MiddlePending)
                {
                    int dx = pt.X - _midDownPos.X;
                    int dy = pt.Y - _midDownPos.Y;
                    if (dx * dx + dy * dy >= 9) // 3px threshold
                    {
                        if (IsKeyDown(VK_CONTROL))
                        {
                            ushort ctrlVk = IsKeyDown(VK_RCONTROL) ? (ushort)VK_RCONTROL : (ushort)VK_LCONTROL;
                            _swNav = SwNavState.Panning;
                            _panCtrlSuppressed = true;
                            _panCtrlVk = ctrlVk;
                            EnqueueInject(() => SendKeyEvent(ctrlVk, true));
                        }
                        else
                        {
                            _swNav = SwNavState.Rotating;
                            EnqueueInject(() => SendMouseEvent(MOUSEEVENTF_RIGHTDOWN, 0));
                        }
                    }
                    return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                }
                else if (msg == WM_MBUTTONUP && _swNav != SwNavState.None)
                {
                    SwNavState prev = _swNav;
                    _swNav = SwNavState.None;
                    if (prev == SwNavState.Rotating)
                    {
                        // Release RMB strictly BEFORE MMB off the hook thread so CATIA never pops up a context menu!
                        EnqueueInject(() => SendTwoMouseEvents(MOUSEEVENTF_RIGHTUP, MOUSEEVENTF_MIDDLEUP));
                        return (IntPtr)1;
                    }
                    if (prev == SwNavState.Panning && _panCtrlSuppressed)
                    {
                        ushort ctrlVk = _panCtrlVk;
                        _panCtrlSuppressed = false;
                        // Release MMB first, then restore Ctrl state after 5ms since user is still holding Ctrl physically
                        EnqueueInject(() =>
                        {
                            SendMouseEvent(MOUSEEVENTF_MIDDLEUP, 0);
                            Thread.Sleep(5);
                            SendKeyEvent(ctrlVk, false);
                        });
                        return (IntPtr)1;
                    }
                    _panCtrlSuppressed = false;
                    return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                }
            }

            // Handle trigger button DOWN
            if (IsTriggerDown(msg, info.mouseData, trig))
            {
                if (_swNav != SwNavState.None)
                    return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                // Self-heal: if a previous UP event was lost (e.g. UAC/modal/window switch), reset cleanly!
                if (_state != State.Idle)
                {
                    _state = State.Idle;
                    _activeWheel = null;
                    MarshalUi(() => _overlay.HideWheel());
                }

                bool isPreview;
                if (IsTargetActiveFast(pt, out isPreview))
                {
                    if (trig == "RightDrag" || trig == "AltRightDrag")
                    {
                        if (IsKeyDown(VK_MBUTTON) || IsKeyDown(VK_LBUTTON))
                            return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                        if (trig == "AltRightDrag" && !IsKeyDown(VK_MENU))
                            return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                        if (CatiaBridge.IsPopupMenuWindowUnderCursor(pt.X, pt.Y))
                            return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                    }

                    _state = State.Pending;
                    _downPos = pt;
                    _activeTrigger = trig;
                    _inPreviewTest = isPreview;
                    return (IntPtr)1;
                }
            }
            // Handle MOUSE MOVE while Pending or WheelActive
            else if (msg == WM_MOUSEMOVE)
            {
                if (_state == State.Pending)
                {
                    double dx = pt.X - _downPos.X;
                    double dy = pt.Y - _downPos.Y;
                    if ((dx * dx + dy * dy) >= (_config.DragThresholdPx * _config.DragThresholdPx))
                    {
                        bool preview = _inPreviewTest;
                        string modeKey = (preview && PreviewModeProvider != null)
                            ? PreviewModeProvider()
                            : _catia.GetEffectiveMode();
                        ModeWheelConfig wheel = _config.GetWheel(modeKey);
                        if (wheel != null && wheel.Slots != null && wheel.Slots.Count > 0)
                        {
                            _activeWheel = wheel;
                            _wheelCenter = WheelOverlay.ComputeClampedCenter(_downPos, _config.OuterRadiusPx);
                            _state = State.WheelActive;

                            Point centerCopy = _wheelCenter;
                            Point curCopy = pt;
                            string badge = preview
                                ? "试滑预览"
                                : (!string.Equals(_config.ForceMode, "Auto", StringComparison.OrdinalIgnoreCase)
                                    ? "手动锁定"
                                    : (_catia.IsConnected ? "自动识别" : "窗口识别"));

                            MarshalUi(() => _overlay.ShowAt(centerCopy, curCopy, wheel, badge));
                        }
                    }
                }
                else if (_state == State.WheelActive)
                {
                    // Synchronous pure-math SweepTrigger check (0.001ms, ZERO race condition!)
                    ModeWheelConfig wheel = _activeWheel;
                    if (_config.SweepTrigger && wheel != null && wheel.Slots != null && wheel.Slots.Count > 0)
                    {
                        double dx = pt.X - _wheelCenter.X;
                        double dy = pt.Y - _wheelCenter.Y;
                        double triggerR = _config.OuterRadiusPx + _config.SweepRadiusOffsetPx;
                        if ((dx * dx + dy * dy) >= (triggerR * triggerR))
                        {
                            int sec = WheelOverlay.ComputeSectorMath(_wheelCenter, pt, _config.InnerRadiusPx, wheel.Slots.Count);
                            if (sec >= 0 && sec < wheel.Slots.Count)
                            {
                                GestureSlot slot = wheel.Slots[sec];
                                bool preview = _inPreviewTest;
                                _state = State.SwallowingUp;
                                _activeWheel = null;
                                MarshalUi(() => _overlay.HideWheel());
                                FireSlot(slot, preview);
                                return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                            }
                        }
                    }

                    // Coalesce high-frequency mouse moves (1000Hz -> smooth UI repaint, NEVER queues up!)
                    _latestMoveX = pt.X;
                    _latestMoveY = pt.Y;
                    if (Interlocked.Exchange(ref _moveUiPending, 1) == 0)
                    {
                        MarshalUi(() =>
                        {
                            Interlocked.Exchange(ref _moveUiPending, 0);
                            if (_state == State.WheelActive)
                            {
                                _overlay.UpdateCursor(new Point(_latestMoveX, _latestMoveY));
                            }
                        });
                    }
                }
            }
            // Handle trigger button UP
            else if (_state != State.Idle && IsTriggerUp(msg, info.mouseData, _activeTrigger))
            {
                if (_state == State.Pending)
                {
                    string finishedTrig = _activeTrigger;
                    _state = State.Idle;
                    _activeTrigger = "";
                    EnqueueInject(() => ReplayClick(finishedTrig));
                    return (IntPtr)1;
                }
                else if (_state == State.WheelActive)
                {
                    ModeWheelConfig wheel = _activeWheel;
                    Point centerCopy = _wheelCenter;
                    bool preview = _inPreviewTest;

                    _state = State.Idle;
                    _activeTrigger = "";
                    _activeWheel = null;

                    MarshalUi(() => _overlay.HideWheel());

                    if (wheel != null && wheel.Slots != null && wheel.Slots.Count > 0)
                    {
                        int sec = WheelOverlay.ComputeSectorMath(centerCopy, pt, _config.InnerRadiusPx, wheel.Slots.Count);
                        if (sec >= 0 && sec < wheel.Slots.Count)
                        {
                            FireSlot(wheel.Slots[sec], preview);
                        }
                    }
                    return (IntPtr)1;
                }
                else if (_state == State.SwallowingUp)
                {
                    _state = State.Idle;
                    _activeTrigger = "";
                    return (IntPtr)1;
                }
            }

            return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
        }

        private void FireSlot(GestureSlot slot, bool isPreview)
        {
            if (slot == null || slot.IsEmpty) return;
            if (isPreview)
            {
                var h = PreviewSlotTriggered;
                if (h != null) h(slot);
                return;
            }
            _catia.ExecuteSlot(slot);
        }

        private bool IsTargetActiveFast(Point pt, out bool isPreview)
        {
            isPreview = false;
            IntPtr prevHwnd = PreviewTestHwnd;
            if (prevHwnd != IntPtr.Zero && IsWindowVisible(prevHwnd))
            {
                RECT r;
                if (GetWindowRect(prevHwnd, out r) &&
                    pt.X >= r.Left && pt.X <= r.Right && pt.Y >= r.Top && pt.Y <= r.Bottom &&
                    GetForegroundWindow() == GetAncestor(prevHwnd, 2))
                {
                    isPreview = true;
                    return true;
                }
            }
            return CatiaBridge.IsCatiaForegroundFast();
        }

        private static bool IsTriggerDown(int msg, uint mouseData, string trig)
        {
            if (trig == "RightDrag" || trig == "AltRightDrag")
                return msg == WM_RBUTTONDOWN;
            if (trig == "XButton1Drag")
                return msg == WM_XBUTTONDOWN && ((mouseData >> 16) == 1);
            if (trig == "XButton2Drag")
                return msg == WM_XBUTTONDOWN && ((mouseData >> 16) == 2);
            return false;
        }

        private static bool IsTriggerUp(int msg, uint mouseData, string trig)
        {
            if (trig == "RightDrag" || trig == "AltRightDrag")
                return msg == WM_RBUTTONUP;
            if (trig == "XButton1Drag")
                return msg == WM_XBUTTONUP && ((mouseData >> 16) == 1);
            if (trig == "XButton2Drag")
                return msg == WM_XBUTTONUP && ((mouseData >> 16) == 2);
            return false;
        }

        private static void ReplayClick(string trig)
        {
            if (trig == "RightDrag" || trig == "AltRightDrag")
            {
                SendMouseEvent(MOUSEEVENTF_RIGHTDOWN, 0);
                SendMouseEvent(MOUSEEVENTF_RIGHTUP, 0);
            }
            else if (trig == "XButton1Drag")
            {
                SendMouseEvent(MOUSEEVENTF_XDOWN, 1);
                SendMouseEvent(MOUSEEVENTF_XUP, 1);
            }
            else if (trig == "XButton2Drag")
            {
                SendMouseEvent(MOUSEEVENTF_XDOWN, 2);
                SendMouseEvent(MOUSEEVENTF_XUP, 2);
            }
        }

        private void MarshalUi(Action act)
        {
            try
            {
                if (_uiMarshalControl != null && _uiMarshalControl.IsHandleCreated && !_uiMarshalControl.IsDisposed)
                {
                    _uiMarshalControl.BeginInvoke(act);
                }
            }
            catch { }
        }

        private void StopHookThread()
        {
            _disposed = true;
            _injectEvent.Set();
            uint tid = _hookThreadId;
            if (tid != 0)
            {
                PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
            if (_hookThread != null && _hookThread.IsAlive)
            {
                try { _hookThread.Join(500); } catch { }
            }
            if (_injectThread != null && _injectThread.IsAlive)
            {
                try { _injectThread.Join(300); } catch { }
            }
            _hookThread = null;
            _injectThread = null;
        }

        public void Dispose()
        {
            StopHookThread();
        }

        // ============ Win32 P/Invoke ============
        private const int WH_MOUSE_LL = 14;
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_QUIT = 0x0012;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_MBUTTONUP = 0x0208;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_XBUTTONDOWN = 0x020B;
        private const int WM_XBUTTONUP = 0x020C;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private const int VK_LBUTTON = 0x01;
        private const int VK_MBUTTON = 0x04;
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_LCONTROL = 0xA2;
        private const int VK_RCONTROL = 0xA3;
        private const int VK_MENU = 0x12;

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_XDOWN = 0x0080;
        private const uint MOUSEEVENTF_XUP = 0x0100;

        private delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData, flags, time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode, scanCode, flags, time;
            public IntPtr dwExtraInfo;
        }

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

        private static bool IsKeyDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        private static void SendMouseEvent(uint flags, uint mouseData)
        {
            INPUT[] inp = new INPUT[1];
            inp[0].type = INPUT_MOUSE;
            inp[0].U.mi.dwFlags = flags;
            inp[0].U.mi.mouseData = mouseData;
            inp[0].U.mi.dwExtraInfo = INJECTED_MAGIC;
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendTwoMouseEvents(uint flags1, uint flags2)
        {
            INPUT[] inp = new INPUT[2];
            inp[0].type = INPUT_MOUSE;
            inp[0].U.mi.dwFlags = flags1;
            inp[0].U.mi.dwExtraInfo = INJECTED_MAGIC;
            inp[1].type = INPUT_MOUSE;
            inp[1].U.mi.dwFlags = flags2;
            inp[1].U.mi.dwExtraInfo = INJECTED_MAGIC;
            SendInput(2, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendKeyEvent(ushort vk, bool keyUp)
        {
            INPUT[] inp = new INPUT[1];
            inp[0].type = INPUT_KEYBOARD;
            inp[0].U.ki.wVk = vk;
            inp[0].U.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
            inp[0].U.ki.dwExtraInfo = INJECTED_MAGIC;
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendKeyAndMouse(ushort vk, bool keyUp, uint mouseFlags)
        {
            INPUT[] inp = new INPUT[2];
            inp[0].type = INPUT_KEYBOARD;
            inp[0].U.ki.wVk = vk;
            inp[0].U.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
            inp[0].U.ki.dwExtraInfo = INJECTED_MAGIC;
            inp[1].type = INPUT_MOUSE;
            inp[1].U.mi.dwFlags = mouseFlags;
            inp[1].U.mi.dwExtraInfo = INJECTED_MAGIC;
            SendInput(2, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendMouseAndKey(uint mouseFlags, ushort vk, bool keyUp)
        {
            INPUT[] inp = new INPUT[2];
            inp[0].type = INPUT_MOUSE;
            inp[0].U.mi.dwFlags = mouseFlags;
            inp[0].U.mi.dwExtraInfo = INJECTED_MAGIC;
            inp[1].type = INPUT_KEYBOARD;
            inp[1].U.ki.wVk = vk;
            inp[1].U.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
            inp[1].U.ki.dwExtraInfo = INJECTED_MAGIC;
            SendInput(2, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);
    }
}
