using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CatiaGestures
{
    public static class WheelRenderer
    {
        private static Bitmap _cachedShadowRing;
        private static int _cachedSize;
        private static float _cachedInnerR;
        private static float _cachedOuterR;
        private static int _cachedCount;

        private static Bitmap GetStaticBackdrop(int size, float innerR, float outerR, int count)
        {
            if (_cachedShadowRing != null &&
                _cachedSize == size &&
                Math.Abs(_cachedInnerR - innerR) < 0.1f &&
                Math.Abs(_cachedOuterR - outerR) < 0.1f &&
                _cachedCount == count)
            {
                return _cachedShadowRing;
            }

            if (_cachedShadowRing != null)
            {
                try { _cachedShadowRing.Dispose(); } catch { }
            }

            var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            float cx = size / 2f;
            float cy = size / 2f;
            float sweep = 360f / count;

            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                // Soft outer drop shadow
                for (int i = 5; i >= 1; i--)
                {
                    float pad = i * 2.2f;
                    int alpha = 10 + (6 - i) * 6;
                    using (var sb = new SolidBrush(Color.FromArgb(alpha, 15, 23, 42)))
                    {
                        g.FillEllipse(sb, cx - outerR - pad, cy - outerR - pad + 2f, (outerR + pad) * 2f, (outerR + pad) * 2f);
                    }
                }

                // Outer frosted ring
                using (var ringPath = new GraphicsPath())
                {
                    ringPath.AddEllipse(cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    ringPath.AddEllipse(cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
                    using (var bg = new SolidBrush(Color.FromArgb(238, 247, 249, 252)))
                    {
                        g.FillPath(bg, ringPath);
                    }
                }

                // Divider lines
                using (var divPen = new Pen(Color.FromArgb(145, 168, 180, 198), 1.0f))
                {
                    for (int i = 0; i < count; i++)
                    {
                        double rad = (-90.0 + i * sweep - sweep / 2.0) * Math.PI / 180.0;
                        float x1 = cx + (float)(Math.Cos(rad) * innerR);
                        float y1 = cy + (float)(Math.Sin(rad) * innerR);
                        float x2 = cx + (float)(Math.Cos(rad) * outerR);
                        float y2 = cy + (float)(Math.Sin(rad) * outerR);
                        g.DrawLine(divPen, x1, y1, x2, y2);
                    }
                }

                // Outer crisp border
                using (var outerPen = new Pen(Color.FromArgb(220, 152, 166, 186), 1.4f))
                {
                    g.DrawEllipse(outerPen, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                }
            }

            _cachedShadowRing = bmp;
            _cachedSize = size;
            _cachedInnerR = innerR;
            _cachedOuterR = outerR;
            _cachedCount = count;
            return bmp;
        }

        public static void DrawWheel(
            Graphics g,
            float cx,
            float cy,
            float innerR,
            float outerR,
            ModeWheelConfig wheel,
            IconCache icons,
            int activeSector,
            PointF? cursorRel,
            string subBadge,
            bool drawShadow)
        {
            if (wheel == null || wheel.Slots == null || wheel.Slots.Count == 0) return;
            int count = wheel.Slots.Count;
            float sweep = 360f / count;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            if (drawShadow)
            {
                int size = (int)Math.Ceiling((outerR + 20f) * 2f);
                Bitmap backdrop = GetStaticBackdrop(size, innerR, outerR, count);
                g.DrawImageUnscaled(backdrop, (int)Math.Round(cx - size / 2f), (int)Math.Round(cy - size / 2f));
            }
            else
            {
                // Direct draw for settings preview canvas
                using (var ringPath = new GraphicsPath())
                {
                    ringPath.AddEllipse(cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    ringPath.AddEllipse(cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
                    using (var bg = new SolidBrush(Color.FromArgb(238, 247, 249, 252)))
                        g.FillPath(bg, ringPath);
                }
                using (var divPen = new Pen(Color.FromArgb(145, 168, 180, 198), 1.0f))
                {
                    for (int i = 0; i < count; i++)
                    {
                        double rad = (-90.0 + i * sweep - sweep / 2.0) * Math.PI / 180.0;
                        g.DrawLine(divPen,
                            cx + (float)(Math.Cos(rad) * innerR), cy + (float)(Math.Sin(rad) * innerR),
                            cx + (float)(Math.Cos(rad) * outerR), cy + (float)(Math.Sin(rad) * outerR));
                    }
                }
                using (var outerPen = new Pen(Color.FromArgb(220, 152, 166, 186), 1.4f))
                    g.DrawEllipse(outerPen, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
            }

            // Active sector highlight
            if (activeSector >= 0 && activeSector < count)
            {
                float startDeg = -90f + activeSector * sweep - sweep / 2f;
                using (var secPath = CreateAnnulusSector(cx, cy, innerR, outerR, startDeg, sweep))
                using (var hiBrush = new SolidBrush(Color.FromArgb(245, 206, 229, 255)))
                {
                    g.FillPath(hiBrush, secPath);
                }

                // Re-draw adjacent divider edges cleanly over highlight
                using (var divPen = new Pen(Color.FromArgb(170, 120, 162, 224), 1.0f))
                {
                    double r1 = startDeg * Math.PI / 180.0;
                    double r2 = (startDeg + sweep) * Math.PI / 180.0;
                    g.DrawLine(divPen, cx + (float)(Math.Cos(r1) * innerR), cy + (float)(Math.Sin(r1) * innerR),
                                       cx + (float)(Math.Cos(r1) * outerR), cy + (float)(Math.Sin(r1) * outerR));
                    g.DrawLine(divPen, cx + (float)(Math.Cos(r2) * innerR), cy + (float)(Math.Sin(r2) * innerR),
                                       cx + (float)(Math.Cos(r2) * outerR), cy + (float)(Math.Sin(r2) * outerR));
                }

                using (var rimPen = new Pen(Color.FromArgb(255, 37, 122, 253), 3.4f))
                {
                    g.DrawArc(rimPen, cx - outerR + 1.5f, cy - outerR + 1.5f, (outerR - 1.5f) * 2f, (outerR - 1.5f) * 2f, startDeg, sweep);
                }
            }

            // Center circle background
            using (var centerBrush = new SolidBrush(Color.FromArgb(246, 255, 255, 255)))
            {
                g.FillEllipse(centerBrush, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
            }
            using (var innerPen = new Pen(activeSector >= 0 ? Color.FromArgb(220, 66, 139, 250) : Color.FromArgb(200, 156, 170, 190), 1.4f))
            {
                g.DrawEllipse(innerPen, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
            }

            // Draw all 12 sector icons
            float midR = (innerR + outerR) * 0.50f;
            float iconSize = Math.Max(22f, Math.Min(32f, (outerR - innerR) * 0.36f));

            for (int i = 0; i < count; i++)
            {
                GestureSlot slot = wheel.Slots[i];
                double rad = (-90.0 + i * sweep) * Math.PI / 180.0;
                float ix = cx + (float)(Math.Cos(rad) * midR);
                float iy = cy + (float)(Math.Sin(rad) * midR);

                bool isAct = (i == activeSector);
                float sz = isAct ? iconSize * 1.15f : iconSize;

                if (slot.IsEmpty)
                {
                    using (var dotB = new SolidBrush(Color.FromArgb(110, 148, 163, 184)))
                        g.FillEllipse(dotB, ix - 2.5f, iy - 2.5f, 5f, 5f);
                    continue;
                }

                Bitmap bmp = icons != null ? icons.GetIcon(slot.Icon) : null;
                if (bmp != null)
                {
                    var oldInterp = g.InterpolationMode;
                    g.InterpolationMode = (sz <= 26f) ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                    g.DrawImage(bmp, ix - sz / 2f, iy - sz / 2f, sz, sz);
                    g.InterpolationMode = oldInterp;
                }
                else
                {
                    using (var fb = new SolidBrush(isAct ? Color.FromArgb(255, 37, 122, 253) : Color.FromArgb(220, 100, 116, 139)))
                    using (var fnt = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
                    {
                        string shortTxt = string.IsNullOrEmpty(slot.Label) ? (i + 1).ToString() : slot.Label.Substring(0, Math.Min(2, slot.Label.Length));
                        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString(shortTxt, fnt, fb, new RectangleF(ix - 18, iy - 12, 36, 24), sf);
                    }
                }
            }

            // Center circle content
            var centerSf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter
            };

            if (activeSector >= 0 && activeSector < count)
            {
                GestureSlot actSlot = wheel.Slots[activeSector];
                if (actSlot.IsEmpty)
                {
                    using (var modeFont = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular))
                    using (var modeBrush = new SolidBrush(Color.FromArgb(170, 100, 116, 139)))
                        g.DrawString("未配置", modeFont, modeBrush, new RectangleF(cx - innerR + 4, cy - 10f, (innerR - 4) * 2f, 20f), centerSf);
                }
                else
                {
                    Bitmap actBmp = icons != null ? icons.GetIcon(actSlot.Icon) : null;
                    if (actBmp != null)
                        g.DrawImage(actBmp, cx - 12f, cy - innerR * 0.56f, 24f, 24f);

                    float fontSize = (actSlot.Label != null && actSlot.Label.Length >= 5) ? 8.2f : 9.4f;
                    using (var lblFont = new Font("Microsoft YaHei UI", fontSize, FontStyle.Bold))
                    using (var lblBrush = new SolidBrush(Color.FromArgb(255, 18, 68, 168)))
                        g.DrawString(actSlot.Label, lblFont, lblBrush, new RectangleF(cx - innerR + 4, cy - 2, (innerR - 4) * 2f, 24f), centerSf);

                    using (var subFont = new Font("Microsoft YaHei UI", 7.2f, FontStyle.Regular))
                    using (var subBrush = new SolidBrush(Color.FromArgb(180, 90, 108, 135)))
                        g.DrawString(wheel.DisplayName, subFont, subBrush, new RectangleF(cx - innerR + 4, cy + 18f, (innerR - 4) * 2f, 16f), centerSf);
                }
            }
            else
            {
                Bitmap modeBmp = icons != null ? icons.GetIcon(wheel.CenterIcon) : null;
                if (modeBmp != null)
                    g.DrawImage(modeBmp, cx - 12f, cy - innerR * 0.58f, 24f, 24f);

                using (var modeFont = new Font("Microsoft YaHei UI", 10.2f, FontStyle.Bold))
                using (var modeBrush = new SolidBrush(Color.FromArgb(255, 30, 41, 59)))
                    g.DrawString(wheel.DisplayName, modeFont, modeBrush, new RectangleF(cx - innerR + 4, cy - 2f, (innerR - 4) * 2f, 22f), centerSf);

                if (!string.IsNullOrEmpty(subBadge))
                {
                    using (var subFont = new Font("Microsoft YaHei UI", 7.0f, FontStyle.Regular))
                    using (var subBrush = new SolidBrush(Color.FromArgb(170, 100, 116, 139)))
                        g.DrawString(subBadge, subFont, subBrush, new RectangleF(cx - innerR + 4, cy + 18f, (innerR - 4) * 2f, 15f), centerSf);
                }
            }

            // Directional pointer line
            if (cursorRel.HasValue)
            {
                float dx = cursorRel.Value.X;
                float dy = cursorRel.Value.Y;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                if (dist > 6f)
                {
                    float ux = dx / dist;
                    float uy = dy / dist;
                    float rDot = Math.Min(dist, outerR - 4f);
                    float px = cx + ux * Math.Min(dist, innerR);
                    float py = cy + uy * Math.Min(dist, innerR);
                    using (var rayPen = new Pen(Color.FromArgb(115, 37, 122, 253), 2.0f))
                    {
                        rayPen.EndCap = LineCap.Round;
                        g.DrawLine(rayPen, cx + ux * 4f, cy + uy * 4f, cx + ux * rDot, cy + uy * rDot);
                    }
                    using (var dotBrush = new SolidBrush(Color.FromArgb(230, 37, 122, 253)))
                    {
                        g.FillEllipse(dotBrush, px - 3.5f, py - 3.5f, 7f, 7f);
                    }
                }
            }
        }

        public static GraphicsPath CreateAnnulusSector(float cx, float cy, float innerR, float outerR, float startAngle, float sweepAngle)
        {
            var path = new GraphicsPath();
            path.AddArc(cx - outerR, cy - outerR, outerR * 2f, outerR * 2f, startAngle, sweepAngle);
            path.AddArc(cx - innerR, cy - innerR, innerR * 2f, innerR * 2f, startAngle + sweepAngle, -sweepAngle);
            path.CloseFigure();
            return path;
        }
    }

    public class WheelOverlay : Form
    {
        private readonly AppConfig _config;
        private readonly IconCache _icons;
        private ModeWheelConfig _wheel;
        private int _activeSector = -1;
        private Point _centerScreen;
        private Point _cursorScreen;
        private string _subBadge = "自动识别";
        private bool _isVisible = false;
        private readonly Stopwatch _renderClock = Stopwatch.StartNew();
        private long _lastRenderMs = -100;

        private const int SHADOW_PAD = 20;

        public Point CenterScreen { get { return _centerScreen; } }
        public int ActiveSector { get { return _activeSector; } }
        public ModeWheelConfig CurrentWheel { get { return _wheel; } }
        public bool IsWheelVisible { get { return _isVisible; } }

        public WheelOverlay(AppConfig config, IconCache icons)
        {
            _config = config;
            _icons = icons;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Size = new Size(340, 340);

            IntPtr h = Handle; // ensure handle exists immediately
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 | 0x00000020 | 0x00000008 | 0x00000080 | 0x08000000;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) // WM_MOUSEACTIVATE
            {
                m.Result = (IntPtr)3; // MA_NOACTIVATE
                return;
            }
            base.WndProc(ref m);
        }

        public static Point ComputeClampedCenter(Point originScreen, int outerRadius)
        {
            Rectangle scr = Screen.FromPoint(originScreen).Bounds;
            int cx = Math.Max(scr.Left + outerRadius + 8, Math.Min(scr.Right - outerRadius - 8, originScreen.X));
            int cy = Math.Max(scr.Top + outerRadius + 8, Math.Min(scr.Bottom - outerRadius - 8, originScreen.Y));
            return new Point(cx, cy);
        }

        public static int ComputeSectorMath(Point center, Point cursor, int innerRadius, int slotCount)
        {
            if (slotCount <= 0) return -1;
            double dx = cursor.X - center.X;
            double dy = cursor.Y - center.Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < innerRadius) return -1;

            double deg = Math.Atan2(dx, -dy) * 180.0 / Math.PI;
            if (deg < 0) deg += 360.0;

            double sweep = 360.0 / slotCount;
            int idx = (int)Math.Floor(((deg + sweep / 2.0) % 360.0) / sweep);
            if (idx < 0) idx = 0;
            if (idx >= slotCount) idx = slotCount - 1;
            return idx;
        }

        public void ShowAt(Point clampedCenter, Point currentCursorScreen, ModeWheelConfig wheel, string subBadge)
        {
            _wheel = wheel;
            _subBadge = subBadge ?? "";
            _cursorScreen = currentCursorScreen;
            _centerScreen = clampedCenter;

            int radius = _config.OuterRadiusPx;
            int totalSize = (radius + SHADOW_PAD) * 2;
            int winLeft = _centerScreen.X - totalSize / 2;
            int winTop = _centerScreen.Y - totalSize / 2;

            _activeSector = ComputeSectorMath(_centerScreen, currentCursorScreen, _config.InnerRadiusPx, wheel.Slots.Count);
            RenderLayered(winLeft, winTop, totalSize);
            _lastRenderMs = _renderClock.ElapsedMilliseconds;

            if (!_isVisible)
            {
                ShowWindow(Handle, SW_SHOWNOACTIVATE);
                SetWindowPos(Handle, HWND_TOPMOST, winLeft, winTop, totalSize, totalSize,
                    SWP_NOACTIVATE | SWP_SHOWWINDOW);
                _isVisible = true;
            }
        }

        public void UpdateCursor(Point cursorScreen)
        {
            if (!_isVisible || _wheel == null) return;
            _cursorScreen = cursorScreen;
            int newSector = ComputeSectorMath(_centerScreen, cursorScreen, _config.InnerRadiusPx, _wheel.Slots.Count);
            long now = _renderClock.ElapsedMilliseconds;

            // Instant repaint if sector changed; otherwise cap ray repaint at ~60fps (16ms)
            if (newSector == _activeSector && (now - _lastRenderMs) < 16)
                return;

            _activeSector = newSector;
            _lastRenderMs = now;

            int totalSize = (_config.OuterRadiusPx + SHADOW_PAD) * 2;
            int winLeft = _centerScreen.X - totalSize / 2;
            int winTop = _centerScreen.Y - totalSize / 2;
            RenderLayered(winLeft, winTop, totalSize);
        }

        public void HideWheel()
        {
            if (_isVisible)
            {
                ShowWindow(Handle, SW_HIDE);
                _isVisible = false;
                _activeSector = -1;
            }
        }

        private void RenderLayered(int winLeft, int winTop, int size)
        {
            using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    float c = size / 2f;
                    PointF rel = new PointF(_cursorScreen.X - _centerScreen.X, _cursorScreen.Y - _centerScreen.Y);
                    WheelRenderer.DrawWheel(
                        g, c, c,
                        _config.InnerRadiusPx, _config.OuterRadiusPx,
                        _wheel, _icons, _activeSector, rel, _subBadge, true);
                }
                ApplyLayeredBitmap(bmp, winLeft, winTop);
            }
        }

        private void ApplyLayeredBitmap(Bitmap bmp, int x, int y)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;

            try
            {
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);

                SIZE sz = new SIZE { cx = bmp.Width, cy = bmp.Height };
                POINT ptSrc = new POINT { x = 0, y = 0 };
                POINT ptDst = new POINT { x = x, y = y };
                BLENDFUNCTION blend = new BLENDFUNCTION
                {
                    BlendOp = 0,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = 1
                };

                UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref sz, memDc, ref ptSrc, 0, ref blend, 2);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
                if (hBitmap != IntPtr.Zero)
                {
                    SelectObject(memDc, oldBitmap);
                    DeleteObject(hBitmap);
                }
                DeleteDC(memDc);
            }
        }

        private const int SW_HIDE = 0;
        private const int SW_SHOWNOACTIVATE = 4;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    }
}
