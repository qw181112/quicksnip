using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuickSnip
{
    static class UiHelper
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const int MDT_EFFECTIVE_DPI = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(NativePoint pt, uint dwFlags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        public static float GetDpiScale(Control fallbackControl, Point screenPoint)
        {
            try
            {
                NativePoint pt = new NativePoint();
                pt.X = screenPoint.X;
                pt.Y = screenPoint.Y;
                IntPtr hMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                if (hMon != IntPtr.Zero)
                {
                    uint dpiX;
                    uint dpiY;
                    if (GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out dpiX, out dpiY) == 0 && dpiX >= 96)
                    {
                        return dpiX / 96f;
                    }
                }
            }
            catch
            {
            }

            if (fallbackControl != null)
            {
                try
                {
                    uint winDpi = GetDpiForWindow(fallbackControl.Handle);
                    if (winDpi >= 96)
                    {
                        return winDpi / 96f;
                    }
                }
                catch
                {
                }

                try
                {
                    using (Graphics g = fallbackControl.CreateGraphics())
                    {
                        if (g.DpiX >= 96f)
                        {
                            return g.DpiX / 96f;
                        }
                    }
                }
                catch
                {
                }
            }

            return 1f;
        }

        public static float GetPrimaryScreenDpiScale(Control fallbackControl)
        {
            Rectangle primaryBounds = Screen.PrimaryScreen.Bounds;
            Point center = new Point(primaryBounds.Left + primaryBounds.Width / 2, primaryBounds.Top + primaryBounds.Height / 2);
            return GetDpiScale(fallbackControl, center);
        }

        public static void EnableDarkTitleBar(IntPtr handle)
        {
            try
            {
                int useDark = 1;
                if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
                }
            }
            catch
            {
            }
        }

        public static GraphicsPath CreateRoundedRect(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0 || rect.Width <= 0 || rect.Height <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;

            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    static class Program
    {
        private static Mutex _mutex;

        [STAThread]
        static void Main()
        {
            bool createdNew;
            _mutex = new Mutex(true, "QuickSnip_SingleInstance_Mutex_v1", out createdNew);
            if (!createdNew)
            {
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                try
                {
                    MessageBox.Show("發生未預期的錯誤：" + e.Exception.Message, "QuickSnip", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch
                {
                }
            };

            try
            {
                using (TrayApplicationContext context = new TrayApplicationContext())
                {
                    Application.Run(context);
                }
            }
            finally
            {
                if (_mutex != null)
                {
                    _mutex.ReleaseMutex();
                    _mutex.Dispose();
                }
            }
        }
    }

    class HotkeyWindow : NativeWindow, IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID_NORMAL = 9001;
        private const int HOTKEY_ID_LONG = 9002;
        private const int HOTKEY_ID_FULLPAGE = 9003;
        private const uint MOD_NONE = 0x0000;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_SHIFT = 0x0004;
        private const uint VK_F1 = 0x70;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public event EventHandler NormalHotkeyPressed;
        public event EventHandler LongHotkeyPressed;
        public event EventHandler FullPageHotkeyPressed;
        public bool IsNormalRegistered { get; private set; }
        public bool IsLongRegistered { get; private set; }
        public bool IsFullPageRegistered { get; private set; }

        public HotkeyWindow()
        {
            CreateParams cp = new CreateParams();
            CreateHandle(cp);
            IsNormalRegistered = RegisterHotKey(Handle, HOTKEY_ID_NORMAL, MOD_NONE, VK_F1);
            IsLongRegistered = RegisterHotKey(Handle, HOTKEY_ID_LONG, MOD_SHIFT, VK_F1);
            IsFullPageRegistered = RegisterHotKey(Handle, HOTKEY_ID_FULLPAGE, MOD_ALT, VK_F1);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_ID_NORMAL)
                {
                    EventHandler handler = NormalHotkeyPressed;
                    if (handler != null) handler(this, EventArgs.Empty);
                }
                else if (id == HOTKEY_ID_LONG)
                {
                    EventHandler handler = LongHotkeyPressed;
                    if (handler != null) handler(this, EventArgs.Empty);
                }
                else if (id == HOTKEY_ID_FULLPAGE)
                {
                    EventHandler handler = FullPageHotkeyPressed;
                    if (handler != null) handler(this, EventArgs.Empty);
                }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (IsNormalRegistered)
            {
                UnregisterHotKey(Handle, HOTKEY_ID_NORMAL);
                IsNormalRegistered = false;
            }
            if (IsLongRegistered)
            {
                UnregisterHotKey(Handle, HOTKEY_ID_LONG);
                IsLongRegistered = false;
            }
            if (IsFullPageRegistered)
            {
                UnregisterHotKey(Handle, HOTKEY_ID_FULLPAGE);
                IsFullPageRegistered = false;
            }
            DestroyHandle();
        }
    }

    // 自動滾動長截圖與高速像素比對拼接引擎
    static class LongCaptureEngine
    {
        private const uint MOUSEEVENTF_WHEEL = 0x0800;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const byte VK_CONTROL_KEY = 0x11;
        private const byte VK_HOME_KEY = 0x24;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_RBUTTON = 0x02;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out WinRect lpRect);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out WinRect pvAttribute, int cbAttribute);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static void ClearKeyStates()
        {
            GetAsyncKeyState(VK_ESCAPE);
            GetAsyncKeyState(VK_RBUTTON);
        }

        private static bool IsStopKeyPressed()
        {
            return ((GetAsyncKeyState(VK_ESCAPE) & 0x8001) != 0) ||
                   ((GetAsyncKeyState(VK_RBUTTON) & 0x8001) != 0);
        }

        private static Bitmap CaptureRegion(Rectangle screenRect)
        {
            Bitmap bmp = new Bitmap(screenRect.Width, screenRect.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(screenRect.Left, screenRect.Top, 0, 0, screenRect.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        private static byte[] ExtractRgbBytes(Bitmap bmp, out int stride)
        {
            Rectangle rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                stride = data.Stride;
                byte[] buffer = new byte[stride * bmp.Height];
                Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);
                return buffer;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        // 計算畫面真正發生變化的像素比例（對純白底網頁也很敏感，只有極少數局部跳動才視為沒捲動）
        private static double ComputeChangedPixelRatio(byte[] a, byte[] b, int width, int height, int stride)
        {
            int xStart = (int)(width * 0.06);
            int xEnd = (int)(width * 0.88);
            int yStart = (int)(height * 0.10);
            int yEnd = (int)(height * 0.90);
            int stepX = Math.Max(2, width / 140);
            int stepY = Math.Max(2, height / 100);

            int changed = 0;
            int total = 0;
            for (int y = yStart; y < yEnd; y += stepY)
            {
                int rowOff = y * stride;
                for (int x = xStart; x < xEnd; x += stepX)
                {
                    int idx = rowOff + x * 4;
                    int diff = Math.Abs(a[idx] - b[idx]) + Math.Abs(a[idx + 1] - b[idx + 1]) + Math.Abs(a[idx + 2] - b[idx + 2]);
                    if (diff > 15) changed++;
                    total++;
                }
            }
            return total > 0 ? (double)changed / total : 0.0;
        }

        private static int FindScrollAreaTop(byte[] prev, byte[] curr, int width, int height, int stride)
        {
            int xStart = (int)(width * 0.06);
            int xEnd = (int)(width * 0.86);
            int stepX = Math.Max(4, (xEnd - xStart) / 60);
            int maxScanY = (int)(height * 0.48);
            int lastStaticContentY = 0;
            int movedStreak = 0;

            for (int y = 0; y < maxScanY; y += 4)
            {
                int rowOff = y * stride;
                long diffSum = 0;
                long contrastSum = 0;
                int samples = 0;
                int prevGray = -1;
                int contrastCount = 0;
                for (int x = xStart; x < xEnd; x += stepX)
                {
                    int idx = rowOff + x * 4;
                    diffSum += Math.Abs(prev[idx] - curr[idx]) + Math.Abs(prev[idx + 1] - curr[idx + 1]) + Math.Abs(prev[idx + 2] - curr[idx + 2]);
                    samples += 3;

                    int gray = (prev[idx] + prev[idx + 1] + prev[idx + 2]) / 3;
                    if (prevGray >= 0)
                    {
                        contrastSum += Math.Abs(gray - prevGray);
                        contrastCount++;
                    }
                    prevGray = gray;
                }
                double rowDiff = samples > 0 ? (double)diffSum / samples : 0.0;
                double rowContrast = contrastCount > 0 ? (double)contrastSum / contrastCount : 0.0;

                if (rowDiff >= 2.5)
                {
                    movedStreak++;
                    if (movedStreak >= 3)
                    {
                        return lastStaticContentY > 0 ? Math.Min(lastStaticContentY + 6, maxScanY) : 0;
                    }
                }
                else
                {
                    movedStreak = 0;
                    if (rowContrast >= 2.5)
                    {
                        lastStaticContentY = y;
                    }
                }
            }
            return 0;
        }

        private static int FindScrollShift(byte[] prev, byte[] curr, int width, int height, int stride, out double bestDiff, int minShift = 6)
        {
            bestDiff = double.MaxValue;
            if (height < 60 || width < 40) return -1;

            int scrollTop = FindScrollAreaTop(prev, curr, width, height, stride);
            int scrollableH = height - scrollTop;
            if (scrollableH < 50) return -1;

            int xStart = (int)(width * 0.06);
            int xEnd = (int)(width * 0.84);
            if (xEnd <= xStart + 20) xEnd = Math.Max(xStart + 1, width - 4);
            int fastStepX = Math.Max(4, (xEnd - xStart) / 48);
            int denseStepX = Math.Max(2, (xEnd - xStart) / 96);

            int maxShift = Math.Min(scrollableH - 36, (int)(scrollableH * 0.75));
            if (maxShift <= minShift) return -1;

            // 粗搜收集多個最佳候選位移，避免高留白頁面因稀疏取樣誤選次佳解
            const int maxCandidates = 6;
            int[] candShifts = new int[maxCandidates];
            double[] candDiffs = new double[maxCandidates];
            for (int c = 0; c < maxCandidates; c++)
            {
                candShifts[c] = -1;
                candDiffs[c] = double.MaxValue;
            }

            // 逐像素 (shift += 1) 搜尋整個重疊區，避免跳過真實位移（例如 400px）而誤中倍數卡片高度
            for (int shift = minShift; shift <= maxShift; shift++)
            {
                int ovTop = scrollTop + shift + 4;
                int ovBottom = height - 4;
                int ovH = ovBottom - ovTop;
                if (ovH < 24) continue;
                int stepY = Math.Max(2, ovH / 40);

                double diff = MeasureStripDiff(prev, curr, stride, xStart, xEnd, fastStepX, ovTop, ovBottom, stepY, shift);

                // 若與既有候選點距離 < 4px，僅保留較佳者；否則取代目前最差候選點
                int nearIdx = -1;
                int worstIdx = 0;
                for (int c = 0; c < maxCandidates; c++)
                {
                    if (candShifts[c] >= 0 && Math.Abs(candShifts[c] - shift) < 4)
                    {
                        nearIdx = c;
                        break;
                    }
                    if (candDiffs[c] > candDiffs[worstIdx])
                    {
                        worstIdx = c;
                    }
                }
                if (nearIdx >= 0)
                {
                    if (diff < candDiffs[nearIdx])
                    {
                        candShifts[nearIdx] = shift;
                        candDiffs[nearIdx] = diff;
                    }
                }
                else if (diff < candDiffs[worstIdx])
                {
                    candShifts[worstIdx] = shift;
                    candDiffs[worstIdx] = diff;
                }
            }

            int bestShift = -1;
            bestDiff = double.MaxValue;

            // 針對所有粗搜候選位移的 ±2 範圍進行高密度精搜
            for (int c = 0; c < maxCandidates; c++)
            {
                if (candShifts[c] <= 0) continue;
                int refineMin = Math.Max(minShift, candShifts[c] - 2);
                int refineMax = Math.Min(maxShift, candShifts[c] + 2);
                for (int shift = refineMin; shift <= refineMax; shift++)
                {
                    int ovTop = scrollTop + shift + 4;
                    int ovBottom = height - 4;
                    int ovH = ovBottom - ovTop;
                    if (ovH < 24) continue;
                    int stepY = Math.Max(1, ovH / 80);

                    double diff = MeasureStripDiff(prev, curr, stride, xStart, xEnd, denseStepX, ovTop, ovBottom, stepY, shift);
                    if (diff < bestDiff)
                    {
                        bestDiff = diff;
                        bestShift = shift;
                    }
                }
            }

            if (bestShift > 0)
            {
                // 確認全域重疊區的吻合度優於原地未動 (shift=0)
                int zTop = scrollTop + 4;
                int zBottom = height - 4;
                int zStepY = Math.Max(2, (zBottom - zTop) / 40);
                double zeroDiff = MeasureStripDiff(prev, curr, stride, xStart, xEnd, denseStepX, zTop, zBottom, zStepY, 0);
                if (bestDiff >= zeroDiff)
                {
                    return -1;
                }
                // 小位移 (<30px) 須顯著優於原地未動，防止局部游標或動畫雜訊誤判
                if (bestShift < 30 && bestDiff >= zeroDiff * 0.55)
                {
                    return -1;
                }
            }

            return bestShift;
        }

        private static double MeasureStripDiff(
            byte[] prev, byte[] curr, int stride,
            int xStart, int xEnd, int stepX,
            int stripTop, int stripBottom, int stepY, int shift)
        {
            long totalDiff = 0;
            int samples = 0;
            for (int y = stripTop; y < stripBottom; y += stepY)
            {
                int prevRow = y * stride;
                int currRow = (y - shift) * stride;
                for (int x = xStart; x < xEnd; x += stepX)
                {
                    int pi = prevRow + x * 4;
                    int ci = currRow + x * 4;
                    totalDiff += Math.Abs(prev[pi] - curr[ci]) + Math.Abs(prev[pi + 1] - curr[ci + 1]) + Math.Abs(prev[pi + 2] - curr[ci + 2]);
                    samples += 3;
                }
            }
            return samples > 0 ? (double)totalDiff / samples : double.MaxValue;
        }

        private static bool WaitWithAbort(int totalMs, Func<bool> shouldStop)
        {
            int elapsed = 0;
            while (elapsed < totalMs)
            {
                Application.DoEvents();
                if (shouldStop() || IsStopKeyPressed())
                {
                    return false;
                }
                Thread.Sleep(20);
                elapsed += 20;
            }
            return true;
        }

        public static Rectangle GetForegroundCaptureRect()
        {
            IntPtr hwnd = GetForegroundWindow();
            Rectangle fallback = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (hwnd == IntPtr.Zero) return fallback;

            uint pid = 0;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id) return fallback;

            WinRect wr;
            int hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out wr, Marshal.SizeOf(typeof(WinRect)));
            if (hr != 0 && !GetWindowRect(hwnd, out wr))
            {
                return fallback;
            }

            Rectangle winBounds = Rectangle.FromLTRB(wr.Left, wr.Top, wr.Right, wr.Bottom);
            Screen scr = Screen.FromRectangle(winBounds);
            Rectangle work = scr.WorkingArea;
            bool isFullScreen = winBounds.Width >= scr.Bounds.Width - 4 && winBounds.Height >= scr.Bounds.Height - 4;
            Rectangle clipped = isFullScreen ? Rectangle.Intersect(winBounds, scr.Bounds) : Rectangle.Intersect(winBounds, work);
            if (clipped.Width < 200 || clipped.Height < 200) return fallback;

            string procName = "";
            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    procName = (p.ProcessName ?? "").ToLowerInvariant();
                }
            }
            catch
            {
            }

            bool isBrowser = procName == "msedge" || procName == "chrome" || procName == "firefox" ||
                             procName == "brave" || procName == "vivaldi" || procName == "opera" || procName == "arc";

            Point center = new Point(clipped.Left + clipped.Width / 2, clipped.Top + clipped.Height / 2);
            float dpi = UiHelper.GetDpiScale(null, center);

            int topTrim = isFullScreen ? 0 : (int)Math.Round((isBrowser ? 88f : 34f) * dpi);
            int rightTrim = (int)Math.Round(18f * dpi);
            int sideMargin = Math.Max(2, (int)Math.Round(2f * dpi));

            int x = clipped.Left + sideMargin;
            int y = clipped.Top + topTrim;
            int w = clipped.Width - sideMargin - rightTrim;
            int h = clipped.Height - topTrim - sideMargin;
            if (w < 160 || h < 160) return clipped;

            return new Rectangle(x, y, w, h);
        }

        private static void ScrollToTop(int cx, int cy)
        {
            SetCursorPos(cx, cy);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(60);
            keybd_event(VK_CONTROL_KEY, 0, 0, UIntPtr.Zero);
            keybd_event(VK_HOME_KEY, 0, 0, UIntPtr.Zero);
            keybd_event(VK_HOME_KEY, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_CONTROL_KEY, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            Thread.Sleep(380);
        }

        public static Bitmap Run(Rectangle screenRect)
        {
            return Run(screenRect, false);
        }

        public static Bitmap Run(Rectangle screenRect, bool scrollToTopFirst)
        {
            List<Bitmap> slices = new List<Bitmap>();
            Bitmap prevFrame = null;
            byte[] prevBytes = null;
            int stride = 0;
            int totalHeight = 0;
            int maxFrames = 350;
            int maxTotalHeight = 65000;
            int noChangeStreak = 0;
            int bottomMargin = Math.Min(12, Math.Max(0, screenRect.Height / 20));
            List<string> logLines = new List<string>();
            string stopReason = "maxFrames";

            bool userStopped = false;
            LongCaptureStatusForm statusForm = new LongCaptureStatusForm(screenRect);
            statusForm.StopRequested += delegate { userStopped = true; };

            try
            {
                statusForm.Show();
                Application.DoEvents();
                Thread.Sleep(150);
                ClearKeyStates();

                // 滑鼠停在框選區左側安全空白處，避開卡片中間的進度條/互動元件
                int cx = screenRect.Left + Math.Max(12, Math.Min(36, screenRect.Width / 20));
                int cy = screenRect.Top + screenRect.Height / 2;
                if (scrollToTopFirst)
                {
                    ScrollToTop(cx, cy);
                }

                prevFrame = CaptureRegion(screenRect);
                prevBytes = ExtractRgbBytes(prevFrame, out stride);
                int initH = prevFrame.Height - bottomMargin;
                slices.Add(prevFrame.Clone(new Rectangle(0, 0, prevFrame.Width, initH), PixelFormat.Format32bppArgb));
                totalHeight = initH;
                statusForm.UpdateProgress(slices.Count, totalHeight);
                logLines.Add(string.Format("Start: rect={0}x{1} scrollToTop={2}", screenRect.Width, screenRect.Height, scrollToTopFirst));

                SetCursorPos(cx, cy);

                for (int step = 0; step < maxFrames; step++)
                {
                    if (userStopped)
                    {
                        stopReason = "userStopped";
                        break;
                    }
                    if (IsStopKeyPressed())
                    {
                        stopReason = "stopKeyPressed";
                        break;
                    }
                    if (totalHeight >= maxTotalHeight)
                    {
                        stopReason = "maxTotalHeight";
                        break;
                    }

                    SetCursorPos(cx, cy);
                    mouse_event(MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)(-240)), UIntPtr.Zero);

                    if (!WaitWithAbort(420, delegate { return userStopped; }))
                    {
                        stopReason = userStopped ? "userStoppedInWait" : "stopKeyInWait";
                        Thread.Sleep(100);
                        Bitmap lastFrame = CaptureRegion(screenRect);
                        int lastStride;
                        byte[] lastBytes = ExtractRgbBytes(lastFrame, out lastStride);
                        double lastChanged = ComputeChangedPixelRatio(prevBytes, lastBytes, lastFrame.Width, lastFrame.Height, lastStride);
                        if (lastChanged >= 0.002)
                        {
                            double lastDiff;
                            int lastDy = FindScrollShift(prevBytes, lastBytes, lastFrame.Width, lastFrame.Height, lastStride, out lastDiff, 2);
                            if (lastDy >= 2 && lastDiff < 16.0)
                            {
                                int sliceY = Math.Max(0, lastFrame.Height - bottomMargin - lastDy);
                                Rectangle lastSliceRect = new Rectangle(0, sliceY, lastFrame.Width, lastDy);
                                Bitmap lastSlice = lastFrame.Clone(lastSliceRect, PixelFormat.Format32bppArgb);
                                slices.Add(lastSlice);
                                totalHeight += lastDy;
                                prevFrame.Dispose();
                                prevFrame = lastFrame;
                                lastFrame = null;
                                logLines.Add(string.Format("FinalStep: changed={0:F4} dy={1} diff={2:F2} totalH={3}", lastChanged, lastDy, lastDiff, totalHeight));
                            }
                        }
                        if (lastFrame != null) lastFrame.Dispose();
                        break;
                    }

                    Bitmap currFrame = CaptureRegion(screenRect);
                    int currStride;
                    byte[] currBytes = ExtractRgbBytes(currFrame, out currStride);

                    double changedRatio = ComputeChangedPixelRatio(prevBytes, currBytes, currFrame.Width, currFrame.Height, currStride);
                    if (changedRatio < 0.002)
                    {
                        currFrame.Dispose();
                        noChangeStreak++;
                        logLines.Add(string.Format("Step {0}: noChange changed={1:F4} streak={2}", step, changedRatio, noChangeStreak));
                        if (noChangeStreak >= 5)
                        {
                            stopReason = "noChangeStreak>=5";
                            break;
                        }
                        continue;
                    }

                    // 允許捲到底時直接命中 <30px 的真實小位移，避免被迫在 >=30px 區間誤選高誤差假位移
                    int minShiftForStep = 2;
                    double matchDiff;
                    int dy = FindScrollShift(prevBytes, currBytes, currFrame.Width, currFrame.Height, currStride, out matchDiff, minShiftForStep);
                    double maxAllowedDiff = (dy < 30) ? 8.0 : 12.0;

                    if (dy >= minShiftForStep && matchDiff < maxAllowedDiff)
                    {
                        noChangeStreak = 0;
                        int sliceY = Math.Max(0, currFrame.Height - bottomMargin - dy);
                        Rectangle newSliceRect = new Rectangle(0, sliceY, currFrame.Width, dy);
                        Bitmap slice = currFrame.Clone(newSliceRect, PixelFormat.Format32bppArgb);
                        slices.Add(slice);
                        totalHeight += dy;
                        statusForm.UpdateProgress(slices.Count, totalHeight);
                        logLines.Add(string.Format("Step {0}: changed={1:F4} dy={2} diff={3:F2} totalH={4}", step, changedRatio, dy, matchDiff, totalHeight));

                        prevFrame.Dispose();
                        prevFrame = currFrame;
                        prevBytes = currBytes;
                    }
                    else
                    {
                        currFrame.Dispose();
                        noChangeStreak++;
                        logLines.Add(string.Format("Step {0}: mismatch changed={1:F4} dy={2} diff={3:F2} streak={4}", step, changedRatio, dy, matchDiff, noChangeStreak));
                        if (noChangeStreak >= 5)
                        {
                            stopReason = "mismatchStreak>=5";
                            break;
                        }
                    }
                }
                logLines.Add(string.Format("End: reason={0} slices={1} totalH={2}", stopReason, slices.Count, totalHeight));
                try
                {
                    File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "long_capture_log.txt"), logLines.ToArray(), System.Text.Encoding.UTF8);
                }
                catch { }

                if (slices.Count == 0)
                {
                    return null;
                }
                if (prevFrame != null && bottomMargin > 0)
                {
                    slices.Add(prevFrame.Clone(new Rectangle(0, prevFrame.Height - bottomMargin, prevFrame.Width, bottomMargin), PixelFormat.Format32bppArgb));
                    totalHeight += bottomMargin;
                }

                Bitmap result = new Bitmap(screenRect.Width, totalHeight, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(result))
                {
                    int y = 0;
                    for (int i = 0; i < slices.Count; i++)
                    {
                        g.DrawImageUnscaled(slices[i], 0, y);
                        y += slices[i].Height;
                    }
                }
                return result;
            }
            finally
            {
                if (prevFrame != null) prevFrame.Dispose();
                for (int i = 0; i < slices.Count; i++)
                {
                    slices[i].Dispose();
                }
                if (statusForm != null && !statusForm.IsDisposed)
                {
                    statusForm.Close();
                    statusForm.Dispose();
                }
            }
        }
    }

    // 長截圖進行中的小型浮動狀態條
    class LongCaptureStatusForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;

        private readonly float _dpi;
        private string _statusText = "自動慢速捲動中…（右鍵 / Esc 停止）";
        private Rectangle _stopBtnRect;
        private bool _hoverStop;

        public event EventHandler StopRequested;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        public LongCaptureStatusForm(Rectangle captureRect)
        {
            _dpi = UiHelper.GetDpiScale(this, new Point(captureRect.Left + captureRect.Width / 2, captureRect.Top + captureRect.Height / 2));

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(28, 30, 36);
            Size = new Size(S(380), S(46));

            using (GraphicsPath path = UiHelper.CreateRoundedRect(new Rectangle(0, 0, Width, Height), S(9)))
            {
                Region = new Region(path);
            }

            _stopBtnRect = new Rectangle(Width - S(96), S(8), S(86), Height - S(16));

            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            int px = work.Right - Width - S(16);
            int py = work.Top + S(16);
            if (captureRect.IntersectsWith(new Rectangle(px, py, Width, Height)))
            {
                py = work.Bottom - Height - S(16);
            }
            if (captureRect.IntersectsWith(new Rectangle(px, py, Width, Height)))
            {
                px = work.Left + S(16);
            }
            Location = new Point(px, py);
        }

        public void UpdateProgress(int count, int heightPx)
        {
            _statusText = string.Format("自動捲動中  {0} 段 · {1} px（右鍵/Esc停止）", count, heightPx);
            Invalidate();
            Application.DoEvents();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool over = _stopBtnRect.Contains(e.Location);
            if (over != _hoverStop)
            {
                _hoverStop = over;
                Cursor = over ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _stopBtnRect.Contains(e.Location))
            {
                EventHandler h = StopRequested;
                if (h != null) h(this, EventArgs.Empty);
            }
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (SolidBrush bg = new SolidBrush(BackColor)) { g.FillRectangle(bg, ClientRectangle); }
            using (SolidBrush dot = new SolidBrush(Color.FromArgb(255, 159, 10))) { g.FillEllipse(dot, S(12), (Height - S(10)) / 2, S(10), S(10)); }

            using (Font textFont = new Font("Microsoft JhengHei UI", Math.Max(11f, 12f * _dpi), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                Rectangle textRect = new Rectangle(S(28), 0, _stopBtnRect.Left - S(34), Height);
                TextRenderer.DrawText(g, _statusText, textFont, textRect, Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            using (GraphicsPath btnPath = UiHelper.CreateRoundedRect(_stopBtnRect, S(6)))
            using (SolidBrush btnBg = new SolidBrush(_hoverStop ? Color.FromArgb(255, 175, 30) : Color.FromArgb(255, 145, 0)))
            using (Font btnFont = new Font("Microsoft JhengHei UI", Math.Max(11f, 11.5f * _dpi), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.FillPath(btnBg, btnPath);
                TextRenderer.DrawText(g, "停止並完成", btnFont, _stopBtnRect, Color.FromArgb(20, 20, 24), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            using (GraphicsPath border = UiHelper.CreateRoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), S(9)))
            using (Pen pen = new Pen(Color.FromArgb(255, 159, 10), 1.5f))
            {
                g.DrawPath(pen, border);
            }
        }
    }

    // 透過本機 Edge / Chrome 無頭模式與 CDP 擷取整頁網頁（零外部依賴）
    static class WebPageCaptureEngine
    {
        public static string FindChromiumBrowser()
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates = new string[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                Path.Combine(localApp, @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(localApp, @"Google\Chrome\Application\chrome.exe")
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        private static int GetFreeTcpPort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private static string WaitForPageWebSocketUrl(int port, int timeoutMs)
        {
            string listUrl = string.Format("http://127.0.0.1:{0}/json/list", port);
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    using (WebClient wc = new WebClient())
                    {
                        wc.Encoding = Encoding.UTF8;
                        string json = wc.DownloadString(listUrl);
                        MatchCollection blocks = Regex.Matches(json, @"\{[^{}]*""type""\s*:\s*""page""[^{}]*\}", RegexOptions.Singleline);
                        for (int i = 0; i < blocks.Count; i++)
                        {
                            Match m = Regex.Match(blocks[i].Value, @"""webSocketDebuggerUrl""\s*:\s*""([^""]+)""");
                            if (m.Success) return m.Groups[1].Value;
                        }
                    }
                }
                catch
                {
                }
                Thread.Sleep(150);
            }
            return null;
        }

        private static void SendCdpCommand(ClientWebSocket ws, string json, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).GetAwaiter().GetResult();
        }

        private static string ReceiveCdpMessage(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] buffer = new byte[65536];
            using (MemoryStream ms = new MemoryStream())
            {
                while (true)
                {
                    WebSocketReceiveResult res = ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).GetAwaiter().GetResult();
                    if (res.MessageType == WebSocketMessageType.Close) return null;
                    if (res.Count > 0) ms.Write(buffer, 0, res.Count);
                    if (res.EndOfMessage) break;
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static string WaitForCdpResponse(ClientWebSocket ws, int expectedId, CancellationToken ct)
        {
            string idToken1 = "\"id\":" + expectedId;
            string idToken2 = "\"id\": " + expectedId;
            while (true)
            {
                string msg = ReceiveCdpMessage(ws, ct);
                if (msg == null) return null;
                if (msg.IndexOf(idToken1, StringComparison.Ordinal) >= 0 ||
                    msg.IndexOf(idToken2, StringComparison.Ordinal) >= 0)
                {
                    return msg;
                }
            }
        }

        public static Bitmap CaptureFullPage(string url, int viewportWidth, int waitSeconds, Action<string> reportStatus)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new ArgumentException("請輸入有效的網址。");
            }

            string normalizedUrl = url.Trim();
            if (!normalizedUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !normalizedUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !normalizedUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                normalizedUrl = "https://" + normalizedUrl;
            }

            string browserPath = FindChromiumBrowser();
            if (string.IsNullOrEmpty(browserPath))
            {
                throw new InvalidOperationException("找不到本機 Microsoft Edge 或 Google Chrome，無法執行無頭整頁截圖。");
            }

            int port = GetFreeTcpPort();
            string profileDir = Path.Combine(Path.GetTempPath(), "QuickSnip_WebCap_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(profileDir);

            Process browserProc = null;
            try
            {
                if (reportStatus != null) reportStatus("正在啟動背景無頭瀏覽器...");

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = browserPath;
                psi.Arguments = string.Format(
                    "--headless=new --disable-gpu --no-sandbox --no-first-run --no-default-browser-check --hide-scrollbars --disable-extensions --remote-allow-origins=* --remote-debugging-port={0} --user-data-dir=\"{1}\" --window-size={2},900 --force-device-scale-factor=1 \"{3}\"",
                    port, profileDir, viewportWidth, normalizedUrl.Replace("\"", ""));
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                browserProc = Process.Start(psi);

                string wsUrl = WaitForPageWebSocketUrl(port, 12000);
                if (string.IsNullOrEmpty(wsUrl))
                {
                    throw new InvalidOperationException("無法連線至背景瀏覽器除錯介面（逾時）。");
                }

                using (CancellationTokenSource cts = new CancellationTokenSource(60000))
                using (ClientWebSocket ws = new ClientWebSocket())
                {
                    ws.ConnectAsync(new Uri(wsUrl), cts.Token).GetAwaiter().GetResult();

                    int reqId = 1;
                    string mobileFlag = (viewportWidth <= 500) ? "true" : "false";
                    string metricsCmd = string.Format(
                        "{{\"id\":{0},\"method\":\"Emulation.setDeviceMetricsOverride\",\"params\":{{\"width\":{1},\"height\":900,\"deviceScaleFactor\":1,\"mobile\":{2}}}}}",
                        reqId, viewportWidth, mobileFlag);
                    SendCdpCommand(ws, metricsCmd, cts.Token);
                    WaitForCdpResponse(ws, reqId, cts.Token);
                    reqId++;

                    if (reportStatus != null) reportStatus("正在等待網頁載入完成...");
                    Stopwatch loadSw = Stopwatch.StartNew();
                    while (loadSw.ElapsedMilliseconds < 20000)
                    {
                        string evalCmd = string.Format(
                            "{{\"id\":{0},\"method\":\"Runtime.evaluate\",\"params\":{{\"expression\":\"document.readyState\",\"returnByValue\":true}}}}",
                            reqId);
                        SendCdpCommand(ws, evalCmd, cts.Token);
                        string evalResp = WaitForCdpResponse(ws, reqId, cts.Token);
                        reqId++;
                        if (evalResp != null && evalResp.IndexOf("\"complete\"", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            break;
                        }
                        Thread.Sleep(250);
                    }

                    int extraWaitMs = Math.Max(0, waitSeconds) * 1000;
                    if (extraWaitMs > 0)
                    {
                        if (reportStatus != null) reportStatus(string.Format("等待動態圖表與內容渲染（{0} 秒）...", waitSeconds));
                        Thread.Sleep(extraWaitMs);
                    }

                    if (reportStatus != null) reportStatus("正在擷取完整網頁原圖...");
                    int shotId = reqId++;
                    string shotCmd = string.Format(
                        "{{\"id\":{0},\"method\":\"Page.captureScreenshot\",\"params\":{{\"format\":\"png\",\"captureBeyondViewport\":true,\"fromSurface\":true}}}}",
                        shotId);
                    SendCdpCommand(ws, shotCmd, cts.Token);
                    string shotResp = WaitForCdpResponse(ws, shotId, cts.Token);
                    if (string.IsNullOrEmpty(shotResp))
                    {
                        throw new InvalidOperationException("背景瀏覽器未回傳截圖資料。");
                    }

                    int dataKeyIdx = shotResp.IndexOf("\"data\":\"", StringComparison.Ordinal);
                    if (dataKeyIdx < 0)
                    {
                        throw new InvalidOperationException("整頁截圖失敗：" + (shotResp.Length > 200 ? shotResp.Substring(0, 200) : shotResp));
                    }
                    int b64Start = dataKeyIdx + 8;
                    int b64End = shotResp.IndexOf('"', b64Start);
                    if (b64End <= b64Start)
                    {
                        throw new InvalidOperationException("無法解析截圖影像資料。");
                    }

                    string base64 = shotResp.Substring(b64Start, b64End - b64Start);
                    byte[] pngBytes = Convert.FromBase64String(base64);
                    using (MemoryStream ms = new MemoryStream(pngBytes))
                    using (Image img = Image.FromStream(ms))
                    {
                        return new Bitmap(img);
                    }
                }
            }
            finally
            {
                if (browserProc != null)
                {
                    try
                    {
                        if (!browserProc.HasExited) browserProc.Kill();
                        browserProc.WaitForExit(1500);
                    }
                    catch { }
                    browserProc.Dispose();
                }

                try
                {
                    if (Directory.Exists(profileDir)) Directory.Delete(profileDir, true);
                }
                catch { }
            }
        }
    }

    // 貼網址秒拍完整網頁之深色高 DPI 對話框
    class WebUrlCaptureDialog : Form
    {
        private readonly float _dpi;
        private readonly TextBox _urlBox;
        private readonly ComboBox _widthCombo;
        private readonly NumericUpDown _waitNumeric;
        private readonly Label _statusLabel;
        private readonly Button _captureBtn;
        private readonly Button _cancelBtn;
        private readonly Font _labelFont;
        private readonly Font _inputFont;
        private readonly Font _hintFont;
        private bool _isRunning;

        public Bitmap CapturedBitmap { get; private set; }

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiHelper.EnableDarkTitleBar(Handle);
        }

        public WebUrlCaptureDialog(Icon appIcon)
        {
            _dpi = UiHelper.GetPrimaryScreenDpiScale(this);

            Text = "QuickSnip — 貼網址秒拍完整網頁";
            if (appIcon != null) Icon = appIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(26, 29, 35);
            ForeColor = Color.White;
            ClientSize = new Size(S(520), S(230));

            _labelFont = new Font("Microsoft JhengHei UI", Math.Max(12f, 13f * _dpi), FontStyle.Regular, GraphicsUnit.Pixel);
            _inputFont = new Font("Segoe UI", Math.Max(12f, 13f * _dpi), FontStyle.Regular, GraphicsUnit.Pixel);
            _hintFont = new Font("Microsoft JhengHei UI", Math.Max(11f, 11.5f * _dpi), FontStyle.Regular, GraphicsUnit.Pixel);
            Font labelFont = _labelFont;
            Font inputFont = _inputFont;
            Font hintFont = _hintFont;

            Label urlLabel = new Label();
            urlLabel.Text = "網頁網址（若已複製網址會自動填入）：";
            urlLabel.Font = labelFont;
            urlLabel.ForeColor = Color.FromArgb(215, 222, 232);
            urlLabel.AutoSize = true;
            urlLabel.Location = new Point(S(20), S(18));
            Controls.Add(urlLabel);

            _urlBox = new TextBox();
            _urlBox.Font = inputFont;
            _urlBox.BackColor = Color.FromArgb(38, 42, 52);
            _urlBox.ForeColor = Color.White;
            _urlBox.BorderStyle = BorderStyle.FixedSingle;
            _urlBox.Location = new Point(S(20), S(44));
            _urlBox.Size = new Size(S(480), S(28));
            try
            {
                if (Clipboard.ContainsText())
                {
                    string clip = Clipboard.GetText().Trim();
                    if (clip.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        clip.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        _urlBox.Text = clip;
                    }
                }
            }
            catch { }
            Controls.Add(_urlBox);

            Label widthLabel = new Label();
            widthLabel.Text = "視窗寬度：";
            widthLabel.Font = labelFont;
            widthLabel.ForeColor = Color.FromArgb(215, 222, 232);
            widthLabel.AutoSize = true;
            widthLabel.Location = new Point(S(20), S(90));
            Controls.Add(widthLabel);

            _widthCombo = new ComboBox();
            _widthCombo.Font = hintFont;
            _widthCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _widthCombo.BackColor = Color.FromArgb(38, 42, 52);
            _widthCombo.ForeColor = Color.White;
            _widthCombo.FlatStyle = FlatStyle.Flat;
            _widthCombo.Items.AddRange(new object[]
            {
                "1440 px（桌面標準）",
                "1920 px（寬螢幕）",
                "1280 px（筆電）",
                "390 px（手機版）"
            });
            _widthCombo.SelectedIndex = 0;
            _widthCombo.Location = new Point(S(96), S(86));
            _widthCombo.Size = new Size(S(175), S(26));
            Controls.Add(_widthCombo);

            Label waitLabel = new Label();
            waitLabel.Text = "載入等待（秒）：";
            waitLabel.Font = labelFont;
            waitLabel.ForeColor = Color.FromArgb(215, 222, 232);
            waitLabel.AutoSize = true;
            waitLabel.Location = new Point(S(295), S(90));
            Controls.Add(waitLabel);

            _waitNumeric = new NumericUpDown();
            _waitNumeric.Font = inputFont;
            _waitNumeric.BackColor = Color.FromArgb(38, 42, 52);
            _waitNumeric.ForeColor = Color.White;
            _waitNumeric.Minimum = 0;
            _waitNumeric.Maximum = 15;
            _waitNumeric.Value = 2;
            _waitNumeric.Location = new Point(S(418), S(86));
            _waitNumeric.Size = new Size(S(82), S(26));
            Controls.Add(_waitNumeric);

            _statusLabel = new Label();
            _statusLabel.Text = "提示：不靠捲動拼接、零接縫拍到最尾巴（適合公開網址）。";
            _statusLabel.Font = hintFont;
            _statusLabel.ForeColor = Color.FromArgb(148, 160, 178);
            _statusLabel.Location = new Point(S(20), S(132));
            _statusLabel.Size = new Size(S(480), S(24));
            Controls.Add(_statusLabel);

            _captureBtn = new Button();
            _captureBtn.Text = "開始整頁截圖";
            _captureBtn.Font = labelFont;
            _captureBtn.FlatStyle = FlatStyle.Flat;
            _captureBtn.FlatAppearance.BorderSize = 0;
            _captureBtn.BackColor = Color.FromArgb(10, 132, 255);
            _captureBtn.ForeColor = Color.White;
            _captureBtn.Cursor = Cursors.Hand;
            _captureBtn.Size = new Size(S(136), S(34));
            _captureBtn.Location = new Point(S(260), S(174));
            _captureBtn.Click += OnCaptureClick;
            Controls.Add(_captureBtn);

            _cancelBtn = new Button();
            _cancelBtn.Text = "取消";
            _cancelBtn.Font = labelFont;
            _cancelBtn.FlatStyle = FlatStyle.Flat;
            _cancelBtn.FlatAppearance.BorderColor = Color.FromArgb(72, 78, 92);
            _cancelBtn.BackColor = Color.FromArgb(44, 48, 58);
            _cancelBtn.ForeColor = Color.White;
            _cancelBtn.Cursor = Cursors.Hand;
            _cancelBtn.Size = new Size(S(94), S(34));
            _cancelBtn.Location = new Point(S(406), S(174));
            _cancelBtn.Click += delegate { if (!_isRunning) { DialogResult = DialogResult.Cancel; Close(); } };
            Controls.Add(_cancelBtn);

            AcceptButton = _captureBtn;
            CancelButton = _cancelBtn;

            Shown += delegate
            {
                _urlBox.Focus();
                _urlBox.SelectAll();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_labelFont != null) _labelFont.Dispose();
                if (_inputFont != null) _inputFont.Dispose();
                if (_hintFont != null) _hintFont.Dispose();
            }
            base.Dispose(disposing);
        }

        private int GetSelectedWidth()
        {
            switch (_widthCombo.SelectedIndex)
            {
                case 1: return 1920;
                case 2: return 1280;
                case 3: return 390;
                default: return 1440;
            }
        }

        private void OnCaptureClick(object sender, EventArgs e)
        {
            if (_isRunning) return;
            string url = _urlBox.Text.Trim();
            if (string.IsNullOrEmpty(url))
            {
                _statusLabel.ForeColor = Color.FromArgb(255, 159, 10);
                _statusLabel.Text = "請先輸入要截圖的網址。";
                _urlBox.Focus();
                return;
            }

            _isRunning = true;
            _urlBox.Enabled = false;
            _widthCombo.Enabled = false;
            _waitNumeric.Enabled = false;
            _captureBtn.Enabled = false;
            _cancelBtn.Enabled = false;
            _statusLabel.ForeColor = Color.FromArgb(100, 195, 255);
            _statusLabel.Text = "準備中...";

            int width = GetSelectedWidth();
            int waitSec = (int)_waitNumeric.Value;

            Thread worker = new Thread(delegate()
            {
                Bitmap bmp = null;
                string errMsg = null;
                try
                {
                    bmp = WebPageCaptureEngine.CaptureFullPage(url, width, waitSec, delegate(string msg)
                    {
                        if (!IsDisposed && IsHandleCreated)
                        {
                            try
                            {
                                BeginInvoke((MethodInvoker)delegate { _statusLabel.Text = msg; });
                            }
                            catch { }
                        }
                    });
                }
                catch (Exception ex)
                {
                    errMsg = ex.Message;
                }

                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            _isRunning = false;
                            if (bmp != null)
                            {
                                CapturedBitmap = bmp;
                                DialogResult = DialogResult.OK;
                                Close();
                            }
                            else
                            {
                                _urlBox.Enabled = true;
                                _widthCombo.Enabled = true;
                                _waitNumeric.Enabled = true;
                                _captureBtn.Enabled = true;
                                _cancelBtn.Enabled = true;
                                _statusLabel.ForeColor = Color.FromArgb(255, 95, 86);
                                _statusLabel.Text = "失敗：" + (errMsg ?? "未知錯誤");
                            }
                        });
                    }
                    catch
                    {
                        if (bmp != null) bmp.Dispose();
                    }
                }
                else if (bmp != null)
                {
                    bmp.Dispose();
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }
    }

    class TrayApplicationContext : ApplicationContext
    {
        private const string AppName = "QuickSnip";
        private const string StartupRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private NotifyIcon _trayIcon;
        private HotkeyWindow _hotkeyWindow;
        private CaptureForm _activeOverlay;
        private CaptureToastForm _activeToast;
        private bool _isCapturing;
        private string _saveDirectory;
        private string _lastSavedPath;
        private readonly string _configPath;
        private ToolStripMenuItem _startupMenuItem;
        private ToolStripMenuItem _editLastMenuItem;
        private ToolStripMenuItem _pinLastMenuItem;
        private Icon _appIcon;

        public TrayApplicationContext()
        {
            string appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                AppName);
            Directory.CreateDirectory(appDataDir);
            _configPath = Path.Combine(appDataDir, "config.txt");

            _saveDirectory = LoadSaveDirectory();
            Directory.CreateDirectory(_saveDirectory);

            _appIcon = CreateTrayIcon();

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem captureItem = new ToolStripMenuItem("框選截圖 (F1)");
            captureItem.Font = new Font(captureItem.Font, FontStyle.Bold);
            captureItem.Click += delegate { StartCapture(false); };

            ToolStripMenuItem longCaptureItem = new ToolStripMenuItem("滾動長截圖 (Shift+F1)");
            longCaptureItem.Click += delegate { StartCapture(true); };

            ToolStripMenuItem fullPageCaptureItem = new ToolStripMenuItem("一鍵整頁長截圖 (Alt+F1)");
            fullPageCaptureItem.Click += delegate { StartAutoFullPageLongCapture(); };

            ToolStripMenuItem webUrlCaptureItem = new ToolStripMenuItem("貼網址秒拍完整網頁...");
            webUrlCaptureItem.Click += delegate { StartWebUrlCapture(); };

            _editLastMenuItem = new ToolStripMenuItem("編輯上一張截圖");
            _editLastMenuItem.Enabled = false;
            _editLastMenuItem.Click += OnEditLastClick;

            _pinLastMenuItem = new ToolStripMenuItem("釘選上一張截圖到桌面");
            _pinLastMenuItem.Enabled = false;
            _pinLastMenuItem.Click += OnPinLastClick;

            ToolStripMenuItem openFolderItem = new ToolStripMenuItem("開啟截圖資料夾");
            openFolderItem.Click += OnOpenFolderClick;

            ToolStripMenuItem changeFolderItem = new ToolStripMenuItem("變更儲存路徑...");
            changeFolderItem.Click += OnChangeFolderClick;

            _startupMenuItem = new ToolStripMenuItem("開機自動啟動");
            _startupMenuItem.CheckOnClick = true;
            _startupMenuItem.Checked = IsStartupEnabled();
            _startupMenuItem.Click += OnToggleStartupClick;

            ToolStripMenuItem exitItem = new ToolStripMenuItem("結束");
            exitItem.Click += OnExitClick;

            menu.Items.Add(captureItem);
            menu.Items.Add(longCaptureItem);
            menu.Items.Add(fullPageCaptureItem);
            menu.Items.Add(webUrlCaptureItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_editLastMenuItem);
            menu.Items.Add(_pinLastMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(openFolderItem);
            menu.Items.Add(changeFolderItem);
            menu.Items.Add(_startupMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _appIcon;
            _trayIcon.Text = "QuickSnip - F1 截圖 / Shift+F1 長截圖 / Alt+F1 一鍵整頁";
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.MouseClick += OnTrayMouseClick;

            _hotkeyWindow = new HotkeyWindow();
            _hotkeyWindow.NormalHotkeyPressed += OnNormalHotkeyPressed;
            _hotkeyWindow.LongHotkeyPressed += OnLongHotkeyPressed;
            _hotkeyWindow.FullPageHotkeyPressed += OnFullPageHotkeyPressed;

            if (_hotkeyWindow.IsNormalRegistered)
            {
                _trayIcon.ShowBalloonTip(
                    2200,
                    "QuickSnip 已就緒",
                    "F1 框選截圖 / Shift+F1 長截圖 / Alt+F1 一鍵整頁長截圖",
                    ToolTipIcon.Info);
            }
            else
            {
                _trayIcon.ShowBalloonTip(
                    3000,
                    "QuickSnip 熱鍵提醒",
                    "F1 目前已被其他程式佔用，但你仍可點擊系統列圖示截圖。",
                    ToolTipIcon.Warning);
            }
        }

        private string LoadSaveDirectory()
        {
            string defaultDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                "Screenshots");

            try
            {
                if (File.Exists(_configPath))
                {
                    string saved = File.ReadAllText(_configPath).Trim();
                    if (!string.IsNullOrEmpty(saved)) return saved;
                }
            }
            catch { }

            return defaultDir;
        }

        private void SaveDirectoryConfig(string dir)
        {
            try { File.WriteAllText(_configPath, dir); } catch { }
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) StartCapture(false);
        }

        private void OnNormalHotkeyPressed(object sender, EventArgs e)
        {
            if (_isCapturing && _activeOverlay != null && !_activeOverlay.IsDisposed)
            {
                _activeOverlay.ToggleLongCaptureMode();
                return;
            }
            StartCapture(false);
        }

        private void OnLongHotkeyPressed(object sender, EventArgs e)
        {
            if (_isCapturing && _activeOverlay != null && !_activeOverlay.IsDisposed)
            {
                _activeOverlay.SetLongCaptureMode(true);
                return;
            }
            StartCapture(true);
        }

        private void OnFullPageHotkeyPressed(object sender, EventArgs e)
        {
            if (_isCapturing) return;
            StartAutoFullPageLongCapture();
        }

        private void StartAutoFullPageLongCapture()
        {
            if (_isCapturing) return;
            CloseActiveToast();
            _isCapturing = true;
            try
            {
                Rectangle targetRect = LongCaptureEngine.GetForegroundCaptureRect();
                using (Bitmap longBmp = LongCaptureEngine.Run(targetRect, true))
                {
                    if (longBmp != null)
                    {
                        string savedPath = SaveAndCopyBitmap(longBmp);
                        _lastSavedPath = savedPath;
                        _editLastMenuItem.Enabled = true;
                        _pinLastMenuItem.Enabled = true;
                        ShowCaptureToast(longBmp, savedPath);
                    }
                }
            }
            catch (Exception ex)
            {
                _trayIcon.ShowBalloonTip(2500, "一鍵整頁截圖發生錯誤", ex.Message, ToolTipIcon.Error);
            }
            finally
            {
                _isCapturing = false;
            }
        }

        private void StartWebUrlCapture()
        {
            if (_isCapturing) return;
            CloseActiveToast();
            _isCapturing = true;
            try
            {
                using (WebUrlCaptureDialog dlg = new WebUrlCaptureDialog(_appIcon))
                {
                    if (dlg.ShowDialog() == DialogResult.OK && dlg.CapturedBitmap != null)
                    {
                        using (Bitmap webBmp = dlg.CapturedBitmap)
                        {
                            string savedPath = SaveAndCopyBitmap(webBmp);
                            _lastSavedPath = savedPath;
                            _editLastMenuItem.Enabled = true;
                            _pinLastMenuItem.Enabled = true;
                            ShowCaptureToast(webBmp, savedPath);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _trayIcon.ShowBalloonTip(2500, "整頁網頁截圖發生錯誤", ex.Message, ToolTipIcon.Error);
            }
            finally
            {
                _isCapturing = false;
            }
        }

        private void OnEditLastClick(object sender, EventArgs e)
        {
            if (!string.IsNullOrEmpty(_lastSavedPath) && File.Exists(_lastSavedPath)) OpenEditorForFile(_lastSavedPath);
        }

        private void OnPinLastClick(object sender, EventArgs e)
        {
            if (!string.IsNullOrEmpty(_lastSavedPath) && File.Exists(_lastSavedPath)) PinFileToScreen(_lastSavedPath);
        }

        private void StartCapture(bool startInLongMode)
        {
            if (_isCapturing)
            {
                if (_activeOverlay != null && !_activeOverlay.IsDisposed) _activeOverlay.Activate();
                return;
            }

            CloseActiveToast();

            _isCapturing = true;
            Bitmap fullScreen = null;

            try
            {
                Rectangle virtualBounds = SystemInformation.VirtualScreen;
                fullScreen = new Bitmap(virtualBounds.Width, virtualBounds.Height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(fullScreen))
                {
                    g.CopyFromScreen(virtualBounds.Left, virtualBounds.Top, 0, 0, virtualBounds.Size, CopyPixelOperation.SourceCopy);
                }

                _activeOverlay = new CaptureForm(fullScreen, virtualBounds, startInLongMode);
                DialogResult result = _activeOverlay.ShowDialog();
                Rectangle selectedRect = _activeOverlay.SelectedRectangle;
                bool useLongMode = _activeOverlay.IsLongCaptureMode;

                _activeOverlay.Dispose();
                _activeOverlay = null;

                if (result == DialogResult.OK && selectedRect.Width >= 3 && selectedRect.Height >= 3)
                {
                    if (useLongMode)
                    {
                        fullScreen.Dispose();
                        fullScreen = null;

                        Rectangle screenRect = new Rectangle(
                            virtualBounds.Left + selectedRect.Left,
                            virtualBounds.Top + selectedRect.Top,
                            selectedRect.Width,
                            selectedRect.Height);

                        using (Bitmap longBmp = LongCaptureEngine.Run(screenRect))
                        {
                            if (longBmp != null)
                            {
                                string savedPath = SaveAndCopyBitmap(longBmp);
                                _lastSavedPath = savedPath;
                                _editLastMenuItem.Enabled = true;
                                _pinLastMenuItem.Enabled = true;
                                ShowCaptureToast(longBmp, savedPath);
                            }
                        }
                    }
                    else
                    {
                        using (Bitmap cropped = fullScreen.Clone(selectedRect, PixelFormat.Format32bppArgb))
                        {
                            string savedPath = SaveAndCopyBitmap(cropped);
                            _lastSavedPath = savedPath;
                            _editLastMenuItem.Enabled = true;
                            _pinLastMenuItem.Enabled = true;
                            ShowCaptureToast(cropped, savedPath);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _trayIcon.ShowBalloonTip(2500, "截圖發生錯誤", ex.Message, ToolTipIcon.Error);
            }
            finally
            {
                if (_activeOverlay != null) { _activeOverlay.Dispose(); _activeOverlay = null; }
                if (fullScreen != null) fullScreen.Dispose();
                _isCapturing = false;
            }
        }

        private string SaveAndCopyBitmap(Bitmap bmp)
        {
            CopyImageToClipboard(bmp);

            Directory.CreateDirectory(_saveDirectory);
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
            string fileName = string.Format("Screenshot_{0}.png", timestamp);
            string fullPath = Path.Combine(_saveDirectory, fileName);

            int counter = 1;
            while (File.Exists(fullPath))
            {
                fileName = string.Format("Screenshot_{0}_{1}.png", timestamp, counter);
                fullPath = Path.Combine(_saveDirectory, fileName);
                counter++;
            }

            bmp.Save(fullPath, ImageFormat.Png);
            return fullPath;
        }

        public static void CopyImageToClipboard(Bitmap bmp)
        {
            try { Clipboard.SetImage(bmp); }
            catch
            {
                Thread.Sleep(50);
                try { Clipboard.SetImage(bmp); } catch { }
            }
        }

        public static void ShowPinWindow(Bitmap bitmapToPin)
        {
            if (bitmapToPin == null) return;
            Bitmap copy = new Bitmap(bitmapToPin);
            PinWindowForm pinForm = new PinWindowForm(copy);
            pinForm.Show();
        }

        private void PinFileToScreen(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return;
                Bitmap loaded;
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read))
                using (Image img = Image.FromStream(fs))
                {
                    loaded = new Bitmap(img);
                }
                PinWindowForm pinForm = new PinWindowForm(loaded);
                pinForm.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show("無法釘選貼圖：" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CloseActiveToast()
        {
            if (_activeToast != null && !_activeToast.IsDisposed)
            {
                _activeToast.Close();
                _activeToast.Dispose();
            }
            _activeToast = null;
        }

        private static void PlayCaptureSound()
        {
            try
            {
                string mediaDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
                string[] candidates = new string[]
                {
                    "Windows Notify System Generic.wav",
                    "Windows Notify.wav",
                    "chimes.wav"
                };
                for (int i = 0; i < candidates.Length; i++)
                {
                    string wav = Path.Combine(mediaDir, candidates[i]);
                    if (File.Exists(wav))
                    {
                        System.Media.SoundPlayer sp = new System.Media.SoundPlayer(wav);
                        sp.Play();
                        return;
                    }
                }
                System.Media.SystemSounds.Asterisk.Play();
            }
            catch { }
        }

        private void ShowCaptureToast(Bitmap capturedImage, string savedPath)
        {
            CloseActiveToast();
            PlayCaptureSound();

            Bitmap thumbCopy = new Bitmap(capturedImage);
            string targetPath = savedPath;

            _activeToast = new CaptureToastForm(thumbCopy, Path.GetFileName(savedPath));
            _activeToast.EditRequested += delegate { CloseActiveToast(); OpenEditorForFile(targetPath); };
            _activeToast.PinRequested += delegate { CloseActiveToast(); PinFileToScreen(targetPath); };
            _activeToast.Show();
        }

        private void OpenEditorForFile(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return;

                Bitmap loaded;
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read))
                using (Image img = Image.FromStream(fs))
                {
                    loaded = new Bitmap(img);
                }

                Icon editorIcon = _appIcon != null ? (Icon)_appIcon.Clone() : null;
                EditorForm editor = new EditorForm(loaded, filePath, editorIcon);
                editor.Show();
                editor.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("無法開啟編輯器：" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnOpenFolderClick(object sender, EventArgs e)
        {
            try { Directory.CreateDirectory(_saveDirectory); Process.Start("explorer.exe", _saveDirectory); }
            catch (Exception ex) { MessageBox.Show("無法開啟資料夾：" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private void OnChangeFolderClick(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "選擇截圖自動儲存的資料夾";
                dialog.SelectedPath = _saveDirectory;
                if (dialog.ShowDialog() == DialogResult.OK && !string.IsNullOrEmpty(dialog.SelectedPath))
                {
                    _saveDirectory = dialog.SelectedPath;
                    SaveDirectoryConfig(_saveDirectory);
                    _trayIcon.ShowBalloonTip(2000, "已更新儲存路徑", _saveDirectory, ToolTipIcon.Info);
                }
            }
        }

        private bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegKey, false))
                {
                    if (key != null) return key.GetValue(AppName) != null;
                }
            }
            catch { }
            return false;
        }

        private void OnToggleStartupClick(object sender, EventArgs e)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegKey, true))
                {
                    if (key != null)
                    {
                        if (_startupMenuItem.Checked) key.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                        else key.DeleteValue(AppName, false);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("無法更新開機啟動設定：" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                _startupMenuItem.Checked = IsStartupEnabled();
            }
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            CloseActiveToast();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CloseActiveToast();
                if (_hotkeyWindow != null) { _hotkeyWindow.Dispose(); _hotkeyWindow = null; }
                if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); _trayIcon = null; }
                if (_appIcon != null) { _appIcon.Dispose(); _appIcon = null; }
            }
            base.Dispose(disposing);
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        private Icon CreateTrayIcon()
        {
            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) return exeIcon;
            }
            catch { }

            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Rectangle box = new Rectangle(1, 1, 30, 30);
                using (GraphicsPath path = UiHelper.CreateRoundedRect(box, 7))
                using (LinearGradientBrush grad = new LinearGradientBrush(box, Color.FromArgb(0, 198, 255), Color.FromArgb(0, 92, 230), 45f))
                {
                    g.FillPath(grad, path);
                }

                using (Pen pen = new Pen(Color.White, 2.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 8, 13, 8, 8); g.DrawLine(pen, 8, 8, 13, 8);
                    g.DrawLine(pen, 19, 8, 24, 8); g.DrawLine(pen, 24, 8, 24, 13);
                    g.DrawLine(pen, 8, 19, 8, 24); g.DrawLine(pen, 8, 24, 13, 24);
                    g.DrawLine(pen, 19, 24, 24, 24); g.DrawLine(pen, 24, 24, 24, 19);
                }

                using (SolidBrush dot = new SolidBrush(Color.FromArgb(255, 214, 10)))
                {
                    g.FillEllipse(dot, 12, 12, 8, 8);
                }

                IntPtr hIcon = bmp.GetHicon();
                try { return (Icon)Icon.FromHandle(hIcon).Clone(); }
                finally { DestroyIcon(hIcon); }
            }
        }
    }

    class PinWindowForm : Form
    {
        private readonly Bitmap _pinBitmap;
        private float _zoom = 1.0f;
        private bool _dragging;
        private Point _dragStartScreen;
        private Point _formStartLocation;
        private bool _hovered;

        public PinWindowForm(Bitmap bitmap)
        {
            _pinBitmap = bitmap;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Cursor = Cursors.SizeAll;
            BackColor = Color.Black;

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            float initZoom = 1.0f;
            if (_pinBitmap.Width > workArea.Width * 0.7f || _pinBitmap.Height > workArea.Height * 0.7f)
            {
                initZoom = Math.Min((workArea.Width * 0.7f) / _pinBitmap.Width, (workArea.Height * 0.7f) / _pinBitmap.Height);
            }
            _zoom = initZoom;
            ApplyZoomSize(false);

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem copyItem = new ToolStripMenuItem("複製到剪貼簿");
            copyItem.Click += delegate { TrayApplicationContext.CopyImageToClipboard(_pinBitmap); };

            ToolStripMenuItem resetZoomItem = new ToolStripMenuItem("恢復原始大小 (100%)");
            resetZoomItem.Click += delegate { _zoom = 1.0f; ApplyZoomSize(true); };

            ToolStripMenuItem resetOpacityItem = new ToolStripMenuItem("恢復不透明 (100%)");
            resetOpacityItem.Click += delegate { Opacity = 1.0; };

            ToolStripMenuItem closeItem = new ToolStripMenuItem("關閉貼圖 (Esc / 雙擊)");
            closeItem.Click += delegate { Close(); };

            menu.Items.Add(copyItem);
            menu.Items.Add(resetZoomItem);
            menu.Items.Add(resetOpacityItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(closeItem);
            ContextMenuStrip = menu;
        }

        private void ApplyZoomSize(bool keepCenter)
        {
            int newW = Math.Max(60, (int)Math.Round(_pinBitmap.Width * _zoom)) + 4;
            int newH = Math.Max(40, (int)Math.Round(_pinBitmap.Height * _zoom)) + 4;
            if (keepCenter)
            {
                int cx = Left + Width / 2;
                int cy = Top + Height / 2;
                Bounds = new Rectangle(cx - newW / 2, cy - newH / 2, newW, newH);
            }
            else Size = new Size(newW, newH);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _dragStartScreen = Cursor.Position;
                _formStartLocation = Location;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(_formStartLocation.X + (cur.X - _dragStartScreen.X), _formStartLocation.Y + (cur.Y - _dragStartScreen.Y));
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { if (e.Button == MouseButtons.Left) _dragging = false; base.OnMouseUp(e); }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Close(); base.OnMouseDoubleClick(e); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((Control.ModifierKeys & Keys.Control) == Keys.Control)
            {
                double delta = e.Delta > 0 ? 0.08 : -0.08;
                Opacity = Math.Max(0.2, Math.Min(1.0, Opacity + delta));
            }
            else
            {
                float factor = e.Delta > 0 ? 1.1f : 0.9f;
                _zoom = Math.Max(0.25f, Math.Min(3.5f, _zoom * factor));
                ApplyZoomSize(true);
            }
            base.OnMouseWheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Control && e.KeyCode == Keys.C) TrayApplicationContext.CopyImageToClipboard(_pinBitmap);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_pinBitmap, new Rectangle(2, 2, Width - 4, Height - 4));

            Color borderColor = _hovered ? Color.FromArgb(0, 198, 255) : Color.FromArgb(10, 132, 255);
            using (Pen borderPen = new Pen(borderColor, 2f)) { g.DrawRectangle(borderPen, 1, 1, Width - 2, Height - 2); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _pinBitmap != null) _pinBitmap.Dispose();
            base.Dispose(disposing);
        }
    }

    class CaptureToastForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;

        private readonly Bitmap _previewBitmap;
        private readonly string _fileName;
        private readonly System.Windows.Forms.Timer _autoCloseTimer;
        private readonly float _dpi;
        private Rectangle _closeRect;
        private Rectangle _pinBtnRect;
        private bool _hoverClose;
        private bool _hoverPin;
        private bool _hoverCard;

        public event EventHandler EditRequested;
        public event EventHandler PinRequested;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        public CaptureToastForm(Bitmap previewBitmap, string fileName)
        {
            _previewBitmap = previewBitmap;
            _fileName = fileName;

            _dpi = UiHelper.GetPrimaryScreenDpiScale(this);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(30, 32, 38);
            Size = new Size(S(366), S(102));
            Cursor = Cursors.Hand;
            DoubleBuffered = true;

            using (GraphicsPath roundPath = UiHelper.CreateRoundedRect(new Rectangle(0, 0, Width, Height), S(10)))
            {
                Region = new Region(roundPath);
            }

            _closeRect = new Rectangle(Width - S(30), S(8), S(22), S(22));
            _pinBtnRect = new Rectangle(Width - S(74), Height - S(34), S(60), S(24));

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(workArea.Right - Width - S(18), workArea.Bottom - Height - S(18));

            _autoCloseTimer = new System.Windows.Forms.Timer();
            _autoCloseTimer.Interval = 4800;
            _autoCloseTimer.Tick += delegate { _autoCloseTimer.Stop(); Close(); };
            _autoCloseTimer.Start();
        }

        protected override void OnMouseEnter(EventArgs e) { _hoverCard = true; _autoCloseTimer.Stop(); Invalidate(); base.OnMouseEnter(e); }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverCard = false; _hoverClose = false; _hoverPin = false;
            _autoCloseTimer.Interval = 2000;
            _autoCloseTimer.Start();
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool overClose = _closeRect.Contains(e.Location);
            bool overPin = _pinBtnRect.Contains(e.Location);
            if (overClose != _hoverClose || overPin != _hoverPin) { _hoverClose = overClose; _hoverPin = overPin; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (_closeRect.Contains(e.Location)) { Close(); return; }
                if (_pinBtnRect.Contains(e.Location))
                {
                    EventHandler pinHandler = PinRequested;
                    if (pinHandler != null) pinHandler(this, EventArgs.Empty);
                    return;
                }
                EventHandler handler = EditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            }
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color bgColor = _hoverCard ? Color.FromArgb(38, 42, 50) : Color.FromArgb(30, 32, 38);
            using (SolidBrush bg = new SolidBrush(bgColor)) { g.FillRectangle(bg, ClientRectangle); }
            using (SolidBrush accent = new SolidBrush(Color.FromArgb(10, 132, 255))) { g.FillRectangle(accent, 0, 0, S(4), Height); }

            Rectangle thumbBox = new Rectangle(S(14), S(14), S(96), S(74));
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(18, 20, 24))) { g.FillRectangle(tb, thumbBox); }
            if (_previewBitmap != null)
            {
                float ratio = Math.Min((float)thumbBox.Width / _previewBitmap.Width, (float)thumbBox.Height / _previewBitmap.Height);
                int dw = Math.Max(1, (int)(_previewBitmap.Width * ratio));
                int dh = Math.Max(1, (int)(_previewBitmap.Height * ratio));
                int dx = thumbBox.X + (thumbBox.Width - dw) / 2;
                int dy = thumbBox.Y + (thumbBox.Height - dh) / 2;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_previewBitmap, new Rectangle(dx, dy, dw, dh));
            }
            using (Pen tPen = new Pen(Color.FromArgb(58, 62, 72), 1f)) { g.DrawRectangle(tPen, thumbBox); }

            int textX = thumbBox.Right + S(12);
            int textW = Width - textX - S(34);

            using (Font titleFont = new Font("Microsoft JhengHei UI", Math.Max(12f, 13.5f * _dpi), FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font subFont = new Font("Microsoft JhengHei UI", Math.Max(11f, 12f * _dpi), FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font fileFont = new Font("Segoe UI", Math.Max(10f, 11f * _dpi), FontStyle.Regular, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g, "截圖已複製並儲存", titleFont, new Rectangle(textX, S(13), textW, S(24)), Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, "點擊卡片進行標註編輯", subFont, new Rectangle(textX, S(40), textW, S(22)), Color.FromArgb(90, 190, 255), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, _fileName, fileFont, new Rectangle(textX, S(68), _pinBtnRect.Left - textX - S(6), S(20)), Color.FromArgb(145, 150, 162), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            using (GraphicsPath pinPath = UiHelper.CreateRoundedRect(_pinBtnRect, S(5)))
            using (SolidBrush pinBg = new SolidBrush(_hoverPin ? Color.FromArgb(28, 146, 255) : Color.FromArgb(52, 58, 70)))
            using (Font pinFont = new Font("Microsoft JhengHei UI", Math.Max(11f, 11.5f * _dpi), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.FillPath(pinBg, pinPath);
                TextRenderer.DrawText(g, "釘選", pinFont, _pinBtnRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            using (Pen xPen = new Pen(_hoverClose ? Color.White : Color.FromArgb(140, 145, 158), S(1.5f)))
            {
                int m = S(6);
                g.DrawLine(xPen, _closeRect.Left + m, _closeRect.Top + m, _closeRect.Right - m, _closeRect.Bottom - m);
                g.DrawLine(xPen, _closeRect.Right - m, _closeRect.Top + m, _closeRect.Left + m, _closeRect.Bottom - m);
            }

            using (GraphicsPath borderPath = UiHelper.CreateRoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), S(10)))
            using (Pen bPen = new Pen(_hoverCard ? Color.FromArgb(85, 145, 220) : Color.FromArgb(62, 66, 76), 1f))
            {
                g.DrawPath(bPen, borderPath);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_autoCloseTimer != null) { _autoCloseTimer.Stop(); _autoCloseTimer.Dispose(); }
                if (_previewBitmap != null) _previewBitmap.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    enum AnnotationTool
    {
        Pen,
        Line,
        Arrow,
        Rectangle,
        Ellipse,
        Highlighter,
        StepNumber,
        Mosaic,
        Text
    }

    enum PillIconKind
    {
        None,
        Pen,
        Line,
        Arrow,
        Rect,
        Ellipse,
        Highlighter,
        StepNumber,
        Mosaic,
        Text,
        Undo,
        Pin,
        Check
    }

    class ModernPillButton : Control
    {
        private bool _hovered;
        private bool _pressed;
        private bool _active;
        private bool _isPrimary;
        private readonly float _dpi;
        private readonly Font _pillFont;

        public PillIconKind IconKind { get; set; }
        public bool IsActive { get { return _active; } set { _active = value; Invalidate(); } }
        public bool IsPrimary { get { return _isPrimary; } set { _isPrimary = value; Invalidate(); } }

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        public ModernPillButton(string text, PillIconKind iconKind, float dpi, bool isPrimary)
        {
            _dpi = dpi;
            _isPrimary = isPrimary;
            IconKind = iconKind;
            Text = text;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;

            _pillFont = new Font("Microsoft JhengHei UI", Math.Max(12f, 13f * _dpi), isPrimary ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            Font = _pillFont;

            Size textSize = TextRenderer.MeasureText(text, _pillFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            int iconSpace = iconKind == PillIconKind.None ? 0 : S(18);
            Height = Math.Max(S(34), textSize.Height + S(12));
            Width = textSize.Width + iconSpace + S(20);
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color bg;
            Color fg = Color.FromArgb(235, 238, 245);
            Color border = Color.Transparent;

            if (_isPrimary)
            {
                bg = _pressed ? Color.FromArgb(0, 100, 210) : (_hovered ? Color.FromArgb(28, 146, 255) : Color.FromArgb(10, 132, 255));
                fg = Color.White;
            }
            else if (_active) { bg = Color.FromArgb(10, 132, 255); fg = Color.White; }
            else if (_pressed) { bg = Color.FromArgb(56, 60, 70); }
            else if (_hovered) { bg = Color.FromArgb(52, 56, 66); border = Color.FromArgb(72, 78, 92); }
            else { bg = Color.FromArgb(40, 43, 50); }

            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = UiHelper.CreateRoundedRect(rect, S(7)))
            {
                using (SolidBrush brush = new SolidBrush(bg)) { g.FillPath(brush, path); }
                if (border != Color.Transparent)
                {
                    using (Pen pen = new Pen(border, 1f)) { g.DrawPath(pen, path); }
                }
            }

            int contentLeft = S(9);
            if (IconKind != PillIconKind.None)
            {
                int iconSize = S(13);
                int iconY = (Height - iconSize) / 2;
                DrawVectorIcon(g, IconKind, new Rectangle(contentLeft, iconY, iconSize, iconSize), fg);
                contentLeft += iconSize + S(5);
            }

            Rectangle textRect = new Rectangle(contentLeft, 0, Width - contentLeft - S(4), Height);
            TextRenderer.DrawText(g, Text, _pillFont, textRect, fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private void DrawVectorIcon(Graphics g, PillIconKind kind, Rectangle r, Color c)
        {
            using (Pen p = new Pen(c, Math.Max(1.4f, 1.5f * _dpi)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;

                if (kind == PillIconKind.Pen)
                {
                    g.DrawLine(p, r.Left + S(2), r.Bottom - S(2), r.Right - S(2), r.Top + S(2));
                    g.DrawLine(p, r.Left + S(1), r.Bottom - S(1), r.Left + S(5), r.Bottom - S(2));
                }
                else if (kind == PillIconKind.Line) { g.DrawLine(p, r.Left + S(2), r.Bottom - S(2), r.Right - S(2), r.Top + S(2)); }
                else if (kind == PillIconKind.Arrow)
                {
                    g.DrawLine(p, r.Left + S(2), r.Bottom - S(2), r.Right - S(2), r.Top + S(2));
                    g.DrawLine(p, r.Right - S(6), r.Top + S(2), r.Right - S(2), r.Top + S(2));
                    g.DrawLine(p, r.Right - S(2), r.Top + S(2), r.Right - S(2), r.Top + S(6));
                }
                else if (kind == PillIconKind.Rect) { g.DrawRectangle(p, r.Left + S(1), r.Top + S(2), r.Width - S(3), r.Height - S(5)); }
                else if (kind == PillIconKind.Ellipse) { g.DrawEllipse(p, r.Left + S(1), r.Top + S(2), r.Width - S(3), r.Height - S(4)); }
                else if (kind == PillIconKind.Highlighter)
                {
                    using (Pen hp = new Pen(Color.FromArgb(190, 255, 220, 40), Math.Max(3.5f, 4f * _dpi)))
                    {
                        hp.StartCap = LineCap.Flat; hp.EndCap = LineCap.Flat;
                        g.DrawLine(hp, r.Left + S(1), r.Top + r.Height / 2, r.Right - S(1), r.Top + r.Height / 2);
                    }
                    g.DrawLine(p, r.Left + S(1), r.Bottom - S(2), r.Right - S(1), r.Bottom - S(2));
                }
                else if (kind == PillIconKind.StepNumber)
                {
                    g.DrawEllipse(p, r.Left + S(1), r.Top + S(1), r.Width - S(2), r.Height - S(2));
                    int cx = r.Left + r.Width / 2;
                    g.DrawLine(p, cx, r.Top + S(4), cx, r.Bottom - S(4));
                }
                else if (kind == PillIconKind.Mosaic)
                {
                    int cell = Math.Max(2, r.Width / 3);
                    using (SolidBrush b1 = new SolidBrush(c))
                    using (SolidBrush b2 = new SolidBrush(Color.FromArgb(110, c)))
                    {
                        for (int gy = 0; gy < 3; gy++)
                            for (int gx = 0; gx < 3; gx++)
                                g.FillRectangle((gx + gy) % 2 == 0 ? b1 : b2, r.Left + gx * cell, r.Top + gy * cell, cell, cell);
                    }
                }
                else if (kind == PillIconKind.Text)
                {
                    int cx = r.Left + r.Width / 2;
                    g.DrawLine(p, r.Left + S(2), r.Top + S(2), r.Right - S(2), r.Top + S(2));
                    g.DrawLine(p, cx, r.Top + S(2), cx, r.Bottom - S(2));
                    g.DrawLine(p, cx - S(3), r.Bottom - S(2), cx + S(3), r.Bottom - S(2));
                }
                else if (kind == PillIconKind.Undo)
                {
                    g.DrawArc(p, r.Left + S(2), r.Top + S(3), r.Width - S(4), r.Height - S(4), 220, 210);
                    g.DrawLine(p, r.Left + S(2), r.Top + S(6), r.Left + S(2), r.Top + S(2));
                    g.DrawLine(p, r.Left + S(2), r.Top + S(6), r.Left + S(6), r.Top + S(6));
                }
                else if (kind == PillIconKind.Pin)
                {
                    g.DrawLine(p, r.Left + S(4), r.Top + S(2), r.Right - S(4), r.Top + S(2));
                    g.DrawLine(p, r.Left + r.Width / 2, r.Top + S(2), r.Left + r.Width / 2, r.Bottom - S(1));
                    g.DrawLine(p, r.Left + S(3), r.Top + S(7), r.Right - S(3), r.Top + S(7));
                }
                else if (kind == PillIconKind.Check)
                {
                    g.DrawLine(p, r.Left + S(1), r.Top + r.Height / 2, r.Left + S(5), r.Bottom - S(3));
                    g.DrawLine(p, r.Left + S(5), r.Bottom - S(3), r.Right - S(1), r.Top + S(3));
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _pillFont != null) _pillFont.Dispose();
            base.Dispose(disposing);
        }
    }

    class ColorDotButton : Control
    {
        private bool _hovered;
        private bool _active;
        private readonly float _dpi;
        public Color SwatchColor { get; private set; }
        public bool IsActive { get { return _active; } set { _active = value; Invalidate(); } }

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        public ColorDotButton(Color color, float dpi)
        {
            _dpi = dpi; SwatchColor = color; DoubleBuffered = true; Cursor = Cursors.Hand;
            Size = new Size(S(26), S(26));
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (_active || _hovered)
            {
                Color ring = _active ? Color.FromArgb(10, 132, 255) : Color.FromArgb(110, 118, 132);
                using (Pen rp = new Pen(ring, Math.Max(1.5f, 2f * _dpi)))
                {
                    int m = S(2);
                    g.DrawEllipse(rp, m, m, Width - m * 2 - 1, Height - m * 2 - 1);
                }
            }

            int pad = S(5);
            Rectangle dotRect = new Rectangle(pad, pad, Width - pad * 2 - 1, Height - pad * 2 - 1);
            using (SolidBrush b = new SolidBrush(SwatchColor)) { g.FillEllipse(b, dotRect); }
            if (SwatchColor.R < 40 && SwatchColor.G < 40 && SwatchColor.B < 40)
            {
                using (Pen p = new Pen(Color.FromArgb(120, 125, 135), 1f)) { g.DrawEllipse(p, dotRect); }
            }
        }
    }

    class SizeDotButton : Control
    {
        private bool _hovered;
        private bool _active;
        private readonly float _dpi;
        private readonly int _dotDiameter;
        public float StrokeThickness { get; private set; }
        public bool IsActive { get { return _active; } set { _active = value; Invalidate(); } }

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        public SizeDotButton(float thickness, int dotDiameter, float dpi)
        {
            _dpi = dpi; StrokeThickness = thickness; _dotDiameter = dotDiameter;
            DoubleBuffered = true; Cursor = Cursors.Hand; Size = new Size(S(28), S(28));
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (_active || _hovered)
            {
                Color bg = _active ? Color.FromArgb(64, 70, 84) : Color.FromArgb(46, 50, 60);
                using (GraphicsPath path = UiHelper.CreateRoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), S(6)))
                using (SolidBrush b = new SolidBrush(bg))
                {
                    g.FillPath(b, path);
                    if (_active)
                    {
                        using (Pen border = new Pen(Color.FromArgb(92, 100, 118), 1f))
                            g.DrawPath(border, path);
                    }
                }
            }

            int d = S(_dotDiameter);
            int x = (Width - d) / 2;
            int y = (Height - d) / 2;
            using (SolidBrush dot = new SolidBrush(_active ? Color.White : Color.FromArgb(200, 205, 215))) { g.FillEllipse(dot, x, y, d, d); }
        }
    }

    class AnnotationAction
    {
        public AnnotationTool Tool;
        public Color Color;
        public float Thickness;
        public bool IsDashed;
        public List<Point> Points;
        public Rectangle Rect;
        public Point StartPoint;
        public Point EndPoint;
        public string Text;
        public float FontSize;
        public int StepIndex;
    }

    class SegmentedToggle : Control
    {
        private readonly float _dpi;
        private readonly int _leftIcon;  // 1=rect, 3=solid line
        private readonly int _rightIcon; // 2=ellipse, 4=dashed line
        private int _selectedIndex;
        private int _hoverIndex = -1;

        public event EventHandler SelectedIndexChanged;

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set { if (_selectedIndex != value) { _selectedIndex = value; Invalidate(); } }
        }

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        public SegmentedToggle(int leftIcon, int rightIcon, float dpi)
        {
            _leftIcon = leftIcon;
            _rightIcon = rightIcon;
            _dpi = dpi;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Size = new Size(S(68), S(26));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = e.X < Width / 2 ? 0 : 1;
            if (_hoverIndex != idx) { _hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverIndex != -1) { _hoverIndex = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int idx = e.X < Width / 2 ? 0 : 1;
                if (_selectedIndex != idx)
                {
                    _selectedIndex = idx;
                    Invalidate();
                    EventHandler h = SelectedIndexChanged;
                    if (h != null) h(this, EventArgs.Empty);
                }
            }
            base.OnMouseDown(e);
        }

        private void DrawGlyph(Graphics g, int iconType, Rectangle cell, Color fg)
        {
            int cx = cell.Left + cell.Width / 2;
            int cy = cell.Top + cell.Height / 2;
            using (Pen p = new Pen(fg, Math.Max(1.5f, 1.5f * _dpi)))
            {
                if (iconType == 1)
                {
                    g.DrawRectangle(p, cx - S(6), cy - S(4.5f), S(12), S(9));
                }
                else if (iconType == 2)
                {
                    g.DrawEllipse(p, cx - S(6), cy - S(4.5f), S(12), S(9));
                }
                else if (iconType == 3)
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, cx - S(7), cy, cx + S(7), cy);
                }
                else if (iconType == 4)
                {
                    p.DashStyle = DashStyle.Custom;
                    p.DashPattern = new float[] { 2.4f, 2f };
                    g.DrawLine(p, cx - S(7), cy, cx + S(7), cy);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // 外框底座
            using (GraphicsPath outer = UiHelper.CreateRoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), S(6)))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(32, 36, 44)))
            using (Pen border = new Pen(Color.FromArgb(52, 57, 68), 1f))
            {
                g.FillPath(bg, outer);
                g.DrawPath(border, outer);
            }

            int pad = S(2);
            int halfW = (Width - pad * 2) / 2;
            Rectangle leftCell = new Rectangle(pad, pad, halfW, Height - pad * 2);
            Rectangle rightCell = new Rectangle(pad + halfW, pad, Width - pad * 2 - halfW, Height - pad * 2);

            for (int i = 0; i < 2; i++)
            {
                Rectangle cell = (i == 0) ? leftCell : rightCell;
                bool active = (_selectedIndex == i);
                bool hovered = (_hoverIndex == i && !active);
                if (active || hovered)
                {
                    Color fill = active ? Color.FromArgb(68, 75, 90) : Color.FromArgb(46, 51, 62);
                    using (GraphicsPath pill = UiHelper.CreateRoundedRect(new Rectangle(cell.X, cell.Y, cell.Width - 1, cell.Height - 1), S(4)))
                    using (SolidBrush sb = new SolidBrush(fill))
                    {
                        g.FillPath(sb, pill);
                    }
                }
                Color fg = active ? Color.White : Color.FromArgb(165, 174, 190);
                DrawGlyph(g, (i == 0) ? _leftIcon : _rightIcon, cell, fg);
            }
        }
    }

    enum TextDragMode { None, Move, Resize }

    class ImeProxyTextBox : TextBox
    {
        private const int WM_IME_STARTCOMPOSITION = 0x010D;
        private const int WM_IME_COMPOSITION = 0x010F;
        private const int CFS_POINT = 0x0002;
        private const int CFS_CANDIDATEPOS = 0x0040;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COMPOSITIONFORM
        {
            public int dwStyle;
            public POINT ptCurrentPos;
            public RECT rcArea;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CANDIDATEFORM
        {
            public int dwIndex;
            public int dwStyle;
            public POINT ptCurrentPos;
            public RECT rcArea;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetContext(IntPtr hWnd);

        [DllImport("imm32.dll")]
        private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);

        [DllImport("imm32.dll")]
        private static extern bool ImmSetCompositionWindow(IntPtr hIMC, ref COMPOSITIONFORM lpCompForm);

        [DllImport("imm32.dll")]
        private static extern bool ImmSetCandidateWindow(IntPtr hIMC, ref CANDIDATEFORM lpCandidate);

        private void ApplyInvisibleRegion()
        {
            if (!IsHandleCreated) return;
            IntPtr rgn = CreateRectRgn(0, 0, 0, 0);
            if (rgn != IntPtr.Zero)
            {
                if (SetWindowRgn(Handle, rgn, false) == 0)
                {
                    DeleteObject(rgn);
                }
            }
        }

        public void SyncImePosition()
        {
            if (!IsHandleCreated) return;
            IntPtr hImc = ImmGetContext(Handle);
            if (hImc == IntPtr.Zero) return;
            try
            {
                COMPOSITIONFORM cf = new COMPOSITIONFORM();
                cf.dwStyle = CFS_POINT;
                cf.ptCurrentPos = new POINT { x = 0, y = 0 };
                ImmSetCompositionWindow(hImc, ref cf);

                CANDIDATEFORM cand = new CANDIDATEFORM();
                cand.dwIndex = 0;
                cand.dwStyle = CFS_CANDIDATEPOS;
                cand.ptCurrentPos = new POINT { x = 0, y = Math.Max(20, Height) };
                ImmSetCandidateWindow(hImc, ref cand);
            }
            finally
            {
                ImmReleaseContext(Handle, hImc);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyInvisibleRegion();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ApplyInvisibleRegion();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_IME_STARTCOMPOSITION || m.Msg == WM_IME_COMPOSITION)
            {
                SyncImePosition();
            }
            base.WndProc(ref m);
        }
    }

    class EditorForm : Form
    {
        private readonly Bitmap _originalBitmap;
        private readonly string _filePath;
        private readonly Icon _ownedIcon;
        private readonly List<AnnotationAction> _actions = new List<AnnotationAction>();
        private AnnotationAction _currentAction;

        private AnnotationTool _selectedTool = AnnotationTool.Pen;
        private AnnotationTool _selectedShapeTool = AnnotationTool.Rectangle;
        private bool _isDashedLine;
        private Color _selectedColor = Color.FromArgb(255, 59, 48);
        private float _selectedThickness = 4f;

        private readonly float _dpi;
        private readonly Panel _mainToolbar;
        private readonly Panel _subToolbar;
        private readonly DoubleBufferedPanel _canvas;
        private readonly Label _toolTipLabel;
        private readonly Label _statusLabel;
        private readonly ModernPillButton _undoBtn;
        private readonly ModernPillButton _pinBtn;
        private readonly ModernPillButton _saveBtn;
        private readonly ModernPillButton _shapeMainBtn;
        private readonly Panel _shapeSep;
        private readonly SegmentedToggle _shapeToggle;
        private readonly Panel _lineSep;
        private readonly SegmentedToggle _lineStyleToggle;
        private readonly ToolTip _subToolTip;
        private readonly int _subOptionsStartX;
        private readonly Dictionary<AnnotationTool, ModernPillButton> _toolButtons = new Dictionary<AnnotationTool, ModernPillButton>();
        private readonly List<ColorDotButton> _colorButtons = new List<ColorDotButton>();
        private readonly List<SizeDotButton> _sizeButtons = new List<SizeDotButton>();

        private float _scale = 1f;
        private float _fitScale = 1f;
        private PointF _imageOrigin = new PointF(0f, 0f);
        private Rectangle _imageDisplayRect;
        private bool _hasCustomZoom;

        private bool _isDrawing;
        private bool _isPanning;
        private bool _spaceDown;
        private Point _panStartMouse;
        private PointF _panStartOrigin;

        private Bitmap _cachedComposite;
        private bool _compositeDirty = true;

        private ImeProxyTextBox _activeTextBox;
        private Font _ownedTextBoxFont;
        private Rectangle _activeTextImgRect;
        private float _activeTextFontSize = 30f;
        private bool _activeTextAutoWidth = true;
        private int _editingExistingTextIndex = -1;
        private System.Windows.Forms.Timer _caretTimer;
        private bool _caretVisible = true;
        private Point _activeCaretCanvasPt;

        private int _selectedTextIndex = -1;
        private TextDragMode _textDragMode = TextDragMode.None;
        private Point _textDragStartImgPt;
        private Rectangle _textDragOrigRect;
        private float _textDragOrigFontSize;

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiHelper.EnableDarkTitleBar(Handle);
        }

        public EditorForm(Bitmap originalBitmap, string filePath, Icon appIcon)
        {
            _originalBitmap = originalBitmap;
            _filePath = filePath;
            _ownedIcon = appIcon;

            _dpi = UiHelper.GetPrimaryScreenDpiScale(this);

            Text = "QuickSnip 標註編輯 — " + Path.GetFileName(filePath);
            if (_ownedIcon != null) Icon = _ownedIcon;
            BackColor = Color.FromArgb(22, 24, 28);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            _mainToolbar = new Panel();
            _mainToolbar.Dock = DockStyle.Top;
            _mainToolbar.Height = S(50);
            _mainToolbar.BackColor = Color.FromArgb(32, 35, 42);
            _mainToolbar.Paint += delegate(object sender, PaintEventArgs pe)
            {
                using (Pen line = new Pen(Color.FromArgb(46, 50, 60), 1f))
                    pe.Graphics.DrawLine(line, 0, _mainToolbar.Height - 1, _mainToolbar.Width, _mainToolbar.Height - 1);
            };

            int x = S(12);
            x = AddToolButton("畫線", PillIconKind.Pen, AnnotationTool.Pen, x);
            x = AddToolButton("直線", PillIconKind.Line, AnnotationTool.Line, x);
            x = AddToolButton("箭頭", PillIconKind.Arrow, AnnotationTool.Arrow, x);

            _shapeMainBtn = new ModernPillButton("形狀", PillIconKind.Rect, _dpi, false);
            _shapeMainBtn.Location = new Point(x, (_mainToolbar.Height - _shapeMainBtn.Height) / 2);
            _shapeMainBtn.Click += delegate
            {
                CommitActiveTextBox();
                _selectedTool = _selectedShapeTool;
                _selectedTextIndex = -1;
                _canvas.Cursor = Cursors.Cross;
                UpdateToolbarHighlights();
                _canvas.Invalidate();
            };
            _mainToolbar.Controls.Add(_shapeMainBtn);
            x += _shapeMainBtn.Width + S(4);

            x = AddToolButton("螢光", PillIconKind.Highlighter, AnnotationTool.Highlighter, x);
            x = AddToolButton("序號", PillIconKind.StepNumber, AnnotationTool.StepNumber, x);
            x = AddToolButton("馬賽克", PillIconKind.Mosaic, AnnotationTool.Mosaic, x);
            x = AddToolButton("文字", PillIconKind.Text, AnnotationTool.Text, x);

            _undoBtn = new ModernPillButton("復原", PillIconKind.Undo, _dpi, false);
            _undoBtn.Click += delegate { UndoLastAction(); };
            _mainToolbar.Controls.Add(_undoBtn);

            _pinBtn = new ModernPillButton("釘選", PillIconKind.Pin, _dpi, false);
            _pinBtn.Click += delegate { PinEditedImage(); };
            _mainToolbar.Controls.Add(_pinBtn);

            _saveBtn = new ModernPillButton("儲存並複製", PillIconKind.Check, _dpi, true);
            _saveBtn.Click += delegate { SaveAndClose(); };
            _mainToolbar.Controls.Add(_saveBtn);

            _mainToolbar.Resize += delegate { PositionRightToolbarButtons(); };

            _subToolbar = new Panel();
            _subToolbar.Dock = DockStyle.Top;
            _subToolbar.Height = S(40);
            _subToolbar.BackColor = Color.FromArgb(26, 29, 35);
            _subToolbar.Paint += delegate(object sender, PaintEventArgs pe)
            {
                using (Pen line = new Pen(Color.FromArgb(44, 48, 58), 1f))
                    pe.Graphics.DrawLine(line, 0, _subToolbar.Height - 1, _subToolbar.Width, _subToolbar.Height - 1);
            };

            _subToolTip = new ToolTip();
            _subToolTip.InitialDelay = 250;

            int sx = S(14);
            Color[] colors = new Color[]
            {
                Color.FromArgb(255, 59, 48), Color.FromArgb(255, 204, 0),
                Color.FromArgb(10, 132, 255), Color.FromArgb(48, 209, 88),
                Color.White, Color.FromArgb(24, 24, 28)
            };
            int dotY = (_subToolbar.Height - S(26)) / 2;
            for (int i = 0; i < colors.Length; i++)
            {
                ColorDotButton cBtn = new ColorDotButton(colors[i], _dpi);
                cBtn.Location = new Point(sx, dotY);
                cBtn.Click += delegate(object s, EventArgs args)
                {
                    _selectedColor = ((ColorDotButton)s).SwatchColor;
                    ApplyStyleToSelectedText();
                    UpdateToolbarHighlights();
                };
                _subToolbar.Controls.Add(cBtn);
                _colorButtons.Add(cBtn);
                sx += cBtn.Width + S(2);
            }

            sx += S(8);
            Panel colorSizeSep = CreateSubDivider(sx);
            _subToolbar.Controls.Add(colorSizeSep);
            sx += S(12);

            float[] thicknesses = new float[] { 2f, 4f, 8f };
            int[] diameters = new int[] { 5, 9, 13 };
            int sizeY = (_subToolbar.Height - S(28)) / 2;
            for (int i = 0; i < thicknesses.Length; i++)
            {
                SizeDotButton sBtn = new SizeDotButton(thicknesses[i], diameters[i], _dpi);
                sBtn.Location = new Point(sx, sizeY);
                sBtn.Click += delegate(object s, EventArgs args)
                {
                    _selectedThickness = ((SizeDotButton)s).StrokeThickness;
                    ApplyStyleToSelectedText();
                    UpdateToolbarHighlights();
                };
                _subToolbar.Controls.Add(sBtn);
                _sizeButtons.Add(sBtn);
                sx += sBtn.Width + S(2);
            }

            sx += S(8);
            _subOptionsStartX = sx;

            _shapeSep = CreateSubDivider(sx);
            _subToolbar.Controls.Add(_shapeSep);

            _shapeToggle = new SegmentedToggle(1, 2, _dpi);
            _shapeToggle.SelectedIndexChanged += delegate
            {
                _selectedShapeTool = (_shapeToggle.SelectedIndex == 0) ? AnnotationTool.Rectangle : AnnotationTool.Ellipse;
                _selectedTool = _selectedShapeTool;
                UpdateToolbarHighlights();
            };
            _subToolTip.SetToolTip(_shapeToggle, "切換形狀：矩形 / 橢圓");
            _subToolbar.Controls.Add(_shapeToggle);

            _lineSep = CreateSubDivider(sx);
            _subToolbar.Controls.Add(_lineSep);

            _lineStyleToggle = new SegmentedToggle(3, 4, _dpi);
            _lineStyleToggle.SelectedIndexChanged += delegate
            {
                _isDashedLine = (_lineStyleToggle.SelectedIndex == 1);
                UpdateToolbarHighlights();
            };
            _subToolTip.SetToolTip(_lineStyleToggle, "切換線型：實線 / 虛線");
            _subToolbar.Controls.Add(_lineStyleToggle);

            _toolTipLabel = new Label();
            _toolTipLabel.ForeColor = Color.FromArgb(124, 132, 148);
            _toolTipLabel.Font = new Font("Microsoft JhengHei UI", Math.Max(11f, 11.5f * _dpi), FontStyle.Regular, GraphicsUnit.Pixel);
            _toolTipLabel.AutoSize = true;
            _toolTipLabel.Location = new Point(sx, (_subToolbar.Height - S(18)) / 2);
            _subToolbar.Controls.Add(_toolTipLabel);

            int rightGroupW = _undoBtn.Width + _pinBtn.Width + _saveBtn.Width + S(36);
            int requiredW = x + rightGroupW + S(24);
            int minW = Math.Max(S(880), requiredW);
            int minH = S(480);
            MinimumSize = new Size(minW, minH);

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            int targetW = Math.Min(workArea.Width - S(40), Math.Max(minW, _originalBitmap.Width + S(80)));
            int targetH = Math.Min(workArea.Height - S(60), Math.Max(minH, _originalBitmap.Height + S(190)));
            Size = new Size(targetW, targetH);

            Panel statusBar = new Panel();
            statusBar.Dock = DockStyle.Bottom;
            statusBar.Height = S(32);
            statusBar.BackColor = Color.FromArgb(28, 30, 36);
            statusBar.Paint += delegate(object sender, PaintEventArgs pe)
            {
                using (Pen line = new Pen(Color.FromArgb(46, 50, 60), 1f))
                    pe.Graphics.DrawLine(line, 0, 0, statusBar.Width, 0);
            };

            Panel zoomBar = new Panel();
            zoomBar.Dock = DockStyle.Right;
            zoomBar.Width = S(210);
            zoomBar.BackColor = Color.Transparent;

            Button zoomOutBtn = CreateStatusZoomButton("－", S(4), S(32));
            zoomOutBtn.Click += delegate { ZoomAtCanvasCenter(_scale / 1.25f); };

            Button zoom100Btn = CreateStatusZoomButton("100%", S(40), S(54));
            zoom100Btn.Click += delegate { SetZoom100(); };

            Button zoomInBtn = CreateStatusZoomButton("＋", S(98), S(32));
            zoomInBtn.Click += delegate { ZoomAtCanvasCenter(_scale * 1.25f); };

            Button zoomFitBtn = CreateStatusZoomButton("適合視窗", S(134), S(68));
            zoomFitBtn.Click += delegate { FitToWindow(); };

            zoomBar.Controls.Add(zoomOutBtn);
            zoomBar.Controls.Add(zoom100Btn);
            zoomBar.Controls.Add(zoomInBtn);
            zoomBar.Controls.Add(zoomFitBtn);

            _statusLabel = new Label();
            _statusLabel.Dock = DockStyle.Fill;
            _statusLabel.ForeColor = Color.FromArgb(150, 158, 172);
            _statusLabel.Font = new Font("Microsoft JhengHei UI", Math.Max(11f, 12f * _dpi), FontStyle.Regular, GraphicsUnit.Pixel);
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            _statusLabel.Padding = new Padding(S(14), 0, 0, 0);

            statusBar.Controls.Add(_statusLabel);
            statusBar.Controls.Add(zoomBar);

            _canvas = new DoubleBufferedPanel();
            _canvas.Dock = DockStyle.Fill;
            _canvas.BackColor = Color.FromArgb(20, 22, 26);
            _canvas.Cursor = Cursors.Cross;
            _canvas.Paint += OnCanvasPaint;
            _canvas.Resize += delegate
            {
                if (!_hasCustomZoom) FitToWindow();
                else
                {
                    ClampPan();
                    UpdateImageDisplayRect();
                    RepositionActiveTextBox();
                    _canvas.Invalidate();
                }
            };
            _canvas.MouseDown += OnCanvasMouseDown;
            _canvas.MouseMove += OnCanvasMouseMove;
            _canvas.MouseUp += OnCanvasMouseUp;
            _canvas.MouseDoubleClick += OnCanvasDoubleClick;

            Controls.Add(_canvas);
            Controls.Add(_subToolbar);
            Controls.Add(_mainToolbar);
            Controls.Add(statusBar);

            UpdateToolbarHighlights();
            PositionRightToolbarButtons();
            FitToWindow();
        }

        private Button CreateStatusZoomButton(string text, int left, int width)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Color.FromArgb(58, 63, 74);
            btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(52, 58, 70);
            btn.BackColor = Color.FromArgb(38, 42, 50);
            btn.ForeColor = Color.FromArgb(220, 226, 238);
            btn.Font = new Font("Microsoft JhengHei UI", Math.Max(10.5f, 11f * _dpi), FontStyle.Regular, GraphicsUnit.Pixel);
            btn.Cursor = Cursors.Hand;
            btn.TabStop = false;
            btn.Bounds = new Rectangle(left, S(4), width, S(24));
            return btn;
        }

        private void UpdateZoomStatusText()
        {
            if (_statusLabel == null) return;
            int pct = (int)Math.Round(_scale * 100f);
            _statusLabel.Text = string.Format(
                "原始尺寸 {0} × {1}   •   縮放 {2}%   •   滾輪縮放 / 右鍵拖曳移動   •   Ctrl+Z 復原   •   點擊「儲存並複製」才寫入檔案",
                _originalBitmap.Width, _originalBitmap.Height, pct);
        }

        private void UpdateImageDisplayRect()
        {
            int drawW = Math.Max(1, (int)Math.Round(_originalBitmap.Width * _scale));
            int drawH = Math.Max(1, (int)Math.Round(_originalBitmap.Height * _scale));
            _imageDisplayRect = new Rectangle((int)Math.Round(_imageOrigin.X), (int)Math.Round(_imageOrigin.Y), drawW, drawH);
        }

        private void ClampPan()
        {
            if (_canvas == null || _canvas.ClientSize.Width <= 0 || _canvas.ClientSize.Height <= 0) return;
            int pad = S(22);
            float drawW = _originalBitmap.Width * _scale;
            float drawH = _originalBitmap.Height * _scale;

            if (drawW <= _canvas.ClientSize.Width)
            {
                _imageOrigin.X = (_canvas.ClientSize.Width - drawW) / 2f;
            }
            else
            {
                float minX = _canvas.ClientSize.Width - drawW - pad;
                float maxX = pad;
                if (_imageOrigin.X < minX) _imageOrigin.X = minX;
                if (_imageOrigin.X > maxX) _imageOrigin.X = maxX;
            }

            if (drawH <= _canvas.ClientSize.Height)
            {
                _imageOrigin.Y = (_canvas.ClientSize.Height - drawH) / 2f;
            }
            else
            {
                float minY = _canvas.ClientSize.Height - drawH - pad;
                float maxY = pad;
                if (_imageOrigin.Y < minY) _imageOrigin.Y = minY;
                if (_imageOrigin.Y > maxY) _imageOrigin.Y = maxY;
            }
        }

        private void FitToWindow()
        {
            if (_canvas == null || _canvas.ClientSize.Width <= 0 || _canvas.ClientSize.Height <= 0) return;
            int pad = S(22);
            int availW = Math.Max(10, _canvas.ClientSize.Width - pad * 2);
            int availH = Math.Max(10, _canvas.ClientSize.Height - pad * 2);

            float scaleX = (float)availW / _originalBitmap.Width;
            float scaleY = (float)availH / _originalBitmap.Height;
            _fitScale = Math.Min(1f, Math.Min(scaleX, scaleY));
            _scale = _fitScale;
            _hasCustomZoom = false;

            float drawW = _originalBitmap.Width * _scale;
            float drawH = _originalBitmap.Height * _scale;
            _imageOrigin = new PointF((_canvas.ClientSize.Width - drawW) / 2f, (_canvas.ClientSize.Height - drawH) / 2f);
            UpdateImageDisplayRect();
            RepositionActiveTextBox();
            UpdateZoomStatusText();
            _canvas.Invalidate();
        }

        private void SetZoom100()
        {
            if (_canvas == null || _canvas.ClientSize.Width <= 0) return;
            _hasCustomZoom = true;
            _scale = 1f;
            int pad = S(22);
            float drawW = _originalBitmap.Width;
            float drawH = _originalBitmap.Height;
            float ox = (drawW <= _canvas.ClientSize.Width) ? (_canvas.ClientSize.Width - drawW) / 2f : pad;
            float oy = (drawH <= _canvas.ClientSize.Height) ? (_canvas.ClientSize.Height - drawH) / 2f : pad;
            _imageOrigin = new PointF(ox, oy);
            ClampPan();
            UpdateImageDisplayRect();
            RepositionActiveTextBox();
            UpdateZoomStatusText();
            _canvas.Invalidate();
        }

        private void ZoomAtCanvasCenter(float newScale)
        {
            if (_canvas == null) return;
            ZoomAt(new Point(_canvas.ClientSize.Width / 2, _canvas.ClientSize.Height / 2), newScale);
        }

        private void ZoomAt(Point canvasPt, float newScale)
        {
            float clamped = Math.Max(0.05f, Math.Min(6.0f, newScale));
            if (Math.Abs(clamped - _scale) < 0.0005f) return;

            float imgX = (canvasPt.X - _imageOrigin.X) / _scale;
            float imgY = (canvasPt.Y - _imageOrigin.Y) / _scale;

            _scale = clamped;
            _hasCustomZoom = true;
            _imageOrigin = new PointF(canvasPt.X - imgX * _scale, canvasPt.Y - imgY * _scale);
            ClampPan();
            UpdateImageDisplayRect();
            RepositionActiveTextBox();
            UpdateZoomStatusText();
            _canvas.Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_canvas != null && (_activeTextBox == null || !_activeTextBox.Focused))
            {
                Point canvasPt = _canvas.PointToClient(Cursor.Position);
                if (_canvas.ClientRectangle.Contains(canvasPt))
                {
                    float factor = e.Delta > 0 ? 1.15f : (1f / 1.15f);
                    ZoomAt(canvasPt, _scale * factor);
                    return;
                }
            }
            base.OnMouseWheel(e);
        }

        private void InvalidateCompositeCache()
        {
            _compositeDirty = true;
        }

        private Bitmap GetCompositeBitmap()
        {
            if (_cachedComposite == null || _compositeDirty)
            {
                if (_cachedComposite != null) _cachedComposite.Dispose();
                _cachedComposite = RenderCompositeBitmap(false);
                _compositeDirty = false;
            }
            return _cachedComposite;
        }

        private int AddToolButton(string text, PillIconKind iconKind, AnnotationTool tool, int x)
        {
            ModernPillButton btn = new ModernPillButton(text, iconKind, _dpi, false);
            btn.Location = new Point(x, (_mainToolbar.Height - btn.Height) / 2);
            btn.Click += delegate
            {
                CommitActiveTextBox();
                _selectedTool = tool;
                if (tool == AnnotationTool.Highlighter && _selectedColor.ToArgb() == Color.FromArgb(24, 24, 28).ToArgb())
                    _selectedColor = Color.FromArgb(255, 204, 0);
                if (tool != AnnotationTool.Text) _selectedTextIndex = -1;
                _canvas.Cursor = (tool == AnnotationTool.Text) ? Cursors.IBeam : Cursors.Cross;
                UpdateToolbarHighlights();
                _canvas.Invalidate();
            };
            _mainToolbar.Controls.Add(btn);
            _toolButtons[tool] = btn;
            return x + btn.Width + S(4);
        }

        private void PositionRightToolbarButtons()
        {
            if (_saveBtn == null || _pinBtn == null || _undoBtn == null || _mainToolbar == null) return;
            int right = _mainToolbar.Width - S(12);
            _saveBtn.Location = new Point(right - _saveBtn.Width, (_mainToolbar.Height - _saveBtn.Height) / 2);
            right = _saveBtn.Left - S(6);
            _pinBtn.Location = new Point(right - _pinBtn.Width, (_mainToolbar.Height - _pinBtn.Height) / 2);
            right = _pinBtn.Left - S(6);
            _undoBtn.Location = new Point(right - _undoBtn.Width, (_mainToolbar.Height - _undoBtn.Height) / 2);
        }

        private float GetCurrentTextFontSize() { return _selectedThickness <= 2.5f ? 20f : (_selectedThickness <= 5f ? 30f : 44f); }
        private float GetCurrentStepRadius() { return _selectedThickness <= 2.5f ? 13f : (_selectedThickness <= 5f ? 17f : 23f); }

        private int GetNextStepNumber()
        {
            int count = 0;
            for (int i = 0; i < _actions.Count; i++) if (_actions[i].Tool == AnnotationTool.StepNumber) count++;
            return count + 1;
        }

        private void ApplyStyleToSelectedText()
        {
            if (_selectedTextIndex >= 0 && _selectedTextIndex < _actions.Count)
            {
                AnnotationAction act = _actions[_selectedTextIndex];
                if (act.Tool == AnnotationTool.Text)
                {
                    float oldFontSize = act.FontSize > 0 ? act.FontSize : 28f;
                    float newFontSize = GetCurrentTextFontSize();
                    act.Color = _selectedColor;
                    act.FontSize = newFontSize;
                    if (Math.Abs(newFontSize - oldFontSize) > 0.1f)
                    {
                        float ratio = newFontSize / oldFontSize;
                        int newW = Math.Max(40, Math.Min(_originalBitmap.Width - act.Rect.X, (int)Math.Round(act.Rect.Width * ratio)));
                        int newH = Math.Max(24, Math.Min(_originalBitmap.Height - act.Rect.Y, (int)Math.Round(act.Rect.Height * ratio)));
                        act.Rect = new Rectangle(act.Rect.X, act.Rect.Y, newW, newH);
                    }
                    InvalidateCompositeCache();
                    _canvas.Invalidate();
                }
            }
        }

        private Panel CreateSubDivider(int x)
        {
            Panel sep = new Panel();
            sep.Size = new Size(1, S(18));
            sep.Location = new Point(x, (_subToolbar.Height - S(18)) / 2);
            sep.BackColor = Color.FromArgb(52, 57, 68);
            return sep;
        }

        private void UpdateToolHintText()
        {
            if (_toolTipLabel == null) return;
            if (_selectedTool == AnnotationTool.Line || _selectedTool == AnnotationTool.Arrow)
                _toolTipLabel.Text = "Shift 鎖定角度";
            else if (_selectedTool == AnnotationTool.Highlighter)
                _toolTipLabel.Text = "Shift 畫直條重點";
            else if (_selectedTool == AnnotationTool.StepNumber)
                _toolTipLabel.Text = string.Format("點擊放置 #{0}", GetNextStepNumber());
            else if (_selectedTool == AnnotationTool.Text)
                _toolTipLabel.Text = "點框外 / Ctrl+Enter 確認 · 雙擊重編 · Del 刪除";
            else if (_selectedTool == AnnotationTool.Mosaic)
                _toolTipLabel.Text = "拖曳框選打碼區域";
            else
                _toolTipLabel.Text = "";
        }

        private void UpdateToolbarHighlights()
        {
            foreach (KeyValuePair<AnnotationTool, ModernPillButton> kv in _toolButtons) kv.Value.IsActive = (kv.Key == _selectedTool);
            bool isShapeTool = (_selectedTool == AnnotationTool.Rectangle || _selectedTool == AnnotationTool.Ellipse);
            if (_shapeMainBtn != null) _shapeMainBtn.IsActive = isShapeTool;
            for (int i = 0; i < _colorButtons.Count; i++) _colorButtons[i].IsActive = (_colorButtons[i].SwatchColor.ToArgb() == _selectedColor.ToArgb());
            for (int i = 0; i < _sizeButtons.Count; i++) _sizeButtons[i].IsActive = (Math.Abs(_sizeButtons[i].StrokeThickness - _selectedThickness) < 0.1f);

            bool supportsLineStyle = (_selectedTool == AnnotationTool.Pen || _selectedTool == AnnotationTool.Line ||
                                      _selectedTool == AnnotationTool.Arrow || isShapeTool);
            int curX = _subOptionsStartX;
            int segY = (_subToolbar.Height - S(26)) / 2;
            if (_shapeToggle != null)
            {
                _shapeSep.Visible = isShapeTool;
                _shapeToggle.Visible = isShapeTool;
                if (isShapeTool)
                {
                    _shapeSep.Location = new Point(curX, (_subToolbar.Height - _shapeSep.Height) / 2);
                    curX += S(12);
                    _shapeToggle.Location = new Point(curX, segY);
                    _shapeToggle.SelectedIndex = (_selectedTool == AnnotationTool.Rectangle) ? 0 : 1;
                    curX += _shapeToggle.Width + S(10);
                }
            }
            if (_lineStyleToggle != null)
            {
                _lineSep.Visible = supportsLineStyle;
                _lineStyleToggle.Visible = supportsLineStyle;
                if (supportsLineStyle)
                {
                    _lineSep.Location = new Point(curX, (_subToolbar.Height - _lineSep.Height) / 2);
                    curX += S(12);
                    _lineStyleToggle.Location = new Point(curX, segY);
                    _lineStyleToggle.SelectedIndex = _isDashedLine ? 1 : 0;
                    curX += _lineStyleToggle.Width + S(10);
                }
            }
            if (_toolTipLabel != null)
            {
                _toolTipLabel.Location = new Point(curX + S(6), (_subToolbar.Height - S(18)) / 2);
            }

            UpdateToolHintText();
            UpdateActiveTextBoxStyle();
        }

        private void UpdateActiveTextBoxStyle()
        {
            if (_activeTextBox == null || _activeTextBox.IsDisposed) return;
            _activeTextFontSize = GetCurrentTextFontSize();
            AutoFitActiveTextRect();
            SyncHiddenImeBoxPosition();
            _canvas.Invalidate();
            if (!_activeTextBox.Focused)
            {
                try { _activeTextBox.Focus(); } catch { }
            }
        }

        private Rectangle ImageToCanvasRect(Rectangle imgRect)
        {
            int x = _imageDisplayRect.Left + (int)Math.Round(imgRect.X * _scale);
            int y = _imageDisplayRect.Top + (int)Math.Round(imgRect.Y * _scale);
            int w = Math.Max(S(50), (int)Math.Round(imgRect.Width * _scale));
            int h = Math.Max(S(28), (int)Math.Round(imgRect.Height * _scale));
            return new Rectangle(x, y, w, h);
        }

        private Rectangle GetResizeHandleCanvasRect(Rectangle imgRect)
        {
            Rectangle cr = ImageToCanvasRect(imgRect);
            int hs = S(10);
            return new Rectangle(cr.Right - hs / 2, cr.Bottom - hs / 2, hs, hs);
        }

        private int HitTestTextAnnotation(Point canvasPt)
        {
            for (int i = _actions.Count - 1; i >= 0; i--)
            {
                if (_actions[i].Tool == AnnotationTool.Text && !string.IsNullOrEmpty(_actions[i].Text))
                {
                    Rectangle cr = ImageToCanvasRect(_actions[i].Rect);
                    cr.Inflate(S(4), S(4));
                    if (cr.Contains(canvasPt)) return i;
                }
            }
            return -1;
        }

        private void RepositionActiveTextBox()
        {
            if (_activeTextBox != null && !_activeTextBox.IsDisposed)
            {
                SyncHiddenImeBoxPosition();
                _canvas.Invalidate();
            }
        }

        private void SyncHiddenImeBoxPosition()
        {
            if (_activeTextBox == null || _activeTextBox.IsDisposed) return;
            Rectangle cr = ImageToCanvasRect(_activeTextImgRect);
            float fontSize = _activeTextFontSize > 0 ? _activeTextFontSize : GetCurrentTextFontSize();
            float displayPx = Math.Max(12f, fontSize * _scale);
            int boxH = Math.Max(S(28), (int)Math.Ceiling(displayPx * 1.4f));
            int boxW = Math.Max(S(220), Math.Min(S(320), cr.Width));

            int imeX = _activeCaretCanvasPt.X > 0 ? _activeCaretCanvasPt.X : cr.Left;
            int imeY = _activeCaretCanvasPt.Y > 0 ? _activeCaretCanvasPt.Y : cr.Top;
            imeX = Math.Max(0, Math.Min(Math.Max(0, _canvas.ClientSize.Width - S(40)), imeX));
            imeY = Math.Max(0, Math.Min(Math.Max(0, _canvas.ClientSize.Height - boxH), imeY));

            if (_ownedTextBoxFont == null || Math.Abs(_ownedTextBoxFont.Size - displayPx) > 0.5f)
            {
                Font newFont = new Font("Microsoft JhengHei UI", displayPx, FontStyle.Bold, GraphicsUnit.Pixel);
                _activeTextBox.Font = newFont;
                if (_ownedTextBoxFont != null) _ownedTextBoxFont.Dispose();
                _ownedTextBoxFont = newFont;
            }
            _activeTextBox.Bounds = new Rectangle(imeX, imeY, boxW, boxH);
            _activeTextBox.SyncImePosition();
        }

        private void AutoFitActiveTextRect()
        {
            if (_activeTextBox == null || _activeTextBox.IsDisposed) return;
            string text = _activeTextBox.Text ?? "";
            float fontSize = _activeTextFontSize > 0 ? _activeTextFontSize : GetCurrentTextFontSize();
            int minW = Math.Max(80, (int)Math.Ceiling(fontSize * 3.2f));
            int minH = Math.Max(34, (int)Math.Ceiling(fontSize * 1.45f));
            int maxAllowedW = Math.Max(minW, _originalBitmap.Width - _activeTextImgRect.X - 6);

            using (Bitmap tmp = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(tmp))
            using (Font font = new Font("Microsoft JhengHei UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip;
                string sample = text.Length > 0 ? text : "輸入文字";
                if (text.EndsWith("\n")) sample = text + " ";

                if (_activeTextAutoWidth)
                {
                    SizeF measured = g.MeasureString(sample, font, maxAllowedW, sf);
                    int newW = Math.Max(minW, Math.Min(maxAllowedW, (int)Math.Ceiling(measured.Width) + 20));
                    int newH = Math.Max(minH, (int)Math.Ceiling(measured.Height) + 12);
                    _activeTextImgRect = new Rectangle(_activeTextImgRect.X, _activeTextImgRect.Y, newW, newH);
                }
                else
                {
                    int fixedW = Math.Max(minW, _activeTextImgRect.Width);
                    SizeF measured = g.MeasureString(sample, font, fixedW, sf);
                    int newH = Math.Max(_activeTextImgRect.Height, Math.Max(minH, (int)Math.Ceiling(measured.Height) + 12));
                    _activeTextImgRect = new Rectangle(_activeTextImgRect.X, _activeTextImgRect.Y, fixedW, newH);
                }
            }
        }

        private void OpenInlineTextBox(Rectangle imgRect, string initialText, int existingIndex, bool autoWidth)
        {
            CommitActiveTextBox();
            _activeTextImgRect = imgRect;
            _activeTextAutoWidth = autoWidth;
            _editingExistingTextIndex = existingIndex;
            _selectedTextIndex = -1;
            _activeTextFontSize = (existingIndex >= 0 && existingIndex < _actions.Count && _actions[existingIndex].FontSize > 0)
                ? _actions[existingIndex].FontSize
                : GetCurrentTextFontSize();
            InvalidateCompositeCache();

            ImeProxyTextBox tb = new ImeProxyTextBox();
            tb.Multiline = true; tb.WordWrap = true; tb.AcceptsReturn = true;
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = Color.FromArgb(24, 26, 32);
            tb.ForeColor = Color.White;
            tb.Text = initialText ?? "";
            tb.SelectionStart = tb.Text.Length;
            tb.TextChanged += delegate
            {
                _caretVisible = true;
                AutoFitActiveTextRect();
                _canvas.Invalidate();
            };
            tb.KeyDown += delegate(object sender, KeyEventArgs ke)
            {
                _caretVisible = true;
                if (ke.Control && ke.KeyCode == Keys.Enter) { ke.SuppressKeyPress = true; BeginInvoke((MethodInvoker)delegate { CommitActiveTextBox(); }); }
                else if (ke.Control && ke.KeyCode == Keys.A) { ke.SuppressKeyPress = true; tb.SelectAll(); _canvas.Invalidate(); }
                else if (ke.KeyCode == Keys.Escape) { ke.SuppressKeyPress = true; BeginInvoke((MethodInvoker)delegate { CancelActiveTextBox(); }); }
                else { BeginInvoke((MethodInvoker)delegate { if (_activeTextBox != null) _canvas.Invalidate(); }); }
            };
            tb.KeyUp += delegate
            {
                _caretVisible = true;
                _canvas.Invalidate();
            };

            _activeTextBox = tb;
            AutoFitActiveTextRect();
            Rectangle initCr = ImageToCanvasRect(_activeTextImgRect);
            _activeCaretCanvasPt = new Point(initCr.Left + S(4), initCr.Top + S(4));
            SyncHiddenImeBoxPosition();

            _caretVisible = true;
            if (_caretTimer == null)
            {
                _caretTimer = new System.Windows.Forms.Timer();
                _caretTimer.Interval = 530;
                _caretTimer.Tick += delegate
                {
                    if (_activeTextBox != null && !_activeTextBox.IsDisposed)
                    {
                        _caretVisible = !_caretVisible;
                        _canvas.Invalidate();
                    }
                };
            }
            _caretTimer.Start();

            _canvas.Controls.Add(tb);
            tb.Focus();
            _canvas.Invalidate();
        }

        private void DisposeActiveTextBoxControl()
        {
            if (_caretTimer != null)
            {
                try { _caretTimer.Stop(); } catch { }
            }
            if (_activeTextBox != null)
            {
                ImeProxyTextBox tb = _activeTextBox; _activeTextBox = null;
                try { tb.Visible = false; _canvas.Controls.Remove(tb); tb.Dispose(); } catch { }
            }
            if (_ownedTextBoxFont != null) { _ownedTextBoxFont.Dispose(); _ownedTextBoxFont = null; }
        }

        private void CommitActiveTextBox()
        {
            if (_activeTextBox == null || _activeTextBox.IsDisposed) { _activeTextBox = null; _editingExistingTextIndex = -1; return; }
            string text = _activeTextBox.Text;
            int editIdx = _editingExistingTextIndex;
            float fontSize = _activeTextFontSize > 0 ? _activeTextFontSize : GetCurrentTextFontSize();
            AutoFitActiveTextRect();
            _editingExistingTextIndex = -1;
            DisposeActiveTextBoxControl();

            if (!string.IsNullOrEmpty(text) && text.Trim().Length > 0)
            {
                if (editIdx >= 0 && editIdx < _actions.Count)
                {
                    _actions[editIdx].Text = text;
                    _actions[editIdx].Color = _selectedColor;
                    _actions[editIdx].FontSize = fontSize;
                    _actions[editIdx].Rect = _activeTextImgRect;
                    _selectedTextIndex = editIdx;
                }
                else
                {
                    AnnotationAction act = new AnnotationAction();
                    act.Tool = AnnotationTool.Text; act.Color = _selectedColor; act.FontSize = fontSize;
                    act.Rect = _activeTextImgRect; act.Text = text;
                    _actions.Add(act);
                    _selectedTextIndex = _actions.Count - 1;
                }
            }
            else if (editIdx >= 0 && editIdx < _actions.Count) { _actions.RemoveAt(editIdx); _selectedTextIndex = -1; }
            InvalidateCompositeCache();
            _canvas.Invalidate();
        }

        private void CancelActiveTextBox()
        {
            int editIdx = _editingExistingTextIndex; _editingExistingTextIndex = -1;
            DisposeActiveTextBoxControl();
            if (editIdx >= 0 && editIdx < _actions.Count) _selectedTextIndex = editIdx;
            InvalidateCompositeCache();
            _canvas.Invalidate();
        }

        private Point CanvasToImagePoint(Point p)
        {
            int ix = Math.Max(0, Math.Min(_originalBitmap.Width - 1, (int)Math.Round((p.X - _imageDisplayRect.Left) / _scale)));
            int iy = Math.Max(0, Math.Min(_originalBitmap.Height - 1, (int)Math.Round((p.Y - _imageDisplayRect.Top) / _scale)));
            return new Point(ix, iy);
        }

        private void OnCanvasDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int hit = HitTestTextAnnotation(e.Location);
            if (hit >= 0)
            {
                AnnotationAction act = _actions[hit];
                _selectedTool = AnnotationTool.Text; _selectedColor = act.Color;
                UpdateToolbarHighlights();
                OpenInlineTextBox(act.Rect, act.Text, hit, false);
            }
        }

        private void OnCanvasMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle || (_spaceDown && e.Button == MouseButtons.Left))
            {
                _isPanning = true;
                _panStartMouse = e.Location;
                _panStartOrigin = _imageOrigin;
                _canvas.Cursor = Cursors.SizeAll;
                return;
            }

            if (e.Button != MouseButtons.Left) return;
            if (_activeTextBox != null) { CommitActiveTextBox(); return; }

            Point imgPt = CanvasToImagePoint(e.Location);

            if (_selectedTextIndex >= 0 && _selectedTextIndex < _actions.Count)
            {
                AnnotationAction selAct = _actions[_selectedTextIndex];
                Rectangle handleRect = GetResizeHandleCanvasRect(selAct.Rect);
                handleRect.Inflate(S(4), S(4));
                if (handleRect.Contains(e.Location))
                {
                    _textDragMode = TextDragMode.Resize; _textDragStartImgPt = imgPt;
                    _textDragOrigRect = selAct.Rect; _textDragOrigFontSize = selAct.FontSize > 0 ? selAct.FontSize : 28f;
                    return;
                }
            }

            if (_selectedTool == AnnotationTool.StepNumber)
            {
                AnnotationAction step = new AnnotationAction();
                step.Tool = AnnotationTool.StepNumber; step.Color = _selectedColor;
                step.Thickness = GetCurrentStepRadius(); step.StartPoint = imgPt; step.StepIndex = GetNextStepNumber();
                _actions.Add(step);
                InvalidateCompositeCache();
                UpdateToolHintText();
                _canvas.Invalidate();
                return;
            }

            if (_selectedTool == AnnotationTool.Text)
            {
                int hit = HitTestTextAnnotation(e.Location);
                if (hit >= 0)
                {
                    _selectedTextIndex = hit; AnnotationAction hitAct = _actions[hit];
                    _selectedColor = hitAct.Color; UpdateToolbarHighlights();
                    _textDragMode = TextDragMode.Move; _textDragStartImgPt = imgPt; _textDragOrigRect = hitAct.Rect;
                    _canvas.Invalidate(); return;
                }
                else _selectedTextIndex = -1;
            }
            else _selectedTextIndex = -1;

            _isDrawing = true;
            _currentAction = new AnnotationAction();
            _currentAction.Tool = _selectedTool; _currentAction.Color = _selectedColor;
            _currentAction.Thickness = _selectedThickness; _currentAction.IsDashed = _isDashedLine;
            _currentAction.StartPoint = imgPt;
            _currentAction.EndPoint = imgPt; _currentAction.Rect = new Rectangle(imgPt.X, imgPt.Y, 0, 0);

            if (_selectedTool == AnnotationTool.Pen || _selectedTool == AnnotationTool.Highlighter)
            {
                _currentAction.Points = new List<Point>(); _currentAction.Points.Add(imgPt);
            }
            _canvas.Invalidate();
        }

        private void OnCanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (_isPanning)
            {
                _imageOrigin = new PointF(
                    _panStartOrigin.X + (e.X - _panStartMouse.X),
                    _panStartOrigin.Y + (e.Y - _panStartMouse.Y));
                ClampPan();
                UpdateImageDisplayRect();
                RepositionActiveTextBox();
                _canvas.Invalidate();
                return;
            }

            Point imgPt = CanvasToImagePoint(e.Location);

            if (_textDragMode != TextDragMode.None && _selectedTextIndex >= 0 && _selectedTextIndex < _actions.Count)
            {
                AnnotationAction act = _actions[_selectedTextIndex];
                int dx = imgPt.X - _textDragStartImgPt.X;
                int dy = imgPt.Y - _textDragStartImgPt.Y;

                if (_textDragMode == TextDragMode.Move)
                {
                    int newX = Math.Max(0, Math.Min(_originalBitmap.Width - Math.Min(40, _textDragOrigRect.Width), _textDragOrigRect.X + dx));
                    int newY = Math.Max(0, Math.Min(_originalBitmap.Height - Math.Min(24, _textDragOrigRect.Height), _textDragOrigRect.Y + dy));
                    act.Rect = new Rectangle(newX, newY, _textDragOrigRect.Width, _textDragOrigRect.Height);
                }
                else if (_textDragMode == TextDragMode.Resize)
                {
                    int origW = Math.Max(1, _textDragOrigRect.Width);
                    int origH = Math.Max(1, _textDragOrigRect.Height);
                    int targetW = Math.Max(40, origW + dx);
                    int targetH = Math.Max(24, origH + dy);
                    float rawScale = (((float)targetW / origW) + ((float)targetH / origH)) * 0.5f;
                    float origFont = _textDragOrigFontSize > 0 ? _textDragOrigFontSize : 28f;
                    float clampedFont = Math.Max(12f, Math.Min(180f, origFont * rawScale));
                    float actualScale = clampedFont / origFont;

                    int newW = Math.Max(40, (int)Math.Round(origW * actualScale));
                    int newH = Math.Max(24, (int)Math.Round(origH * actualScale));
                    act.FontSize = clampedFont;
                    act.Rect = new Rectangle(_textDragOrigRect.X, _textDragOrigRect.Y, newW, newH);
                }
                InvalidateCompositeCache();
                _canvas.Invalidate();
                return;
            }

            if (!_isDrawing)
            {
                if (_spaceDown) { _canvas.Cursor = Cursors.Hand; return; }
                if (_selectedTextIndex >= 0 && _selectedTextIndex < _actions.Count)
                {
                    Rectangle handleRect = GetResizeHandleCanvasRect(_actions[_selectedTextIndex].Rect);
                    handleRect.Inflate(S(4), S(4));
                    if (handleRect.Contains(e.Location)) { _canvas.Cursor = Cursors.SizeNWSE; return; }
                }
                _canvas.Cursor = (_selectedTool == AnnotationTool.Text)
                    ? (HitTestTextAnnotation(e.Location) >= 0 ? Cursors.SizeAll : Cursors.IBeam)
                    : Cursors.Cross;
                return;
            }

            if (_currentAction == null) return;

            if ((_currentAction.Tool == AnnotationTool.Line || _currentAction.Tool == AnnotationTool.Arrow) &&
                (Control.ModifierKeys & Keys.Shift) == Keys.Shift)
            {
                int dx = imgPt.X - _currentAction.StartPoint.X;
                int dy = imgPt.Y - _currentAction.StartPoint.Y;
                if (Math.Abs(dx) > Math.Abs(dy) * 2) imgPt = new Point(imgPt.X, _currentAction.StartPoint.Y);
                else if (Math.Abs(dy) > Math.Abs(dx) * 2) imgPt = new Point(_currentAction.StartPoint.X, imgPt.Y);
                else
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    imgPt = new Point(_currentAction.StartPoint.X + Math.Sign(dx) * dist, _currentAction.StartPoint.Y + Math.Sign(dy) * dist);
                }
            }
            _currentAction.EndPoint = imgPt;

            if (_currentAction.Tool == AnnotationTool.Highlighter && (Control.ModifierKeys & Keys.Shift) == Keys.Shift)
            {
                int dx = imgPt.X - _currentAction.StartPoint.X;
                int dy = imgPt.Y - _currentAction.StartPoint.Y;
                Point snapped = Math.Abs(dx) >= Math.Abs(dy) ? new Point(imgPt.X, _currentAction.StartPoint.Y) : new Point(_currentAction.StartPoint.X, imgPt.Y);
                _currentAction.Points.Clear(); _currentAction.Points.Add(_currentAction.StartPoint); _currentAction.Points.Add(snapped);
            }
            else if (_currentAction.Tool == AnnotationTool.Pen || _currentAction.Tool == AnnotationTool.Highlighter)
            {
                _currentAction.Points.Add(imgPt);
            }
            else
            {
                _currentAction.Rect = new Rectangle(
                    Math.Min(_currentAction.StartPoint.X, imgPt.X), Math.Min(_currentAction.StartPoint.Y, imgPt.Y),
                    Math.Abs(imgPt.X - _currentAction.StartPoint.X), Math.Abs(imgPt.Y - _currentAction.StartPoint.Y));
            }
            _canvas.Invalidate();
        }

        private void OnCanvasMouseUp(object sender, MouseEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                _canvas.Cursor = _spaceDown ? Cursors.Hand : ((_selectedTool == AnnotationTool.Text) ? Cursors.IBeam : Cursors.Cross);
                return;
            }

            if (e.Button != MouseButtons.Left) return;
            if (_textDragMode != TextDragMode.None) { _textDragMode = TextDragMode.None; return; }

            if (_isDrawing && _currentAction != null)
            {
                _isDrawing = false;

                if (_currentAction.Tool == AnnotationTool.Text)
                {
                    Rectangle imgRect = _currentAction.Rect;
                    bool autoWidth = false;
                    if (imgRect.Width < 24 || imgRect.Height < 20)
                    {
                        autoWidth = true;
                        float fs = GetCurrentTextFontSize();
                        int x = _currentAction.StartPoint.X, y = _currentAction.StartPoint.Y;
                        int w = Math.Max(90, Math.Min((int)Math.Ceiling(fs * 4.0f), _originalBitmap.Width - x));
                        int h = Math.Max(36, Math.Min((int)Math.Ceiling(fs * 1.45f), _originalBitmap.Height - y));
                        if (x + w > _originalBitmap.Width) x = Math.Max(0, _originalBitmap.Width - w);
                        if (y + h > _originalBitmap.Height) y = Math.Max(0, _originalBitmap.Height - h);
                        imgRect = new Rectangle(x, y, w, h);
                    }
                    _currentAction = null; _canvas.Invalidate();
                    OpenInlineTextBox(imgRect, "", -1, autoWidth);
                    return;
                }

                bool valid = false;
                if (_currentAction.Tool == AnnotationTool.Pen || _currentAction.Tool == AnnotationTool.Highlighter)
                    valid = _currentAction.Points != null && _currentAction.Points.Count >= 2;
                else if (_currentAction.Tool == AnnotationTool.Line || _currentAction.Tool == AnnotationTool.Arrow)
                {
                    int dx = _currentAction.EndPoint.X - _currentAction.StartPoint.X;
                    int dy = _currentAction.EndPoint.Y - _currentAction.StartPoint.Y;
                    valid = (dx * dx + dy * dy) >= 9;
                }
                else valid = _currentAction.Rect.Width >= 2 && _currentAction.Rect.Height >= 2;

                if (valid)
                {
                    _actions.Add(_currentAction);
                    InvalidateCompositeCache();
                }
                _currentAction = null;
                _canvas.Invalidate();
            }
        }

        private void OnCanvasPaint(object sender, PaintEventArgs e)
        {
            for (int i = 4; i >= 1; i--)
                using (SolidBrush shadow = new SolidBrush(Color.FromArgb(20, 0, 0, 0)))
                    e.Graphics.FillRectangle(shadow, _imageDisplayRect.X - i, _imageDisplayRect.Y - i + S(2), _imageDisplayRect.Width + i * 2, _imageDisplayRect.Height + i * 2);

            Bitmap composite = GetCompositeBitmap();
            e.Graphics.InterpolationMode = _scale >= 1.5f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(composite, _imageDisplayRect);

            if (_currentAction != null)
            {
                if (_currentAction.Tool == AnnotationTool.Mosaic)
                {
                    Rectangle mr = ImageToCanvasRect(_currentAction.Rect);
                    using (SolidBrush mb = new SolidBrush(Color.FromArgb(90, 10, 132, 255)))
                    using (Pen mp = new Pen(Color.FromArgb(10, 132, 255), 1.5f))
                    {
                        e.Graphics.FillRectangle(mb, mr);
                        e.Graphics.DrawRectangle(mp, mr);
                    }
                }
                else
                {
                    GraphicsState gs = e.Graphics.Save();
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.TranslateTransform(_imageOrigin.X, _imageOrigin.Y);
                    e.Graphics.ScaleTransform(_scale, _scale);
                    DrawAction(composite, e.Graphics, _currentAction);
                    e.Graphics.Restore(gs);
                }
            }

            using (Pen framePen = new Pen(Color.FromArgb(65, 70, 82), 1f))
                e.Graphics.DrawRectangle(framePen, _imageDisplayRect.Left - 1, _imageDisplayRect.Top - 1, _imageDisplayRect.Width + 1, _imageDisplayRect.Height + 1);

            if (_activeTextBox != null && !_activeTextBox.IsDisposed)
            {
                DrawActiveTextOverlay(e.Graphics);
            }
            else if (_selectedTextIndex >= 0 && _selectedTextIndex < _actions.Count)
            {
                AnnotationAction sel = _actions[_selectedTextIndex];
                if (sel.Tool == AnnotationTool.Text)
                {
                    Rectangle cr = ImageToCanvasRect(sel.Rect);
                    using (Pen selPen = new Pen(Color.FromArgb(10, 132, 255), 1.5f)) { selPen.DashStyle = DashStyle.Dash; e.Graphics.DrawRectangle(selPen, cr); }
                    Rectangle handle = GetResizeHandleCanvasRect(sel.Rect);
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(10, 132, 255)))
                    using (Pen hp = new Pen(Color.White, 1.5f)) { e.Graphics.FillRectangle(hb, handle); e.Graphics.DrawRectangle(hp, handle); }
                }
            }
        }

        private void DrawActiveTextOverlay(Graphics g)
        {
            Rectangle cr = ImageToCanvasRect(_activeTextImgRect);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // 極輕微的半透明藍光底與圓角虛線外框，底圖完全清晰可見
            using (GraphicsPath boxPath = UiHelper.CreateRoundedRect(cr, S(4)))
            using (SolidBrush tintBrush = new SolidBrush(Color.FromArgb(26, 10, 132, 255)))
            using (Pen borderPen = new Pen(Color.FromArgb(220, 10, 132, 255), 1.5f))
            {
                borderPen.DashStyle = DashStyle.Dash;
                g.FillPath(tintBrush, boxPath);
                g.DrawPath(borderPen, boxPath);
            }

            string text = _activeTextBox.Text ?? "";
            float fontSize = _activeTextFontSize > 0 ? _activeTextFontSize : GetCurrentTextFontSize();

            GraphicsState gs = g.Save();
            g.TranslateTransform(_imageOrigin.X, _imageOrigin.Y);
            g.ScaleTransform(_scale, _scale);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            using (Font font = new Font("Microsoft JhengHei UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip;
                RectangleF layout = new RectangleF(_activeTextImgRect.X, _activeTextImgRect.Y, Math.Max(40, _activeTextImgRect.Width), Math.Max(30, _activeTextImgRect.Height));

                if (text.Length == 0)
                {
                    using (SolidBrush hintShadow = new SolidBrush(Color.FromArgb(130, 0, 0, 0)))
                    using (SolidBrush hintBrush = new SolidBrush(Color.FromArgb(165, 220, 230, 245)))
                    {
                        g.DrawString("輸入文字...", font, hintShadow, new PointF(layout.X + 1.2f, layout.Y + 1.2f), sf);
                        g.DrawString("輸入文字...", font, hintBrush, new PointF(layout.X, layout.Y), sf);
                    }
                }
                else
                {
                    // 全選或部分選取時繪製淡藍反白提示
                    if (_activeTextBox.SelectionLength > 0 && _activeTextBox.SelectionStart == 0 && _activeTextBox.SelectionLength >= text.Length)
                    {
                        using (SolidBrush selBg = new SolidBrush(Color.FromArgb(85, 10, 132, 255)))
                        {
                            g.FillRectangle(selBg, layout);
                        }
                    }

                    bool isDark = (_selectedColor.R < 60 && _selectedColor.G < 60 && _selectedColor.B < 60);
                    Color shadowColor = isDark ? Color.FromArgb(180, 255, 255, 255) : Color.FromArgb(170, 0, 0, 0);
                    using (SolidBrush shadowBrush = new SolidBrush(shadowColor))
                    using (SolidBrush textBrush = new SolidBrush(_selectedColor))
                    {
                        g.DrawString(text, font, shadowBrush, new RectangleF(layout.X + 1.5f, layout.Y + 1.5f, layout.Width, layout.Height), sf);
                        g.DrawString(text, font, textBrush, layout, sf);
                    }
                }

                // 計算游標在目前編輯文字中的位置（支援多行）
                int caretIdx = Math.Max(0, Math.Min(text.Length, _activeTextBox.SelectionStart));
                string beforeCaret = text.Substring(0, caretIdx);
                string[] lines = beforeCaret.Replace("\r\n", "\n").Split('\n');
                int lineIdx = Math.Max(0, lines.Length - 1);
                string currentLine = lines[lineIdx];

                float lineHeight = font.GetHeight(g);
                float caretOffsetX = 0f;
                if (currentLine.Length > 0)
                {
                    SizeF lineSize = g.MeasureString(currentLine, font, (int)Math.Ceiling(layout.Width), sf);
                    caretOffsetX = Math.Min(layout.Width - 2f, lineSize.Width);
                }
                float caretImgX = layout.X + caretOffsetX;
                float caretImgY = layout.Y + lineIdx * lineHeight;

                // 同步更新隱藏 IME 承載框位置，讓中文組字與選字視窗貼在游標旁
                int newImeX = _imageDisplayRect.Left + (int)Math.Round(caretImgX * _scale);
                int newImeY = _imageDisplayRect.Top + (int)Math.Round(caretImgY * _scale);
                if (Math.Abs(newImeX - _activeCaretCanvasPt.X) > 2 || Math.Abs(newImeY - _activeCaretCanvasPt.Y) > 2)
                {
                    _activeCaretCanvasPt = new Point(newImeX, newImeY);
                    SyncHiddenImeBoxPosition();
                }

                if (_caretVisible)
                {
                    using (Pen caretShadow = new Pen(Color.FromArgb(180, 0, 0, 0), 2.5f / Math.Max(0.5f, _scale)))
                    using (Pen caretPen = new Pen(Color.FromArgb(255, 255, 255), 1.6f / Math.Max(0.5f, _scale)))
                    {
                        g.DrawLine(caretShadow, caretImgX + 0.5f, caretImgY + 2f, caretImgX + 0.5f, caretImgY + lineHeight - 2f);
                        g.DrawLine(caretPen, caretImgX, caretImgY + 2f, caretImgX, caretImgY + lineHeight - 2f);
                    }
                }
            }
            g.Restore(gs);
        }

        private Bitmap RenderCompositeBitmap(bool forExport)
        {
            Bitmap bmp = new Bitmap(_originalBitmap);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < _actions.Count; i++) { if (!forExport && i == _editingExistingTextIndex) continue; DrawAction(bmp, g, _actions[i]); }
            }
            return bmp;
        }

        private void DrawAction(Bitmap targetBmp, Graphics g, AnnotationAction act)
        {
            if (act.Tool == AnnotationTool.Mosaic) { ApplyMosaic(targetBmp, g, act.Rect, 12); return; }

            if (act.Tool == AnnotationTool.Highlighter)
            {
                if (act.Points != null && act.Points.Count >= 2)
                {
                    using (Pen hPen = new Pen(Color.FromArgb(105, act.Color), Math.Max(16f, act.Thickness * 4.5f)))
                    {
                        hPen.StartCap = LineCap.Round; hPen.EndCap = LineCap.Round; hPen.LineJoin = LineJoin.Round;
                        g.DrawLines(hPen, act.Points.ToArray());
                    }
                }
                return;
            }

            if (act.Tool == AnnotationTool.StepNumber)
            {
                float r = act.Thickness > 0 ? act.Thickness : 17f;
                RectangleF circle = new RectangleF(act.StartPoint.X - r, act.StartPoint.Y - r, r * 2f, r * 2f);
                using (SolidBrush fill = new SolidBrush(act.Color))
                using (Pen ring = new Pen(Color.White, 2f)) { g.FillEllipse(fill, circle); g.DrawEllipse(ring, circle); }

                bool lightBg = (act.Color.R * 0.299 + act.Color.G * 0.587 + act.Color.B * 0.114) > 180;
                Color numColor = lightBg ? Color.FromArgb(24, 24, 28) : Color.White;
                string numText = act.StepIndex.ToString();
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (Font numFont = new Font("Segoe UI", numText.Length >= 2 ? r * 1.0f : r * 1.2f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush tb = new SolidBrush(numColor))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(numText, numFont, tb, circle, sf);
                }
                return;
            }

            if (act.Tool == AnnotationTool.Text)
            {
                if (string.IsNullOrEmpty(act.Text))
                {
                    if (act.Rect.Width > 0 && act.Rect.Height > 0)
                        using (Pen dashPen = new Pen(Color.FromArgb(10, 132, 255), 2f)) { dashPen.DashStyle = DashStyle.Dash; g.DrawRectangle(dashPen, act.Rect); }
                    return;
                }

                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (Font font = new Font("Microsoft JhengHei UI", act.FontSize > 0 ? act.FontSize : 28f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip;
                    bool isDark = (act.Color.R < 60 && act.Color.G < 60 && act.Color.B < 60);
                    Color shadowColor = isDark ? Color.FromArgb(180, 255, 255, 255) : Color.FromArgb(170, 0, 0, 0);
                    RectangleF layout = new RectangleF(act.Rect.X, act.Rect.Y, Math.Max(40, act.Rect.Width), Math.Max(30, act.Rect.Height));
                    using (SolidBrush shadowBrush = new SolidBrush(shadowColor))
                    using (SolidBrush textBrush = new SolidBrush(act.Color))
                    {
                        g.DrawString(act.Text, font, shadowBrush, new RectangleF(layout.X + 1.5f, layout.Y + 1.5f, layout.Width, layout.Height), sf);
                        g.DrawString(act.Text, font, textBrush, layout, sf);
                    }
                }
                return;
            }

            using (Pen pen = new Pen(act.Color, act.Thickness))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                if (act.IsDashed)
                {
                    pen.DashStyle = DashStyle.Custom;
                    pen.DashPattern = new float[] { 3.5f, 2.5f };
                    pen.DashCap = DashCap.Round;
                }
                if (act.Tool == AnnotationTool.Pen && act.Points != null && act.Points.Count >= 2) g.DrawLines(pen, act.Points.ToArray());
                else if (act.Tool == AnnotationTool.Line) g.DrawLine(pen, act.StartPoint, act.EndPoint);
                else if (act.Tool == AnnotationTool.Rectangle && act.Rect.Width > 0 && act.Rect.Height > 0) g.DrawRectangle(pen, act.Rect);
                else if (act.Tool == AnnotationTool.Ellipse && act.Rect.Width > 0 && act.Rect.Height > 0) g.DrawEllipse(pen, act.Rect);
                else if (act.Tool == AnnotationTool.Arrow)
                {
                    AdjustableArrowCap arrowCap = new AdjustableArrowCap(4.5f, 5.5f, true);
                    pen.CustomEndCap = arrowCap; g.DrawLine(pen, act.StartPoint, act.EndPoint); arrowCap.Dispose();
                }
            }
        }

        private void ApplyMosaic(Bitmap bmp, Graphics g, Rectangle rect, int blockSize)
        {
            Rectangle area = Rectangle.Intersect(rect, new Rectangle(0, 0, bmp.Width, bmp.Height));
            if (area.Width <= 0 || area.Height <= 0) return;
            for (int y = area.Top; y < area.Bottom; y += blockSize)
                for (int x = area.Left; x < area.Right; x += blockSize)
                {
                    int w = Math.Min(blockSize, area.Right - x), h = Math.Min(blockSize, area.Bottom - y);
                    using (SolidBrush b = new SolidBrush(bmp.GetPixel(x + w / 2, y + h / 2))) g.FillRectangle(b, x, y, w, h);
                }
        }

        private void UndoLastAction()
        {
            CommitActiveTextBox();
            if (_actions.Count > 0)
            {
                _actions.RemoveAt(_actions.Count - 1);
                if (_selectedTextIndex >= _actions.Count) _selectedTextIndex = -1;
                InvalidateCompositeCache();
                UpdateToolHintText();
                _canvas.Invalidate();
            }
        }

        private void PinEditedImage()
        {
            CommitActiveTextBox(); _selectedTextIndex = -1;
            using (Bitmap finalBmp = RenderCompositeBitmap(true)) TrayApplicationContext.ShowPinWindow(finalBmp);
            Close();
        }

        private void SaveAndClose()
        {
            CommitActiveTextBox(); _selectedTextIndex = -1;
            try
            {
                using (Bitmap finalBmp = RenderCompositeBitmap(true))
                {
                    TrayApplicationContext.CopyImageToClipboard(finalBmp);
                    finalBmp.Save(_filePath, ImageFormat.Png);
                }
                Close();
            }
            catch (Exception ex) { MessageBox.Show("儲存失敗：" + ex.Message, "QuickSnip", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_activeTextBox != null && _activeTextBox.Focused)
            {
                if (e.Control && e.KeyCode == Keys.S) { SaveAndClose(); e.SuppressKeyPress = true; }
                base.OnKeyDown(e); return;
            }
            if (e.KeyCode == Keys.Space)
            {
                if (!_spaceDown) { _spaceDown = true; if (!_isDrawing && !_isPanning) _canvas.Cursor = Cursors.Hand; }
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Delete && _selectedTextIndex >= 0 && _selectedTextIndex < _actions.Count)
            {
                _actions.RemoveAt(_selectedTextIndex); _selectedTextIndex = -1;
                InvalidateCompositeCache(); _canvas.Invalidate(); e.SuppressKeyPress = true;
            }
            else if (e.Control && e.KeyCode == Keys.Z) { UndoLastAction(); e.SuppressKeyPress = true; }
            else if (e.Control && e.KeyCode == Keys.S) { SaveAndClose(); e.SuppressKeyPress = true; }
            else if ((e.Control && (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0))) { FitToWindow(); e.SuppressKeyPress = true; }
            else if ((e.Control && (e.KeyCode == Keys.D1 || e.KeyCode == Keys.NumPad1))) { SetZoom100(); e.SuppressKeyPress = true; }
            else if (e.Control && (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add)) { ZoomAtCanvasCenter(_scale * 1.25f); e.SuppressKeyPress = true; }
            else if (e.Control && (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract)) { ZoomAtCanvasCenter(_scale / 1.25f); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape)
            {
                if (_selectedTextIndex >= 0) { _selectedTextIndex = -1; _canvas.Invalidate(); }
                else Close();
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space)
            {
                _spaceDown = false;
                if (!_isPanning) _canvas.Cursor = (_selectedTool == AnnotationTool.Text) ? Cursors.IBeam : Cursors.Cross;
            }
            base.OnKeyUp(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeActiveTextBoxControl();
                if (_subToolTip != null) _subToolTip.Dispose();
                if (_caretTimer != null) { _caretTimer.Dispose(); _caretTimer = null; }
                if (_cachedComposite != null) { _cachedComposite.Dispose(); _cachedComposite = null; }
                if (_originalBitmap != null) _originalBitmap.Dispose();
                if (_ownedIcon != null) _ownedIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    }

    class CaptureForm : Form
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO
        {
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [DllImport("user32.dll")]
        private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

        [DllImport("user32.dll")]
        private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private readonly Bitmap _screenBitmap;
        private readonly Rectangle _virtualBounds;
        private readonly float _dpi;
        private Point _startPoint;
        private Point _currentPoint;
        private bool _isDragging;
        private Cursor _crosshairCursor;
        private IntPtr _crosshairCursorHandle = IntPtr.Zero;

        public Rectangle SelectedRectangle { get; private set; }
        public bool IsLongCaptureMode { get; private set; }

        private int S(float px) { return (int)Math.Round(px * _dpi); }

        private Cursor CreateCrosshairCursor(out IntPtr hCursor)
        {
            int whiteThick = Math.Max(1, (int)Math.Round(1.5f * _dpi));
            int pad = 1;
            int gap = Math.Max(3, S(3));
            int armLen = Math.Max(10, S(11));
            int size = Math.Max(32, (gap + armLen + pad + 2) * 2);
            if (size % 2 != whiteThick % 2) size++;

            int c = size / 2;
            int half = whiteThick / 2;

            using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.None;

                    Rectangle left = new Rectangle(c - gap - armLen, c - half, armLen, whiteThick);
                    Rectangle right = new Rectangle(c + gap + (whiteThick % 2 == 0 ? 0 : 1), c - half, armLen, whiteThick);
                    Rectangle top = new Rectangle(c - half, c - gap - armLen, whiteThick, armLen);
                    Rectangle bottom = new Rectangle(c - half, c + gap + (whiteThick % 2 == 0 ? 0 : 1), whiteThick, armLen);

                    using (SolidBrush outline = new SolidBrush(Color.FromArgb(235, 16, 16, 16)))
                    {
                        g.FillRectangle(outline, left.X - pad, left.Y - pad, left.Width + pad * 2, left.Height + pad * 2);
                        g.FillRectangle(outline, right.X - pad, right.Y - pad, right.Width + pad * 2, right.Height + pad * 2);
                        g.FillRectangle(outline, top.X - pad, top.Y - pad, top.Width + pad * 2, top.Height + pad * 2);
                        g.FillRectangle(outline, bottom.X - pad, bottom.Y - pad, bottom.Width + pad * 2, bottom.Height + pad * 2);
                    }

                    using (SolidBrush white = new SolidBrush(Color.White))
                    {
                        g.FillRectangle(white, left);
                        g.FillRectangle(white, right);
                        g.FillRectangle(white, top);
                        g.FillRectangle(white, bottom);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                ICONINFO info;
                if (GetIconInfo(hIcon, out info))
                {
                    info.fIcon = false;
                    info.xHotspot = c;
                    info.yHotspot = c;
                    hCursor = CreateIconIndirect(ref info);
                    if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
                    if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
                    DestroyIcon(hIcon);
                    if (hCursor != IntPtr.Zero)
                    {
                        return new Cursor(hCursor);
                    }
                }
                else
                {
                    DestroyIcon(hIcon);
                }
            }

            hCursor = IntPtr.Zero;
            return Cursors.Cross;
        }

        public CaptureForm(Bitmap screenBitmap, Rectangle virtualBounds, bool startInLongMode)
        {
            _screenBitmap = screenBitmap; _virtualBounds = virtualBounds; IsLongCaptureMode = startInLongMode;
            _dpi = UiHelper.GetDpiScale(this, Cursor.Position);

            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual;
            Bounds = virtualBounds; TopMost = true; ShowInTaskbar = false;
            DoubleBuffered = true; KeyPreview = true;
            _crosshairCursor = CreateCrosshairCursor(out _crosshairCursorHandle);
            Cursor = _crosshairCursor;
        }

        public void ToggleLongCaptureMode() { IsLongCaptureMode = !IsLongCaptureMode; Invalidate(); }
        public void SetLongCaptureMode(bool enabled) { IsLongCaptureMode = enabled; Invalidate(); }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = _virtualBounds;
            Activate();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_crosshairCursor != null && _crosshairCursor != Cursors.Cross)
            {
                _crosshairCursor.Dispose();
                _crosshairCursor = null;
            }
            if (_crosshairCursorHandle != IntPtr.Zero)
            {
                DestroyIcon(_crosshairCursorHandle);
                _crosshairCursorHandle = IntPtr.Zero;
            }
            base.OnFormClosed(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; Close(); return; }
            if (e.Button == MouseButtons.Left) { _isDragging = true; _startPoint = e.Location; _currentPoint = e.Location; Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_isDragging) { _currentPoint = e.Location; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _isDragging)
            {
                _isDragging = false; _currentPoint = e.Location;
                Rectangle rect = GetSelectionRectangle();
                if (rect.Width >= 3 && rect.Height >= 3) { SelectedRectangle = rect; DialogResult = DialogResult.OK; }
                else DialogResult = DialogResult.Cancel;
                Close();
            }
            base.OnMouseUp(e);
        }

        private Rectangle GetSelectionRectangle()
        {
            int x = Math.Min(_startPoint.X, _currentPoint.X), y = Math.Min(_startPoint.Y, _currentPoint.Y);
            int w = Math.Abs(_currentPoint.X - _startPoint.X), h = Math.Abs(_currentPoint.Y - _startPoint.Y);
            return Rectangle.Intersect(new Rectangle(x, y, w, h), new Rectangle(0, 0, _screenBitmap.Width, _screenBitmap.Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(_screenBitmap, 0, 0);
            Color accent = IsLongCaptureMode ? Color.FromArgb(255, 159, 10) : Color.FromArgb(10, 132, 255);

            using (SolidBrush dimBrush = new SolidBrush(Color.FromArgb(115, 0, 0, 0)))
            {
                if (!_isDragging)
                {
                    g.FillRectangle(dimBrush, ClientRectangle);

                    string bannerText = IsLongCaptureMode
                        ? "長截圖模式（框選後自動向下捲動）  •  再按 F1 切回一般  •  Esc / 右鍵取消"
                        : "一般截圖  •  再按一次 F1 切換長截圖  •  Esc / 右鍵取消";

                    Rectangle primary = Screen.PrimaryScreen.Bounds;
                    int primaryCenterX = (primary.Left - _virtualBounds.Left) + primary.Width / 2;
                    int primaryTopY = (primary.Top - _virtualBounds.Top) + S(20);

                    using (Font bFont = new Font("Microsoft JhengHei UI", Math.Max(12f, 13f * _dpi), FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        Size bSize = TextRenderer.MeasureText(bannerText, bFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                        int bw = bSize.Width + S(32), bh = bSize.Height + S(16);
                        Rectangle pill = new Rectangle(primaryCenterX - bw / 2, primaryTopY, bw, bh);

                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        using (GraphicsPath pillPath = UiHelper.CreateRoundedRect(pill, bh / 2))
                        using (SolidBrush pillBg = new SolidBrush(Color.FromArgb(228, 24, 27, 33)))
                        using (Pen pillBorder = new Pen(accent, 1.8f)) { g.FillPath(pillBg, pillPath); g.DrawPath(pillBorder, pillPath); }
                        TextRenderer.DrawText(g, bannerText, bFont, pill, IsLongCaptureMode ? Color.FromArgb(255, 210, 120) : Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                }
                else
                {
                    Rectangle sel = GetSelectionRectangle();
                    Region region = new Region(ClientRectangle);
                    if (sel.Width > 0 && sel.Height > 0) region.Exclude(sel);
                    g.FillRegion(dimBrush, region);
                    region.Dispose();

                    if (sel.Width > 0 && sel.Height > 0)
                    {
                        using (Pen borderPen = new Pen(accent, 2f)) { g.DrawRectangle(borderPen, sel); }

                        string sizeText = IsLongCaptureMode
                            ? string.Format("長截圖  {0} × {1}", sel.Width, sel.Height)
                            : string.Format("{0} × {1}", sel.Width, sel.Height);

                        using (Font font = new Font("Segoe UI", Math.Max(12f, 13f * _dpi), FontStyle.Bold, GraphicsUnit.Pixel))
                        {
                            Size textSize = TextRenderer.MeasureText(sizeText, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                            int boxW = textSize.Width + S(16), boxH = textSize.Height + S(8);
                            int labelX = sel.Left, labelY = sel.Top - boxH - S(6);
                            if (labelY < S(4)) labelY = sel.Top + S(6);
                            if (labelX + boxW > ClientRectangle.Right - S(4)) labelX = ClientRectangle.Right - boxW - S(4);

                            Rectangle labelRect = new Rectangle(labelX, labelY, boxW, boxH);
                            using (GraphicsPath labelPath = UiHelper.CreateRoundedRect(labelRect, S(5)))
                            using (SolidBrush labelBg = new SolidBrush(Color.FromArgb(225, 22, 24, 28)))
                            {
                                g.SmoothingMode = SmoothingMode.AntiAlias;
                                g.FillPath(labelBg, labelPath);
                            }
                            TextRenderer.DrawText(g, sizeText, font, labelRect, IsLongCaptureMode ? Color.FromArgb(255, 200, 90) : Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                        }
                    }
                }
            }
        }
    }
}