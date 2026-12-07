using System.IO;
using System.Runtime.InteropServices;
using Umbra.Shell.Diagnostics;
using Umbra.Shell.Shell;

namespace Umbra.Shell.Tasks;

/// <summary>
/// The applications pinned to the Windows taskbar, as pins for this one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why:</b> Umbra keeps pins of its own and started with none, so the first thing anyone saw
/// on replacing their taskbar was every application they had pinned gone, until each one was
/// opened and pinned again. A taskbar that only shows what is already running has lost most of
/// the reason for having one. Reported exactly that way. These are read on the first run, and
/// again whenever the bar's menu asks.
/// </para>
/// <para>
/// A desktop application's pin is a shortcut in <see cref="PinnedFolder"/>, pinned here by the
/// executable it starts — the same rule as dropping that shortcut on the bar
/// (<see cref="DroppedExecutables"/>), and for the same reason: a pin records a path and nothing
/// else, so a shortcut that passes arguments is left out rather than pinned as something that
/// starts differently. A packaged application's pin has no shortcut, and is pinned by its app ID
/// once its package is confirmed installed. The order is the Windows taskbar's
/// (<see cref="TaskbarPinOrder"/>).
/// </para>
/// <para>
/// Only reads. Nothing about the Windows taskbar's own pins is changed, so going back to it
/// finds them as they were.
/// </para>
/// </remarks>
internal static class WindowsTaskbarPins
{
    /// <summary>Where Explorer keeps the shortcuts of the taskbar's desktop-application pins.</summary>
    public static string PinnedFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");

    /// <summary>Where Explorer records every pin, in the order the taskbar shows them.</summary>
    private const string TaskbandKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";

    private const string FavoritesValue = "Favorites";

    /// <summary>The Windows taskbar's pins that can be pinned here, in its order.</summary>
    public static List<PinnedApp> Read(PackagedExecutable? packages = null)
    {
        PackagedExecutable installed = packages ?? PackagedExecutable.Shared;
        string folder = PinnedFolder;

        List<string> shortcuts = ShortcutsIn(folder);
        byte[]? favorites = ReadFavorites();

        List<PinnedApp> pins = [];

        foreach (WindowsPin pin in TaskbarPinOrder.Order(favorites, shortcuts))
        {
            PinnedApp? app = pin.Shortcut is { } shortcut
                ? FromShortcut(Path.Combine(folder, shortcut), installed)
                : FromAppId(pin.AppId!, pin.AppId!, installed);

            if (app is null) continue;
            if (pins.Any(p => AppIdentity.Same(p.Key, app.Key) || (!app.IsPackaged && AppIdentity.Same(p.Path, app.Path))))
                continue;

            pins.Add(app);
        }

        BringUpLog.Write(
            $"windows pins: {pins.Count} read from {shortcuts.Count} shortcuts and " +
            $"{(favorites is null ? "no Favorites value" : $"a {favorites.Length}-byte Favorites value")}");

        return pins;
    }

    private static List<string> ShortcutsIn(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            return [.. Directory.GetFiles(folder, "*.lnk").Select(f => Path.GetFileName(f))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, $"windows pins: could not list {folder}");
            return [];
        }
    }

    private static byte[]? ReadFavorites()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(TaskbandKey);
            return key?.GetValue(FavoritesValue) as byte[];
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            BringUpLog.Write(e, "windows pins: could not read the taskbar's order");
            return null;
        }
    }

    /// <summary>A pin for a shortcut in the pinned folder, or null when it cannot be one.</summary>
    private static PinnedApp? FromShortcut(string file, PackagedExecutable installed)
    {
        string name = Path.GetFileNameWithoutExtension(file);

        try
        {
            object? link = ShellLinkInterop.Create();
            if (link is null) return null;

            ((ShellLinkInterop.IPersistFile)link).Load(file, 0);
            (string target, string arguments, _, _) = ShellLinkInterop.Describe(link);

            if (Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                if (!string.IsNullOrWhiteSpace(arguments))
                {
                    BringUpLog.Write($"windows pins: not pinning {name}, it passes arguments a pin cannot carry: {arguments}");
                    return null;
                }

                // Keyed by the path, as a dropped executable is. If the application's windows turn
                // out to carry an app user model ID, the model adopts it the first time it runs.
                string executable = Path.GetFullPath(target);
                return new PinnedApp(executable, executable, name);
            }

            // No file behind it: a shortcut to a packaged application, which only its ID can start.
            string appId = ShellLinkInterop.AppUserModelId(link);
            if (!string.IsNullOrWhiteSpace(appId)) return FromAppId(appId.Trim(), name, installed);

            BringUpLog.Write($"windows pins: not pinning {name}, it starts neither a program nor an app ('{target}')");
            return null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or IOException)
        {
            BringUpLog.Write(e, $"windows pins: could not read {file}");
            return null;
        }
    }

    /// <summary>A pin for a packaged application, if it is installed.</summary>
    /// <param name="appId">Its app user model ID.</param>
    /// <param name="name">
    /// What to call it until the shell has named it; the model renames packaged pins as soon as
    /// it has.
    /// </param>
    /// <param name="installed">Asked whether the package is installed.</param>
    private static PinnedApp? FromAppId(string appId, string name, PackagedExecutable installed)
    {
        if (PinPresence.FamilyOf(appId) is not { } family) return null;

        // Definitely installed, and nothing less. This is what keeps a run of bytes in the
        // Favorites value that merely looks like an app ID off the bar.
        if (installed.AnyInstalled(family) != true)
        {
            BringUpLog.Write($"windows pins: not pinning {appId}, its package is not installed");
            return null;
        }

        return new PinnedApp(appId, PinnedApp.AppsFolderPrefix + appId, name);
    }
}
