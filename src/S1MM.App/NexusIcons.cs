using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using S1MM.Core;
using S1MM.InGame;

namespace S1MM.App;

/// <summary>
/// Saves a mod's Nexus picture as X.png next to each X.dll an install wrote, where both the mod manager
/// and the in-game mod menu look for icons (<see cref="ModCatalog.FindIcon"/>).
/// </summary>
internal static class NexusIcons
{
    private const int Size = 128;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 8 * 1024 * 1024 };

    /// <summary>Returns the paths (relative to the game root) of the icons written.</summary>
    public static async Task<List<string>> SaveAsync(NexusClient nexus, GameInstall game, InstallRecord record, int modId)
    {
        var written = new List<string>();
        var targets = new List<string>();
        foreach (var rel in record.Files.Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
        {
            var dll = Path.Combine(game.RootPath, rel);
            var dir = Path.GetDirectoryName(dll)!;
            // Leave pictures the mod ships itself alone.
            if (ModCatalog.FindIcon(dir, Path.GetFileName(dll)) == null)
                targets.Add(Path.Combine(dir, Path.GetFileNameWithoutExtension(dll) + ".png"));
        }
        if (targets.Count == 0) return written;

        var mod = await nexus.GetModAsync(modId);
        if (!Uri.TryCreate(mod.PictureUrl, UriKind.Absolute, out var url) || !IsNexusUrl(url)) return written;

        var png = ToIcon(await Http.GetByteArrayAsync(url));
        foreach (var target in targets)
        {
            await File.WriteAllBytesAsync(target, png);
            written.Add(Path.GetRelativePath(game.RootPath, target));
        }
        return written;
    }

    private static bool IsNexusUrl(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps &&
        (url.Host.EndsWith(".nexusmods.com", StringComparison.OrdinalIgnoreCase) ||
         url.Host.EndsWith(".nexus-cdn.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Centre-crops to a square, scales to 128px, rounds the corners and encodes as PNG.</summary>
    private static byte[] ToIcon(byte[] picture)
    {
        using var input = new MemoryStream(picture);
        var source = BitmapDecoder.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            var brush = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
            dc.DrawRoundedRectangle(brush, null, new Rect(0, 0, Size, Size), Size * 0.22, Size * 0.22);
        }
        var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}
