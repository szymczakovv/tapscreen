using System.Runtime.InteropServices;
namespace Panel;

public sealed record Shortcut(string Id, string Name, string Combo, string Glyph);

public static class Shortcuts
{
    const string KeyGlyph =
        "M4 5h16a3 3 0 0 1 3 3v8a3 3 0 0 1-3 3H4a3 3 0 0 1-3-3V8a3 3 0 0 1 3-3zM4 7a1 1 0 0 0-1 1v8a1 1 0 0 0 1 1h16a1 1 0 0 0 1-1V8a1 1 0 0 0-1-1zM5.500 9h2v2h-2zM9.200 9h2v2h-2zM12.900 9h2v2h-2zM16.600 9h2v2h-2zM7.500 13.200h9v2h-9z";
    public static readonly Shortcut[] Built = [
        new("lock", "Zablokuj komputer", "Win + L",
            "M7 10V7a5 5 0 0 1 10 0v3h.5A1.500 1.500 0 0 1 19 11.500v8a1.500 1.500 0 0 1-1.500 1.500h-11A1.500 1.500 0 0 1 5 19.500v-8A1.500 1.500 0 0 1 6.500 10zm2 0h6V7a3 3 0 0 0-6 0z"),
        new("snip", "Wycinek ekranu", "Win + Shift + S", "M4 4h6v2H6v4H4zM14 4h6v6h-2V6h-4zM4 14h2v4h4v2H4zM18 14h2v6h-6v-2h4zM9 9h6v6H9z"),
        new("desk", "Pokaż pulpit", "Win + D",
            "M3 5.500A1.500 1.500 0 0 1 4.500 4h15A1.500 1.500 0 0 1 21 5.500v10a1.500 1.500 0 0 1-1.500 1.500H13v2h3v2H8v-2h3v-2H4.500A1.500 1.500 0 0 1 3 15.500z"),
        new("tab", "Przełącz okno", "Alt + Tab", "M4 4h11v3H9v8H4zM11 9h9v11h-9z"),
        new("clip", "Historia schowka", "Win + V",
            "M9 3h6v2h3a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1h3zM8 10v2h8v-2zM8 14v2h6v-2z"),
        new("tasks", "Menedżer zadań", "Ctrl + Shift + Esc", "M4 13h3v7H4zM10.500 8h3v12h-3zM17 4h3v16h-3z"),
        new("new", "Nowa rozmowa", "Ctrl + N", "M5 4h14a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2h-7l-5 4v-4H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z"),
        new("sleep", "Uśpij komputer", "Uśpienie", "M20 14.500A8.500 8.500 0 0 1 9.500 4 8.500 8.500 0 1 0 20 14.500z")
    ];
    public static IEnumerable<Shortcut> All(Settings s) => Built.Concat(s.Shortcuts.Select(c => new Shortcut(c.Id, c.Name, c.Combo,
                                                                                                             KeyGlyph)));
    public static Shortcut? Find(Settings s, string? id) => id == null ? null : All(s).FirstOrDefault(x => x.Id == id);

    [DllImport("user32.dll")]
    static extern bool LockWorkStation();
    [DllImport("powrprof.dll")]
    static extern bool SetSuspendState(bool h, bool f, bool w);

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT
    {
        public int Type;
        public int Pad;
        public ushort Vk, Scan;
        public int Flags, Time;
        public IntPtr Extra;
        public long Rest;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint n, INPUT[] i, int s);
    [DllImport("user32.dll")]
    static extern uint MapVirtualKey(uint c, uint t);
    static readonly Dictionary<string, ushort> Names =
        new(StringComparer.OrdinalIgnoreCase) { ["Ctrl"] = 0xA2,   ["Shift"] = 0xA0, ["Alt"] = 0xA4,   ["Win"] = 0x5B,    ["Esc"] = 0x1B,
                                                ["Tab"] = 9,       ["Enter"] = 13,   ["Spacja"] = 32,  ["Backspace"] = 8, ["Delete"] = 0x2E,
                                                ["Insert"] = 0x2D, ["Home"] = 0x24,  ["End"] = 0x23,   ["PgUp"] = 0x21,   ["PgDn"] = 0x22,
                                                ["Lewo"] = 0x25,   ["Góra"] = 0x26,  ["Prawo"] = 0x27, ["Dół"] = 0x28,    ["PrtSc"] = 0x2C,
                                                ["Pause"] = 0x13 };

    static ushort Vk(string n)
    {
        if (Names.TryGetValue(n, out var v))
            return v;
        if (n.Length == 1 && char.IsAsciiLetterOrDigit(n[0]))
            return char.ToUpperInvariant(n[0]);
        if (n.Length > 1 && (n[0] is 'F' or 'f') && int.TryParse(n[1..], out int f) && f is > 0 and < 25)
            return (ushort)(0x6F + f);
        return n.StartsWith('#') && ushort.TryParse(n[1..], out var r) ? r : (ushort)0;
    }

    public static string NameOf(int vk) => vk switch { >= 0x30 and <= 0x39 or >= 0x41 and <=
                                                           0x5A => ((char)vk).ToString(),
                                                       >= 0x70 and <=
                                                           0x87 => "F" + (vk - 0x6F),
                                                       _ => Names.FirstOrDefault(p => p.Value == vk).Key ?? "#" + vk };

    public static void Press(Shortcut s)
    {
        if (s.Id == "lock")
        {
            LockWorkStation();
            return;
        }
        if (s.Id == "sleep")
        {
            Task.Run(() =>
                     {
                         Thread.Sleep(600);
                         SetSuspendState(false, false, false);
                     });
            return;
        }
        var k = s.Combo.Split(" + ").Select(Vk).Where(v => v != 0).ToArray();
        if (k.Length == 0)
            return;
        INPUT I(ushort v, bool up) => new() { Type = 1, Vk = v, Scan = (ushort)MapVirtualKey(v, 0),
                                              Flags = (up ? 2 : 0) | (v is >= 0x21 and <= 0x2E or 0x5B ? 1 : 0) };
        var l = k.Select(v => I(v, false)).Concat(k.Reverse().Select(v => I(v, true))).ToArray();
        if (SendInput((uint)l.Length, l, Marshal.SizeOf<INPUT>()) != l.Length)
            Log.Write("keys blocked: " + Marshal.GetLastWin32Error());
    }
}
