using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

class LongCaptureTests
{
    private static byte[] ToBytes(Bitmap bmp, out int stride)
    {
        Rectangle r = new Rectangle(0, 0, bmp.Width, bmp.Height);
        BitmapData d = bmp.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            stride = d.Stride;
            byte[] buf = new byte[stride * bmp.Height];
            Marshal.Copy(d.Scan0, buf, 0, buf.Length);
            return buf;
        }
        finally
        {
            bmp.UnlockBits(d);
        }
    }

    private static Bitmap MakeSyntheticPage(int w, int totalH)
    {
        Bitmap page = new Bitmap(w, totalH, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(page))
        {
            g.Clear(Color.White);
            Random rnd = new Random(42);
            for (int y = 20; y < totalH - 40; y += 36)
            {
                int barW = 180 + rnd.Next(400);
                using (Brush b = new SolidBrush(Color.FromArgb(40 + rnd.Next(120), 60 + rnd.Next(120), 90 + rnd.Next(120))))
                {
                    g.FillRectangle(b, (int)(w * 0.22), y, barW, 14);
                }
            }
        }
        return page;
    }

    private static Bitmap SliceViewport(Bitmap page, int offsetY, int viewH, bool addRightSticky)
    {
        Bitmap view = new Bitmap(page.Width, viewH, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(view))
        {
            g.DrawImage(page, new Rectangle(0, 0, page.Width, viewH), new Rectangle(0, offsetY, page.Width, viewH), GraphicsUnit.Pixel);
            if (addRightSticky)
            {
                // 模擬網頁右側固定元件（如 GitHub 年份切換欄）
                using (Brush sb = new SolidBrush(Color.FromArgb(9, 105, 218)))
                {
                    g.FillRectangle(sb, (int)(page.Width * 0.86), 200, (int)(page.Width * 0.10), 42);
                }
            }
        }
        return view;
    }

    private static int CallFindScrollShift(MethodInfo mi, byte[] prev, byte[] curr, int w, int h, int stride, out double bestDiff, int minShift)
    {
        object[] args = new object[] { prev, curr, w, h, stride, 0.0, minShift };
        int dy = (int)mi.Invoke(null, args);
        bestDiff = (double)args[5];
        return dy;
    }

    static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("Usage: LongCaptureTests.exe <path-to-QuickSnip.exe>");
            return 1;
        }

        Assembly asm = Assembly.LoadFrom(args[0]);
        Type engineType = asm.GetType("QuickSnip.LongCaptureEngine");
        if (engineType == null)
        {
            Console.WriteLine("FAIL: QuickSnip.LongCaptureEngine not found");
            return 1;
        }

        MethodInfo mi = engineType.GetMethod("FindScrollShift", BindingFlags.Static | BindingFlags.NonPublic);
        if (mi == null)
        {
            Console.WriteLine("FAIL: FindScrollShift method not found");
            return 1;
        }

        int w = 1200, viewH = 900, totalH = 2600;
        using (Bitmap page = MakeSyntheticPage(w, totalH))
        {
            int[] testShifts = new int[] { 400, 18, 64 };
            string[] names = new string[]
            {
                "NormalScroll(400px)",
                "BottomSmallScrollWithRightSticky(18px)",
                "MediumScrollWithRightSticky(64px)"
            };
            bool[] rightStickies = new bool[] { false, true, true };

            for (int i = 0; i < testShifts.Length; i++)
            {
                int expected = testShifts[i];
                using (Bitmap f1 = SliceViewport(page, 200, viewH, rightStickies[i]))
                using (Bitmap f2 = SliceViewport(page, 200 + expected, viewH, rightStickies[i]))
                {
                    int s1, s2;
                    byte[] b1 = ToBytes(f1, out s1);
                    byte[] b2 = ToBytes(f2, out s2);
                    double diff;
                    int dy = CallFindScrollShift(mi, b1, b2, w, viewH, s1, out diff, 2);
                    Console.WriteLine(string.Format("[PASS? {0}] {1}: expected={2}, got={3}, diff={4:F3}", (dy == expected && diff < 1.0), names[i], expected, dy, diff));
                    if (dy != expected || diff >= 1.0)
                    {
                        return 2 + i;
                    }
                }
            }

            // 原地未動（含微小局部游標閃爍）應回傳 -1 防止誤判
            using (Bitmap f1 = SliceViewport(page, 200, viewH, true))
            using (Bitmap f2 = SliceViewport(page, 200, viewH, true))
            {
                using (Graphics g = Graphics.FromImage(f2))
                {
                    g.FillRectangle(Brushes.Black, 300, 300, 4, 16);
                }
                int s1, s2;
                byte[] b1 = ToBytes(f1, out s1);
                byte[] b2 = ToBytes(f2, out s2);
                double diff;
                int dy = CallFindScrollShift(mi, b1, b2, w, viewH, s1, out diff, 2);
                Console.WriteLine(string.Format("[PASS? {0}] NoScrollWithCaretBlink: expected=-1, got={1}, diff={2:F3}", (dy == -1), dy, diff));
                if (dy != -1)
                {
                    return 10;
                }
            }
        }

        Console.WriteLine("ALL_LONG_CAPTURE_TESTS_PASSED");
        return 0;
    }
}
