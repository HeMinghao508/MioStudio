using MioStudio.Core;

namespace MioStudio.Capture;

// Build demonstration labels from physical keycaps, independent of the keyboard
// layout, typed characters and IME composition. Used only for opted-in takes.
internal sealed class KeycapOverlay
{
    internal static ReadOnlySpan<byte> AdditionalKeys =>
        [0x13, 0x14, 0x29, 0x2A, 0x2B, 0x2C, 0x2F, 0x5D, 0x5F, 0x90, 0x91,
         0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7];
    private static ReadOnlySpan<byte> Modifiers => [0x11, 0x12, 0x5B, 0x10];
    private readonly List<KeyEvent> _labels = [];
    private readonly bool[] _held = new bool[256], _ignore = new bool[256];
    private bool _fresh = true, _modifierOnly;

    internal void Leave() => _fresh = true;
    internal void IncludeShortcut(KeyEvent shortcut) => _labels.Add(shortcut);
    internal KeyEvent[] Finish() => [.. _labels];

    internal void Update(double time, ReadOnlySpan<bool> down)
    {
        // A key held through pause, hiding the controls or entering the source
        // is not part of the next demonstration until pressed again.
        if (_fresh)
        {
            down.CopyTo(_ignore);
            Array.Clear(_held);
            _modifierOnly = false;
            _fresh = false;
            return;
        }
        bool pressed = false, released = false;
        for (int i = 8; i < down.Length; i++)
        {
            _ignore[i] &= down[i];
            bool next = down[i] && !_ignore[i];
            if (next == _held[i]) continue;
            if (next) pressed = true; else released = true;
            _held[i] = next;
        }
        if (released) _modifierOnly = false;
        if (!pressed) return;
        // These are the recorder's own pause, stop and visibility commands.
        if (_held[0x11] && _held[0x10] && (_held[0x78] || _held[0x79] || _held[0x7A])) return;
        var parts = new List<string>(4);
        foreach (byte code in Modifiers)
            if (_held[code]) parts.Add(Name(code)!);
        int modifiers = parts.Count;
        for (int i = 8; i < down.Length; i++)
            if (_held[i] && !Modifiers.Contains((byte)i) && Name(i) is { } label) parts.Add(label);
        if (parts.Count == 0) return;
        // Fold a quick modifier prefix into its chord, keeping a solo modifier.
        if (_modifierOnly && time - _labels[^1].Time <= .18) _labels.RemoveAt(_labels.Count - 1);
        _modifierOnly = modifiers == parts.Count;
        string text = string.Join(" + ", parts);
        _labels.Add(new(time, text.Length <= 256 ? text : text[..255] + "…"));
    }

    private static string? Name(int code) => code switch
    {
        8 => "Backspace", 9 => "Tab", 13 => "Enter", 16 => "Shift", 17 => "Ctrl", 18 => "Alt",
        19 => "Pause", 20 => "Caps Lock", 27 => "Esc", 32 => "Space", 33 => "Page Up", 34 => "Page Down",
        35 => "End", 36 => "Home", 37 => "Left", 38 => "Up", 39 => "Right", 40 => "Down",
        41 => "Select", 42 => "Print", 43 => "Execute", 44 => "PrtSc", 45 => "Insert", 46 => "Delete", 47 => "Help",
        >= 48 and <= 57 or >= 65 and <= 90 => ((char)code).ToString(),
        91 => "Win", 93 => "Menu", 95 => "Sleep",
        >= 96 and <= 105 => $"Num {code - 96}",
        106 => "Num *", 107 => "Num +", 108 => "Num ,", 109 => "Num -", 110 => "Num .", 111 => "Num /",
        >= 112 and <= 135 => $"F{code - 111}",
        144 => "Num Lock", 145 => "Scroll Lock",
        166 => "Back", 167 => "Forward", 168 => "Refresh", 169 => "Stop", 170 => "Search",
        171 => "Favorites", 172 => "Browser", 173 => "Mute", 174 => "Volume -", 175 => "Volume +",
        176 => "Next", 177 => "Previous", 178 => "Media Stop", 179 => "Play/Pause",
        180 => "Mail", 181 => "Media", 182 => "App 1", 183 => "App 2",
        186 => ";", 187 => "=", 188 => ",", 189 => "-", 190 => ".", 191 => "/", 192 => "`",
        219 => "[", 220 or 226 => "\\", 221 => "]", 222 => "'", 223 => "OEM 8",
        _ => null
    };
}
