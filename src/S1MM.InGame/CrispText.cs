using System.Runtime.InteropServices;

namespace S1MM.InGame;

/// <summary>
/// Draws a line of Segoe UI with Windows' own text renderer into a coverage bitmap. Unity's legacy IMGUI text
/// comes out grainy in this game; a bitmap drawn 1:1 on screen looks like normal Windows text.
/// No Unity types here, so it can be checked outside the game.
/// </summary>
public static class CrispText
{
    /// <summary>Alpha is one byte per pixel, top row first. The text starts <see cref="Pad"/> pixels in.</summary>
    public sealed record Image(int Width, int Height, byte[] Alpha);

    public const int Pad = 1;

    private static readonly Dictionary<(int px, bool semibold), IntPtr> Fonts = new(); // a handful, kept for the session
    private static IntPtr _dc;

    /// <summary>Width and line height of the text in pixels, without padding.</summary>
    public static (int width, int height) Measure(string text, int px, bool semibold)
    {
        Select(px, semibold);
        if (!GetTextExtentPoint32W(_dc, text, text.Length, out var size)) throw new InvalidOperationException("GDI couldn't measure text");
        return (size.cx, size.cy);
    }

    /// <summary>Shortens text with "…" until it fits in <paramref name="maxWidth"/> pixels.</summary>
    public static string Fit(string text, int px, bool semibold, int maxWidth)
    {
        if (maxWidth <= 0 || Measure(text, px, semibold).width <= maxWidth) return text;
        int low = 0, high = text.Length;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (Measure(text[..mid] + "…", px, semibold).width <= maxWidth) low = mid;
            else high = mid - 1;
        }
        return text[..low].TrimEnd() + "…";
    }

    public static Image Render(string text, int px, bool semibold)
    {
        var (textWidth, height) = Measure(text, px, semibold);
        int width = textWidth + Pad * 2;
        var header = new BitmapInfoHeader
        {
            biSize = Marshal.SizeOf<BitmapInfoHeader>(), biWidth = width, biHeight = -height, // negative: top-down
            biPlanes = 1, biBitCount = 32,
        };
        var bitmap = CreateDIBSection(_dc, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero) throw new InvalidOperationException("GDI couldn't create a bitmap");
        var previous = SelectObject(_dc, bitmap);
        try
        {
            // White on black: the brightness of each pixel is how much of it the letter covers.
            SetBkMode(_dc, 1);
            SetTextColor(_dc, 0x00FFFFFF);
            if (!TextOutW(_dc, Pad, 0, text, text.Length)) throw new InvalidOperationException("GDI couldn't draw text");
            GdiFlush();
            var raw = new byte[width * height * 4];
            Marshal.Copy(bits, raw, 0, raw.Length);
            var alpha = new byte[width * height];
            for (int i = 0; i < alpha.Length; i++) alpha[i] = raw[i * 4 + 1];
            return new Image(width, height, alpha);
        }
        finally
        {
            SelectObject(_dc, previous);
            DeleteObject(bitmap);
        }
    }

    private static void Select(int px, bool semibold)
    {
        if (_dc == IntPtr.Zero) _dc = CreateCompatibleDC(IntPtr.Zero);
        if (_dc == IntPtr.Zero) throw new InvalidOperationException("GDI isn't available");
        if (!Fonts.TryGetValue((px, semibold), out var font))
        {
            // Negative height = size of the characters themselves. 4 = greyscale anti-aliasing (no colour fringes).
            font = CreateFontW(-px, 0, 0, 0, semibold ? 600 : 400, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI");
            if (font == IntPtr.Zero) throw new InvalidOperationException("GDI couldn't create the font");
            Fonts[(px, semibold)] = font;
        }
        SelectObject(_dc, font);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int cx, cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern int SetTextColor(IntPtr dc, int color);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern bool TextOutW(IntPtr dc, int x, int y, string text, int length);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(IntPtr dc, string text, int length, out Size size);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline,
        uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
}
