using System.Text.RegularExpressions;

namespace Umbra.Shell.Tasks;

/// <summary>One of the Windows taskbar's pins, as <see cref="TaskbarPinOrder"/> finds it.</summary>
/// <param name="Shortcut">
/// The file name of its shortcut in the pinned folder, for a desktop application; otherwise null.
/// </param>
/// <param name="AppId">
/// Its app user model ID, for a packaged application, which Windows pins without a shortcut;
/// otherwise null.
/// </param>
internal sealed record WindowsPin(string? Shortcut, string? AppId);

/// <summary>
/// The order the Windows taskbar shows its pins in, read from Explorer's own record of them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two places, and only one of them has the order.</b> A desktop application's pin is a
/// shortcut in <c>User Pinned\TaskBar</c>, and a folder has no order. A packaged application's pin
/// (Store, Settings, Terminal) has no shortcut at all. Both are listed, in the order the taskbar
/// shows them, in <c>HKCU\…\Explorer\Taskband</c>'s <c>Favorites</c> value: one shell item ID list
/// per pin, back to back.
/// </para>
/// <para>
/// <b>Read by searching it rather than parsing it.</b> The format is undocumented and has changed
/// between Windows releases, and a parser that is wrong about one field is wrong about every pin
/// after it. What is stable is what an item ID list has to carry to be resolved at all: a
/// shortcut's long file name and a packaged application's ID, both as UTF-16 text. So the value is
/// searched for exactly those, and each pin's place is where it first appears. A pin the value does
/// not mention still comes back, after the ones it does, in name order — the folder is the
/// authority on <i>what</i> is pinned, the value only on the order.
/// </para>
/// <para>
/// An app ID found this way is only a candidate: the caller keeps it only if its package is
/// installed, which is what stops a stray run of bytes that happens to look like one from becoming
/// a pin. Pure, so it can be tested without a registry.
/// </para>
/// </remarks>
internal static class TaskbarPinOrder
{
    /// <summary>
    /// A packaged application's ID: <c>Name_PublisherId!App</c>. The publisher ID is the
    /// 13-character hash every package family name ends in, which is what makes a match more than a
    /// coincidence of letters.
    /// </summary>
    private static readonly Regex PackagedAppId = new(
        @"[A-Za-z0-9][A-Za-z0-9.\-]{0,63}_[a-z0-9]{13}![A-Za-z][A-Za-z0-9.]{0,63}",
        RegexOptions.CultureInvariant);

    /// <summary>The taskbar's pins, in its order.</summary>
    /// <param name="favorites">The <c>Favorites</c> value, or null when there is none.</param>
    /// <param name="shortcuts">File names of the shortcuts in the pinned folder, extension included.</param>
    public static IReadOnlyList<WindowsPin> Order(byte[]? favorites, IReadOnlyCollection<string> shortcuts)
    {
        ArgumentNullException.ThrowIfNull(shortcuts);

        List<(long At, WindowsPin Pin)> found = [];
        List<string> unplaced = [];

        // Text in an item ID list need not start on an even byte, so the value is read both ways.
        string even = Utf16(favorites, 0);
        string odd = Utf16(favorites, 1);

        foreach (string shortcut in shortcuts.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(shortcut)) continue;

            long at = FirstByte(even, odd, shortcut);
            if (at >= 0) found.Add((at, new WindowsPin(shortcut, null)));
            else unplaced.Add(shortcut);
        }

        Dictionary<string, long> appIds = new(StringComparer.OrdinalIgnoreCase);
        CollectAppIds(even, 0, appIds);
        CollectAppIds(odd, 1, appIds);

        foreach ((string appId, long at) in appIds)
            found.Add((at, new WindowsPin(null, appId)));

        return
        [
            .. found.OrderBy(f => f.At).Select(f => f.Pin),
            .. unplaced.Order(StringComparer.OrdinalIgnoreCase).Select(s => new WindowsPin(s, null)),
        ];
    }

    /// <summary>
    /// The bytes from <paramref name="offset"/> as UTF-16 code units, one char per two bytes
    /// exactly, so that char <c>i</c> is byte <c>offset + 2i</c>. Decoded by hand rather than
    /// through <see cref="System.Text.Encoding"/>, which would be free to fold invalid sequences.
    /// </summary>
    private static string Utf16(byte[]? bytes, int offset)
    {
        if (bytes is null || bytes.Length < offset + 2) return string.Empty;

        char[] chars = new char[(bytes.Length - offset) / 2];
        for (int i = 0; i < chars.Length; i++)
            chars[i] = (char)(bytes[offset + 2 * i] | (bytes[offset + 2 * i + 1] << 8));

        return new string(chars);
    }

    private static long FirstByte(string even, string odd, string text)
    {
        int inEven = even.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        int inOdd = odd.IndexOf(text, StringComparison.OrdinalIgnoreCase);

        long a = inEven >= 0 ? 2L * inEven : long.MaxValue;
        long b = inOdd >= 0 ? 2L * inOdd + 1 : long.MaxValue;
        long first = Math.Min(a, b);

        return first == long.MaxValue ? -1 : first;
    }

    private static void CollectAppIds(string text, int offset, Dictionary<string, long> into)
    {
        foreach (Match match in PackagedAppId.Matches(text))
        {
            long at = offset + 2L * match.Index;
            if (!into.TryGetValue(match.Value, out long known) || at < known) into[match.Value] = at;
        }
    }
}
