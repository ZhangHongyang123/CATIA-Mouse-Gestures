using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace CatiaGestures
{
    public class IconCache : IDisposable
    {
        private readonly Dictionary<string, Bitmap> _cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        private string _iconsDir;

        public IconCache(string iconsDir)
        {
            _iconsDir = iconsDir ?? "";
        }

        public void SetIconsDir(string dir)
        {
            if (!string.Equals(_iconsDir, dir ?? "", StringComparison.OrdinalIgnoreCase))
            {
                _iconsDir = dir ?? "";
                Clear();
            }
        }

        public Bitmap GetIcon(string iconName)
        {
            if (string.IsNullOrWhiteSpace(iconName)) return null;
            Bitmap cached;
            if (_cache.TryGetValue(iconName, out cached)) return cached;

            Bitmap loaded = LoadTransparentCatiaBmp(iconName);
            _cache[iconName] = loaded;
            return loaded;
        }

        private Bitmap LoadTransparentCatiaBmp(string iconName)
        {
            if (string.IsNullOrWhiteSpace(_iconsDir)) return null;

            string file = iconName.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ||
                          iconName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(_iconsDir, iconName)
                : Path.Combine(_iconsDir, iconName + ".bmp");

            if (!File.Exists(file))
            {
                string pngTry = Path.Combine(_iconsDir, iconName + ".png");
                if (File.Exists(pngTry)) file = pngTry;
                else return null;
            }

            try
            {
                using (var src = new Bitmap(file))
                {
                    int w = src.Width;
                    int h = src.Height;
                    var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(dst))
                    {
                        g.DrawImage(src, 0, 0, w, h);
                    }

                    // If PNG already has transparency, return directly
                    if (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        return dst;

                    // CATIA V5 normal BMP icons use #C0C0C0 (192,192,192) as transparent background.
                    // Flood-fill from all 4 outer edges so interior gray metallic shading stays solid!
                    Color bg = dst.GetPixel(0, 0);
                    bool looksLikeCatiaBg = IsNearColor(bg, 192, 192, 192, 12) ||
                                            IsNearColor(bg, 255, 0, 255, 12);
                    if (looksLikeCatiaBg)
                    {
                        bool[,] visited = new bool[w, h];
                        var q = new Queue<Point>();

                        for (int x = 0; x < w; x++)
                        {
                            TryEnqueue(dst, x, 0, bg, visited, q);
                            TryEnqueue(dst, x, h - 1, bg, visited, q);
                        }
                        for (int y = 0; y < h; y++)
                        {
                            TryEnqueue(dst, 0, y, bg, visited, q);
                            TryEnqueue(dst, w - 1, y, bg, visited, q);
                        }

                        int[] dx = { 1, -1, 0, 0 };
                        int[] dy = { 0, 0, 1, -1 };
                        while (q.Count > 0)
                        {
                            Point p = q.Dequeue();
                            dst.SetPixel(p.X, p.Y, Color.FromArgb(0, 0, 0, 0));
                            for (int i = 0; i < 4; i++)
                            {
                                int nx = p.X + dx[i];
                                int ny = p.Y + dy[i];
                                if (nx >= 0 && nx < w && ny >= 0 && ny < h && !visited[nx, ny])
                                {
                                    TryEnqueue(dst, nx, ny, bg, visited, q);
                                }
                            }
                        }
                    }

                    return dst;
                }
            }
            catch (Exception ex)
            {
                Logger.Log("Icon load failed (" + iconName + "): " + ex.Message);
                return null;
            }
        }

        private static void TryEnqueue(Bitmap bmp, int x, int y, Color bg, bool[,] visited, Queue<Point> q)
        {
            if (visited[x, y]) return;
            Color c = bmp.GetPixel(x, y);
            if (IsNearColor(c, bg.R, bg.G, bg.B, 10))
            {
                visited[x, y] = true;
                q.Enqueue(new Point(x, y));
            }
        }

        private static bool IsNearColor(Color c, int r, int g, int b, int tol)
        {
            return Math.Abs(c.R - r) <= tol &&
                   Math.Abs(c.G - g) <= tol &&
                   Math.Abs(c.B - b) <= tol;
        }

        public void Clear()
        {
            foreach (var kv in _cache)
            {
                if (kv.Value != null)
                {
                    try { kv.Value.Dispose(); } catch { }
                }
            }
            _cache.Clear();
        }

        public void Dispose()
        {
            Clear();
        }
    }
}
