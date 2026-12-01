using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace S1MM.App;

/// <summary>
/// The mod manager is a single exe with no installer, so Windows search doesn't know about it.
/// A per-user Start menu shortcut (no admin needed) makes it show up there.
/// </summary>
internal static class StartMenuShortcut
{
    private static string LinkPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Schedule I Mod Manager.lnk");

    /// <summary>Creates or repoints the shortcut (the exe may have been moved), or removes it.</summary>
    public static void Apply(bool wanted)
    {
        try
        {
            if (!wanted)
            {
                File.Delete(LinkPath);
                return;
            }
            var exe = Environment.ProcessPath;
            // Run straight out of a zip, the exe sits in a temp folder that won't be there later.
            if (exe == null || Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
                exe.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) return;
            if (string.Equals(CurrentTarget(), exe, StringComparison.OrdinalIgnoreCase)) return;

            var link = (IShellLinkW)new ShellLink();
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetDescription("Mod manager for Schedule I");
            link.SetIconLocation(exe, 0);
            ((IPersistFile)link).Save(LinkPath, true);
        }
        catch (Exception ex) { Log.Error("Couldn't update the Start menu shortcut", ex); } // never block startup
    }

    private static string? CurrentTarget()
    {
        if (!File.Exists(LinkPath)) return null;
        var link = (IShellLinkW)new ShellLink();
        ((IPersistFile)link).Load(LinkPath, 0);
        var target = new StringBuilder(1024);
        link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
        return target.ToString();
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    // Method order is the COM vtable order; don't rearrange.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, int flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
        void Resolve(IntPtr window, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
