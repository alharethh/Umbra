using System.IO;
using System.Text;
using Umbra.Shell.Tasks;

namespace Umbra.Shell.Tests;

/// <summary>
/// Bringing the Windows taskbar's pins across. Umbra started with no pins of its own, so a first
/// run showed only what was already open, and every pinned-but-closed application was missing
/// until it was opened and pinned again.
/// </summary>
public sealed class WindowsPinImportTests : IDisposable
{
    private const string Store = "Microsoft.WindowsStore_8wekyb3d8bbwe!App";
    private const string Terminal = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"umbra-import-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        try { File.Delete(_path); } catch (IOException) { }
    }

    /// <summary>
    /// A stand-in for the Favorites value: item ID lists carry their text as UTF-16 among bytes
    /// that are not text, and nothing promises it starts on an even byte.
    /// </summary>
    private static byte[] Favorites(params string[] texts)
    {
        List<byte> bytes = [0x00];
        byte noise = 0x11;

        foreach (string text in texts)
        {
            // A few bytes of not-text, an odd number of them, so the pins after it are misaligned.
            bytes.AddRange([0x14, 0x00, 0x1F, noise++, 0xBE]);
            bytes.AddRange(Encoding.Unicode.GetBytes(text));
            bytes.AddRange([0x00, 0x00]);
        }

        return [.. bytes];
    }

    private static string[] Described(IEnumerable<WindowsPin> pins) =>
        [.. pins.Select(p => p.Shortcut ?? p.AppId ?? "?")];

    [Fact]
    public void Pins_Come_Back_In_The_Taskbars_Order()
    {
        byte[] favorites = Favorites(
            @"C:\Users\mx\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\File Explorer.lnk",
            Store,
            "Google Chrome.lnk",
            Terminal);

        IReadOnlyList<WindowsPin> order = TaskbarPinOrder.Order(favorites, ["Google Chrome.lnk", "File Explorer.lnk"]);

        Assert.Equal(["File Explorer.lnk", Store, "Google Chrome.lnk", Terminal], Described(order));
    }

    [Fact]
    public void A_Shortcut_The_Order_Does_Not_Mention_Is_Still_Pinned_After_The_Rest()
    {
        // The folder says what is pinned; the value only says in what order. A shortcut added
        // behind Explorer's back is still a pin.
        byte[] favorites = Favorites("Google Chrome.lnk");

        IReadOnlyList<WindowsPin> order = TaskbarPinOrder.Order(favorites, ["Zed.lnk", "Google Chrome.lnk", "Audacity.lnk"]);

        Assert.Equal(["Google Chrome.lnk", "Audacity.lnk", "Zed.lnk"], Described(order));
    }

    [Fact]
    public void With_No_Order_Recorded_The_Shortcuts_Are_Pinned_By_Name()
    {
        IReadOnlyList<WindowsPin> order = TaskbarPinOrder.Order(null, ["Spotify.lnk", "Discord.lnk"]);

        Assert.Equal(["Discord.lnk", "Spotify.lnk"], Described(order));
    }

    [Fact]
    public void An_App_Id_Mentioned_Twice_Is_One_Pin_At_Its_First_Place()
    {
        byte[] favorites = Favorites(Store, "Google Chrome.lnk", Store);

        IReadOnlyList<WindowsPin> order = TaskbarPinOrder.Order(favorites, ["Google Chrome.lnk"]);

        Assert.Equal([Store, "Google Chrome.lnk"], Described(order));
    }

    [Fact]
    public void Text_That_Is_Not_An_App_Id_Is_Not_Pinned()
    {
        // No publisher hash, no '!': a folder name, a desktop application's own ID.
        byte[] favorites = Favorites("Microsoft.Windows.Explorer", "Chrome", "Quick Launch", "Program Files");

        Assert.Empty(TaskbarPinOrder.Order(favorites, []));
    }

    [Fact]
    public void Import_Appends_In_The_Order_Given_And_Writes_Once()
    {
        PinSettings pins = new(_path);
        Assert.False(pins.HadFile);

        int changed = 0;
        pins.Changed += () => changed++;

        int added = pins.Import(
        [
            new PinnedApp(@"C:\Windows\explorer.exe", @"C:\Windows\explorer.exe", "File Explorer"),
            new PinnedApp(Store, PinnedApp.AppsFolderPrefix + Store, Store),
        ]);

        Assert.Equal(2, added);
        Assert.Equal(1, changed);
        Assert.Equal([@"C:\Windows\explorer.exe", Store], pins.Pins.Select(p => p.Key));

        PinSettings reloaded = new(_path);
        Assert.True(reloaded.HadFile);
        Assert.Equal([@"C:\Windows\explorer.exe", Store], reloaded.Pins.Select(p => p.Key));
    }

    [Fact]
    public void Import_Leaves_What_Is_Already_Pinned_Where_It_Is()
    {
        // Pinned here from its window, so keyed by its app user model ID; Windows' pin of the same
        // program arrives keyed by the executable. One icon, not two.
        File.WriteAllLines(_path,
        [
            "# Pinned applications, in bar order. key|path|name",
            @"Chrome|C:\Program Files\Google\Chrome\Application\chrome.exe|Google Chrome",
            $"{Store}|{PinnedApp.AppsFolderPrefix}{Store}|Microsoft Store",
        ]);

        PinSettings pins = new(_path);

        int added = pins.Import(
        [
            new PinnedApp(@"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "Google Chrome"),
            new PinnedApp(Store, PinnedApp.AppsFolderPrefix + Store, Store),
            new PinnedApp(@"C:\Windows\explorer.exe", @"C:\Windows\explorer.exe", "File Explorer"),
        ]);

        Assert.Equal(1, added);
        Assert.Equal(["Chrome", Store, @"C:\Windows\explorer.exe"], pins.Pins.Select(p => p.Key));
        Assert.Equal("Microsoft Store", pins.Pins[1].Name);
    }

    [Fact]
    public void Importing_Nothing_New_Writes_Nothing()
    {
        PinSettings pins = new(_path);
        int changed = 0;
        pins.Changed += () => changed++;

        Assert.Equal(0, pins.Import([]));
        Assert.Equal(0, changed);
        Assert.False(File.Exists(_path));
    }

    /// <summary>The menu item can be used any number of times without growing the row.</summary>
    [Fact]
    public void Importing_Twice_Adds_Nothing_The_Second_Time()
    {
        PinSettings pins = new(_path);
        PinnedApp[] windows = [new(@"C:\Windows\explorer.exe", @"C:\Windows\explorer.exe", "File Explorer")];

        Assert.Equal(1, pins.Import(windows));
        Assert.Equal(0, pins.Import(windows));
        Assert.Single(pins.Pins);
    }
}
