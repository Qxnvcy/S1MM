using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Usage: iconmaker <out.ico> <preview.png>
//        iconmaker --menu <out.png>      (the in-game mod menu's own icon)
//        iconmaker --art <Art.xaml> <dir>  (the manager's artwork as PNGs for the mod menu)
// Draws the S1MM icon as vectors at every size (no downscaling blur) and packs PNG frames into an .ico.
internal static class Program
{
    static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--art")
        {
            ExportArt(args[1], args[2]);
            return 0;
        }

        if (args.Length == 2 && args[0] == "--menu")
        {
            File.WriteAllBytes(args[1], Encode(RenderMenu(128)));
            Console.WriteLine($"Wrote {args[1]}");
            return 0;
        }

        var icoPath = args.Length > 0 ? args[0] : "s1mm.ico";
        var previewPath = args.Length > 1 ? args[1] : "preview.png";

        var frames = Sizes.Select(s => (size: s, png: Encode(Render(s)))).ToList();
        WriteIco(icoPath, frames);
        WritePreview(previewPath);
        Console.WriteLine($"Wrote {icoPath} ({frames.Count} sizes) and {previewPath}");
        return 0;
    }

    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>The design, on a 100x100 canvas scaled to <paramref name="px"/>: a cannabis leaf on a dark tile.</summary>
    static RenderTargetBitmap Render(int px)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            double k = px / 100.0;
            dc.PushTransform(new ScaleTransform(k, k));

            // Tile: rounded square, deep green fading to near black, so the leaf stands out.
            double pad = px <= 24 ? 1 : 3;
            var tile = new Rect(pad, pad, 100 - 2 * pad, 100 - 2 * pad);
            var bg = new LinearGradientBrush(C("#24502F"), C("#0A150E"), new Point(0.3, 0), new Point(0.7, 1));
            dc.DrawRoundedRectangle(bg, null, tile, 22, 22);
            if (px > 24)
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(150, 123, 209, 90)), 2), tile, 22, 22);
            if (px >= 48)
            {
                var glow = new RadialGradientBrush(Color.FromArgb(75, 140, 242, 92), Color.FromArgb(0, 140, 242, 92));
                dc.DrawEllipse(glow, null, new Point(50, 48), 44, 44);
            }

            bool tiny = px <= 24, serrated = px >= 48;
            var origin = new Point(50, 69);
            // angle from straight up, length, half width
            var leaflets = new List<(double angle, double length, double width)>
            {
                (0, 57, tiny ? 10 : 8.6),
                (-40, 47, tiny ? 8.5 : 7.4), (40, 47, tiny ? 8.5 : 7.4),
                (-79, 36, tiny ? 7 : 5.8), (79, 36, tiny ? 7 : 5.8),
            };
            if (!tiny) { leaflets.Add((-121, 19, 3.8)); leaflets.Add((121, 19, 3.8)); }

            // Centre it a touch larger on the tile.
            dc.PushTransform(new ScaleTransform(tiny ? 1.18 : 1.1, tiny ? 1.18 : 1.1, 50, tiny ? 50 : 51));

            var leaf = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var l in leaflets) leaf.Children.Add(Leaflet(origin, l.angle, l.length, l.width, serrated));

            var stem = new Pen(new SolidColorBrush(C("#4FAE43")), tiny ? 6 : 3.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(stem, origin, new Point(tiny ? 50 : 52.5, 86));

            if (px >= 32)
            {
                dc.PushTransform(new TranslateTransform(0, 2));
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), null, leaf);
                dc.Pop();
            }
            var green = new LinearGradientBrush(C("#C4F77F"), C("#45A83C"), new Point(0.5, 0), new Point(0.5, 1));
            dc.DrawGeometry(green, null, leaf);

            // Veins, only where there's room for them.
            if (serrated)
            {
                var vein = new Pen(new SolidColorBrush(Color.FromArgb(170, 28, 92, 36)), 1.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                foreach (var l in leaflets)
                {
                    double a = l.angle * Math.PI / 180;
                    dc.DrawLine(vein, origin, new Point(origin.X + Math.Sin(a) * l.length * 0.78, origin.Y - Math.Cos(a) * l.length * 0.78));
                }
            }
            dc.Pop();
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        return bmp;
    }

    /// <summary>One pointed leaflet from <paramref name="origin"/>, with saw teeth aimed at the tip.</summary>
    static Geometry Leaflet(Point origin, double angle, double length, double halfWidth, bool serrated)
    {
        double a = angle * Math.PI / 180;
        var along = new Vector(Math.Sin(a), -Math.Cos(a));
        var across = new Vector(-along.Y, along.X);

        List<Point> Side(int sign)
        {
            var points = new List<Point>();
            void Add(double t, double scale)
            {
                // widest a little below the middle, tapering to a sharp tip
                double w = halfWidth * Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 0.8)), 0.9) * scale;
                points.Add(origin + along * (length * t) + across * (sign * w));
            }
            if (serrated)
            {
                int teeth = length > 30 ? 7 : 4;
                for (int i = 0; i < teeth; i++)
                {
                    Add((i + 0.05) / teeth, 0.78);   // notch
                    Add((i + 0.95) / teeth, 1.16);   // tooth tip
                }
            }
            else
                for (int i = 1; i < 24; i++) Add(i / 24.0, 1);
            return points;
        }

        var outline = Side(1);
        outline.Add(origin + along * length);
        var back = Side(-1);
        back.Reverse();
        outline.AddRange(back);

        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(origin, true, true);
            ctx.PolyLineTo(outline, true, true);
        }
        return geometry;
    }

    /// <summary>
    /// The in-game mod menu's icon: three switches on a purple tile, deliberately unlike the app's green puzzle piece.
    /// </summary>
    static RenderTargetBitmap RenderMenu(int px)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / 100.0, px / 100.0));
            var grad = new LinearGradientBrush(C("#9B4DCA"), C("#35134F"), new Point(0.2, 0), new Point(0.8, 1));
            dc.DrawRoundedRectangle(grad, null, new Rect(2, 2, 96, 96), 24, 24);

            var on = new SolidColorBrush(C("#8CF25C"));
            var off = new SolidColorBrush(Color.FromArgb(105, 255, 255, 255));
            var states = new[] { true, false, true };
            for (int i = 0; i < states.Length; i++)
            {
                double y = 18 + i * 23;
                dc.DrawRoundedRectangle(states[i] ? on : off, null, new Rect(20, y, 60, 18), 9, 9);
                dc.DrawEllipse(Brushes.White, null, new Point(states[i] ? 71 : 29, y + 9), 7, 7);
            }
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        return bmp;
    }

    /// <summary>The in-game menu can't draw vectors, so it gets the manager's artwork as PNGs.</summary>
    static void ExportArt(string artXaml, string dir)
    {
        var art = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(File.ReadAllText(artXaml));
        foreach (var (key, file, w, h) in new[]
                 {
                     ("ArtLeaf", "art-leaf.png", 128, 128), ("ArtPlant", "art-plant.png", 192, 192),
                     ("ArtPistol", "art-pistol.png", 96, 96), ("ArtKnife", "art-knife.png", 96, 96),
                     ("ArtBat", "art-bat.png", 96, 96), ("ArtCrest", "art-crest.png", 480, 480),
                 })
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawImage((ImageSource)art[key], new Rect(0, 0, w, h));
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            File.WriteAllBytes(Path.Combine(dir, file), Encode(bmp));
        }
        Console.WriteLine("Wrote artwork to " + dir);
    }

    static byte[] Encode(BitmapSource bmp)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>ICO with PNG-compressed frames (supported by Windows Vista and later).</summary>
    static void WriteIco(string path, List<(int size, byte[] png)> frames)
    {
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((short)0); w.Write((short)1); w.Write((short)frames.Count);
        int offset = 6 + 16 * frames.Count;
        foreach (var (size, png) in frames)
        {
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(png.Length); w.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in frames) w.Write(png);
    }

    /// <summary>Preview strip: every size at 1:1 on dark and light backgrounds, plus a 256 hero.</summary>
    static void WritePreview(string path)
    {
        int w = 900, h = 420;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(C("#16181D")), null, new Rect(0, 0, w, h / 2.0));
            dc.DrawRectangle(new SolidColorBrush(C("#F3F4F6")), null, new Rect(0, h / 2.0, w, h / 2.0));
            var hero = Render(256);
            dc.DrawImage(hero, new Rect(20, (h - 256) / 2.0, 256, 256));
            double x = 310;
            foreach (var s in new[] { 16, 24, 32, 48, 64, 128 })
            {
                var img = Render(s);
                dc.DrawImage(img, new Rect(x, 105 - s / 2.0, s, s));
                dc.DrawImage(img, new Rect(x, 315 - s / 2.0, s, s));
                var label = new FormattedText($"{s}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 12, Brushes.Gray, 1.0);
                dc.DrawText(label, new Point(x + s / 2.0 - label.Width / 2, 200));
                x += s + 40;
            }
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        File.WriteAllBytes(path, Encode(bmp));
    }
}
