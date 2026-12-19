using System;
using System.Collections.Generic;
using System.Linq;

namespace NotchLite;

/// <summary>คีย์ลัดทั่วระบบ เช่น "Ctrl+Alt+Space" แปลงไป/กลับจากข้อความ (ไม่พึ่ง WPF ทดสอบได้ตรง ๆ)</summary>
internal readonly record struct HotkeySpec(uint Mods, uint Vk)
{
    public const uint Alt = 0x1, Ctrl = 0x2, Shift = 0x4, Win = 0x8;

    /// <summary>ใช้ได้ต้องมีปุ่มหลัก และมี Ctrl / Alt / Win อย่างน้อยหนึ่งตัว (กันชนกับการพิมพ์ปกติ)</summary>
    public bool IsValid => Vk != 0 && (Mods & (Alt | Ctrl | Win)) != 0;

    private static readonly (string Name, uint Vk)[] Named =
    {
        ("Space", 0x20), ("Up", 0x26), ("Down", 0x28), ("Left", 0x25), ("Right", 0x27),
        ("Home", 0x24), ("End", 0x23), ("PageUp", 0x21), ("PageDown", 0x22), ("Insert", 0x2D), ("Delete", 0x2E),
    };

    public static string? KeyName(uint vk)
    {
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
        if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
        if (vk >= 0x60 && vk <= 0x69) return "Num" + (vk - 0x60);
        foreach (var (n, v) in Named) if (v == vk) return n;
        return null;
    }

    public static uint VkFromName(string name)
    {
        if (name.Length == 1)
        {
            char c = char.ToUpperInvariant(name[0]);
            if (c >= 'A' && c <= 'Z') return c;
            if (c >= '0' && c <= '9') return c;
        }
        if (name.Length >= 2 && (name[0] == 'F' || name[0] == 'f') && int.TryParse(name[1..], out int f) && f >= 1 && f <= 24)
            return (uint)(0x6F + f);
        if (name.Length == 4 && name.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && char.IsDigit(name[3]))
            return (uint)(0x60 + (name[3] - '0'));
        foreach (var (n, v) in Named)
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return v;
        return 0;
    }

    public static string ModsText(uint mods)
    {
        var parts = new List<string>();
        if ((mods & Ctrl) != 0) parts.Add("Ctrl");
        if ((mods & Alt) != 0) parts.Add("Alt");
        if ((mods & Shift) != 0) parts.Add("Shift");
        if ((mods & Win) != 0) parts.Add("Win");
        return string.Join("+", parts);
    }

    public static uint ParseMods(string? text)
    {
        uint m = 0;
        foreach (var p in (text ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (p.ToLowerInvariant())
            {
                case "ctrl" or "control": m |= Ctrl; break;
                case "alt": m |= Alt; break;
                case "shift": m |= Shift; break;
                case "win" or "windows": m |= Win; break;
            }
        }
        return m;
    }

    public override string ToString()
    {
        string? k = KeyName(Vk);
        if (k == null) return "";
        string m = ModsText(Mods);
        return m.Length == 0 ? k : m + "+" + k;
    }

    /// <summary>อ่านข้อความเช่น "Ctrl+Alt+Space" (ตัวใหญ่เล็กไม่สน) ไม่ถูกต้อง/ไม่ปลอดภัย = false</summary>
    public static bool TryParse(string? text, out HotkeySpec spec)
    {
        spec = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;
        uint vk = VkFromName(parts[^1]);
        if (vk == 0) return false;
        uint mods = ParseMods(string.Join("+", parts.Take(parts.Length - 1)));
        var s = new HotkeySpec(mods, vk);
        if (!s.IsValid) return false;
        spec = s;
        return true;
    }
}
