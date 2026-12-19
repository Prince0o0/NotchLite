using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Win32;

namespace NotchLite;

/// <summary>
/// ค่าตั้งค่าทั้งหมดของโปรแกรม เก็บที่ %LocalAppData%\NotchLite\settings.json
/// แก้ค่าแล้วเรียก AppSettings.Save() ทุกส่วนของโปรแกรมจะได้รับ Changed และปรับตามทันที
/// </summary>
public sealed class AppSettings
{
    // ----- ทั่วไป -----
    public bool HideInFullscreen { get; set; } = true;
    public bool HideForGames { get; set; } = true;         // ซ่อน notch ตอนเกมในรายการ GameExes อยู่หน้าสุด
    public string GameExes { get; set; } = "";             // ชื่อโปรเซสของเกม (ไม่มี .exe) คั่นด้วย ,
    public bool TrimMemory { get; set; } = true;        // คืนแรมที่ไม่ได้ใช้ให้ระบบตอนหุบ notch ทิ้งไว้ครู่หนึ่ง
    public int SizePercent { get; set; } = 0;          // 0 = อัตโนมัติ, หรือ 100 / 115 / 130 / 150
    public bool MinimalNotch { get; set; } = false;    // แคปซูลเล็กลงตอนไม่ได้เล่นเพลง
    public bool ShowDate { get; set; } = true;         // โชว์วันที่ข้างนาฬิกา
    public bool Clock24h { get; set; } = true;

    // ----- รูปลักษณ์ -----
    public int NotchWidthPct { get; set; } = 100;      // 60 - 130 (% ความกว้าง notch ตอนย่อ ใช้กับทุกโหมด)
    public int NotchHeight { get; set; } = 34;         // 30 - 48 ความสูง notch ตอนย่อ
    public int NotchRadius { get; set; } = 13;         // 4 - 24 รัศมีมุมล่างตอนย่อ
    public bool FloatingStyle { get; set; } = false;   // false = ติดขอบบน (Classic), true = ลอยใต้ขอบบน (Floating)
    public bool OpenOnClick { get; set; } = false;     // false = ชี้เมาส์เปิด, true = คลิกเปิด
    public bool FastAnimation { get; set; } = false;
    public bool GlassEnabled { get; set; } = false;    // โหมดกระจก: พื้น notch โปร่งแสง
    public int GlassOpacity { get; set; } = 72;        // 40 - 95 (% ความทึบ)
    public string GlassTint { get; set; } = "none";    // "none" หรือสี hex เช่น #0A84FF
    public bool MotionBlur { get; set; } = false;      // เบลอเล็กน้อยตอนขยาย/หด/สลับหน้า
    public string FontKey { get; set; } = "sarabun";   // sarabun | plex | prompt | noto | system (ดู AppFonts)
    public string Theme { get; set; } = "dark";        // auto | dark | light | violet | mint | ember (ธีมหน้าตั้งค่า ดู ThemeManager)
    public string AccentColor { get; set; } = "#0A84FF"; // สีเน้น #RRGGBB (สวิตช์ แถบเลื่อน เมนูที่เลือก)
    public bool AccentOnNotch { get; set; } = false;   // ใช้สีเน้นกับแถบเวลาเพลงและแท็บที่เลือกบน notch (พื้น notch ยังดำ)

    // ----- หน้า (Pages) -----
    public string PageOrder { get; set; } = "music,files,clip,today";
    public string PagesHidden { get; set; } = "";      // รายชื่อหน้าที่ซ่อน คั่นด้วย ,

    // ----- มาสคอตแมว -----
    public bool MascotInMusic { get; set; } = true;    // โชว์ในหน้าเพลงตอนไม่มีเพลง
    public bool MascotAnimate { get; set; } = true;
    public int MascotSleepMin { get; set; } = 3;       // 0 = ไม่หลับ, หรือ 1 / 3 / 10 นาทีที่ไม่ได้แตะเครื่อง

    // ----- เพลง -----
    public bool ShowLyrics { get; set; } = true;
    public double LyricsEarlierSec { get; set; } = 0;  // 0 / 0.3 / 0.6 / 1 วินาที

    // ----- ที่พักไฟล์ -----
    public bool StartWithEmptyShelf { get; set; } = false;
    public bool ShelfAutoSwitch { get; set; } = true;
    public bool ShelfMoveOnDrag { get; set; } = false; // false = คัดลอก

    // ----- คลิปบอร์ด + OCR -----
    public bool ClipboardEnabled { get; set; } = true;
    public int ClipboardMax { get; set; } = 30;               // 10 / 20 / 30 / 50 / 100
    public bool ClipboardRemember { get; set; } = true;       // จำประวัติข้ามการเปิดโปรแกรม
    public bool ClipboardSkipSensitive { get; set; } = true;  // ข้ามสิ่งที่โปรแกรมจัดการรหัสผ่านคัดลอก
    public bool OcrEnabled { get; set; } = true;              // Ctrl+Alt+T
    public bool ColorPickEnabled { get; set; } = true;        // Ctrl+Alt+C จิ้มสีจากหน้าจอ

    // ----- สภาพอากาศ -----
    public bool WeatherEnabled { get; set; } = true;
    public bool WeatherShowInNotch { get; set; } = true;      // โชว์อุณหภูมิในแคปซูลตอนย่อ
    public bool WeatherFahrenheit { get; set; } = false;
    public string WeatherLocationMode { get; set; } = "auto"; // "auto" | "manual"
    public string WeatherCity { get; set; } = "";
    public double WeatherLat { get; set; } = 0;
    public double WeatherLon { get; set; } = 0;
    public bool WeatherShowHourly { get; set; } = true;
    public bool WeatherShowRain { get; set; } = true;
    public bool WeatherShowAir { get; set; } = true;

    // ----- Display -----
    public string StatusRing { get; set; } = "auto";   // "auto" = วงแหวนแบตเตอรี่ (เฉพาะแล็ปท็อป), "cat" = มาสคอตแมว, "off" = ไม่แสดง
    public string NotchScreen { get; set; } = "";      // "" = จอหลัก, หรือชื่ออุปกรณ์จอ (\\.\DISPLAY2)

    // ----- แจ้งเตือนจาก Windows (อ่านจากฐานข้อมูลแจ้งเตือนของ Windows ในเครื่อง ไม่ส่งออกไปไหน) -----
    public bool NotifyEnabled { get; set; } = true;
    public bool NotifyHideText { get; set; } = false;  // true = โชว์แค่ชื่อแอป ไม่โชว์ชื่อผู้ส่ง/ข้อความ
    public int NotifySeconds { get; set; } = 5;        // 3 - 10 วินาทีที่ป้ายค้างอยู่
    public bool NotifyDebug { get; set; } = false;     // true = บันทึกรายละเอียดลง notify.log (รหัสแอป/เลขแถว/ผลลัพธ์ ไม่มีข้อความ)

    // ----- ถาม AI (ผ่าน Claude Code ในเครื่อง ส่งเฉพาะข้อความที่พิมพ์แล้วกดถาม) -----
    public bool AskEnabled { get; set; } = true;
    public string AskModel { get; set; } = "sonnet";     // sonnet | opus | haiku (ชื่อย่อของ Claude Code)
    public string AskEffort { get; set; } = "medium";    // low | medium | high
    /// <summary>รหัสผู้ให้บริการ AI ที่ใช้ตอนนี้ (ว่าง = Claude Code ในเครื่อง)</summary>
    public string AiActive { get; set; } = "";

    // ----- เครื่องมือ: ตัวบอกไมค์/กล้อง, โน้ต, หน้าระบบ (เปิดไว้ตั้งแต่ต้น ปิดเองได้) -----
    public bool PrivacyEnabled { get; set; } = true;     // จุดสีข้าง notch เมื่อมีแอปใช้กล้อง/ไมค์
    public bool PrivacyBanner { get; set; } = true;      // ป้ายสั้น ๆ ตอนแอปเริ่มใช้กล้อง/ไมค์
    public bool PrivacyCameraGuess { get; set; } = false; // ทดลอง: ถ้าบันทึกของ Windows ไม่เห็นกล้อง ให้ดูจากบริการ Frame Server (ไม่ทราบชื่อแอป) ปิดไว้เพราะบริการนี้ค้างทำงานหลังปิดกล้อง จุดจึงขึ้นลวง
    public bool NoteEnabled { get; set; } = true;        // หน้าโน้ตช่องเดียว (เก็บในเครื่องเท่านั้น)
    public bool WarnRam { get; set; } = true;             // เตือนแรมเกือบเต็ม (ทำงานเบื้องหลังแม้ไม่ได้เปิดหน้าระบบ)
    public bool WarnHeat { get; set; } = true;            // เตือนเครื่อง/การ์ดจอร้อนจัด
    public bool WarnInFullscreen { get; set; } = true;    // ให้ป้ายเตือนโผล่ทับตอนเต็มจอ/เล่นเกม
    public bool SysEnabled { get; set; } = true;         // หน้าระบบ CPU/RAM/อุณหภูมิ/GPU (อ่านค่าเฉพาะตอนเปิดหน้านี้)
    public Dictionary<string, bool> NotifyAppOn { get; set; } = new();       // key แอป -> เปิดป้ายไหม (ไม่มี = ปิด)
    public Dictionary<string, string> NotifyAppNames { get; set; } = new();  // key แอป -> ชื่อที่โชว์ (แอปที่เคยเห็นแจ้งเตือน)

    // ----- แท็บเครื่องมือ: จับเวลา / เตือน / to-do / นาฬิกาโลก / ปุ่มลัด (ข้อมูลเก็บในเครื่องเท่านั้น) -----
    public bool ToolsEnabled { get; set; } = true;
    /// <summary>ตารางปฏิทินเริ่มสัปดาห์วันจันทร์ (ไม่ติด = วันอาทิตย์)</summary>
    public bool CalMondayFirst { get; set; }
    public string Language { get; set; } = "auto";      // auto | th | en  (ภาษาของฟีเจอร์ใหม่ auto = ตาม Windows)
    public int PomoFocusMin { get; set; } = 25;
    public int PomoShortMin { get; set; } = 5;
    public int PomoLongMin { get; set; } = 15;
    public int PomoRounds { get; set; } = 4;            // โฟกัสกี่รอบก่อนพักยาว
    public bool PomoAutoNext { get; set; } = true;      // จบช่วงแล้วเริ่มช่วงถัดไปเลย
    public bool TimerSound { get; set; } = true;        // เสียงสั้น ๆ ตอนตัวจับเวลา/เตือนความจำถึงเวลา
    public bool TimerAlertInFullscreen { get; set; } = true;  // เต็มจออยู่ก็ยังเด้งป้ายเล็กตอนตัวจับเวลา/เตือนถึงเวลา
    public bool TimerInCollapsed { get; set; } = true;  // โชว์เวลาที่เหลือในแคปซูลตอนหุบ (ช่องขวา)
    public string WorldClocks { get; set; } = "tokyo,london,newyork";   // คีย์เมือง คั่นด้วย , ไม่เกิน 4

    // ----- คีย์ลัดทั่วระบบ (เว้นว่าง = ปิดคีย์นั้น) -----
    public bool HotkeysEnabled { get; set; } = true;
    public bool HotkeysPauseInFullscreen { get; set; } = true;   // เล่นเกมเต็มจออยู่ ถอนคีย์ลัดชั่วคราว เกมจะได้รับคีย์ตามปกติ
    public string HkToggle { get; set; } = "Ctrl+Alt+Space";    // เปิด/ปิด notch
    public string HkPomodoro { get; set; } = "Ctrl+Alt+P";      // เริ่ม/หยุด Pomodoro
    public string HkTabMods { get; set; } = "Ctrl+Alt";         // ใช้ร่วมกับเลข 1–9 เพื่อไปแท็บที่ 1–9

    public AppSettings() => EnsureNotifySeeds();

    /// <summary>ใส่แอปตั้งต้น (LINE, Discord เปิด / Gmail ปิด) ถ้ายังไม่มี ไม่ทับค่าที่ผู้ใช้เลือกไว้</summary>
    private void EnsureNotifySeeds()
    {
        foreach (var (key, name, on) in NotifyApps.Seeds)
        {
            if (!NotifyAppNames.ContainsKey(key)) NotifyAppNames[key] = name;
            if (!NotifyAppOn.ContainsKey(key)) NotifyAppOn[key] = on;
        }
    }

    // ----- HUD & popups -----
    public bool HudVolume { get; set; } = true;
    public bool HudBrightness { get; set; } = true;
    public bool HudCapsLock { get; set; } = true;
    public bool HudInputLang { get; set; } = true;
    public bool PopupBattery { get; set; } = true;
    public bool PopupWifi { get; set; } = true;
    public bool PopupBluetooth { get; set; } = true;
    public bool PopupDownload { get; set; } = true;   // ป้ายแจ้งตอนไฟล์ในโฟลเดอร์ ดาวน์โหลด โหลดเสร็จ (รู้แค่ชื่อกับขนาด)
    public bool PopupUsb { get; set; } = true;        // ป้ายแจ้งตอนเสียบ/ถอดไดรฟ์ USB

    // ----- ขั้นสูง -----
    public int HoverDelayMs { get; set; } = 70;        // 0 - 500   หน่วงก่อนเปิดตอนชี้
    public int CloseDelayMs { get; set; } = 260;       // 100 - 1500 หน่วงก่อนปิดตอนเมาส์ออก
    public bool InvertWheel { get; set; } = false;
    public bool RememberLastTab { get; set; } = false;
    public bool CollapsedProgress { get; set; } = true;
    public bool CollapsedClock { get; set; } = true;

    /// <summary>สเกลที่ใช้จริง (อัตโนมัติ = เลือกตามความละเอียดจอหลัก)</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double EffectiveScale
    {
        get
        {
            if (SizePercent >= 100) return SizePercent / 100.0;
            int w = 1920;
            try { w = System.Windows.Forms.Screen.PrimaryScreen?.Bounds.Width ?? 1920; } catch { }
            return w <= 1920 ? 1.0 : w <= 2560 ? 1.15 : 1.3;
        }
    }

    // ---------------------------------------------------------------

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchLite");

    private static readonly string FilePath = Path.Combine(DataDir, "settings.json");

    public static AppSettings Current { get; private set; } = Load();

    /// <summary>ถูกเรียกทุกครั้งที่บันทึกค่า (บน thread ที่เรียก Save)</summary>
    public static event Action? Changed;

    private static System.Windows.Threading.DispatcherTimer? _persistTimer;

    /// <summary>ใช้ค่าใหม่ทันที (แจ้ง Changed) แล้วค่อยเขียนไฟล์หลังหยุดแก้ ~0.3 วินาที</summary>
    public static void Save()
    {
        Current.Clamp();
        Changed?.Invoke();

        if (_persistTimer == null)
        {
            _persistTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _persistTimer.Tick += (_, _) => { _persistTimer.Stop(); Persist(); };
        }
        _persistTimer.Stop();
        _persistTimer.Start();
    }

    /// <summary>เขียนไฟล์ทันที (เรียกตอนปิดโปรแกรม)</summary>
    public static void Flush()
    {
        if (_persistTimer == null || !_persistTimer.IsEnabled) return;
        _persistTimer.Stop();
        Persist();
    }

    private static void Persist()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOpts));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }

    /// <summary>คืนค่าตั้งค่าทุกอย่างเป็นค่าเริ่มต้น (ไม่แตะที่พักไฟล์/แคชเนื้อเพลง)</summary>
    public static void ResetToDefaults()
    {
        Current = new AppSettings();
        Save();
    }

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (s != null) { s.Clamp(); return s; }
            }
        }
        catch { /* ไฟล์เสีย = ใช้ค่าเริ่มต้น */ }
        return new AppSettings();
    }

    private void Clamp()
    {
        if (SizePercent != 0) SizePercent = Math.Clamp(SizePercent, 100, 150);
        HoverDelayMs = Math.Clamp(HoverDelayMs, 0, 500);
        CloseDelayMs = Math.Clamp(CloseDelayMs, 100, 1500);
        LyricsEarlierSec = Math.Clamp(LyricsEarlierSec, 0, 3);
        ClipboardMax = Math.Clamp(ClipboardMax, 5, 200);
        GlassOpacity = Math.Clamp(GlassOpacity, 40, 95);
        NotchWidthPct = Math.Clamp(NotchWidthPct, 60, 130);
        NotchHeight = Math.Clamp(NotchHeight, 30, 48);
        NotchRadius = Math.Clamp(NotchRadius, 4, 24);
        MascotSleepMin = Math.Clamp(MascotSleepMin, 0, 120);
        if (!AppFonts.IsValid(FontKey)) FontKey = AppFonts.DefaultKey;
        if (Theme is not ("auto" or "dark" or "light" or "violet" or "mint" or "ember")) Theme = "dark";   // (ไม่แตะ ThemeManager ที่นี่ เพราะแปรงของมันต้องสร้างบน UI thread)
        if (!ColorMath.TryParseHex(AccentColor, out byte ar, out byte ag, out byte ab)) AccentColor = "#0A84FF";
        else AccentColor = ColorMath.ToHex(ar, ag, ab);
        NotifySeconds = Math.Clamp(NotifySeconds, 3, 10);
        NotifyAppOn ??= new();
        NotifyAppNames ??= new();
        EnsureNotifySeeds();
        if (AskModel != "sonnet" && AskModel != "opus" && AskModel != "haiku") AskModel = "sonnet";
        if (AskEffort != "low" && AskEffort != "medium" && AskEffort != "high") AskEffort = "medium";
        if (StatusRing != "auto" && StatusRing != "cat" && StatusRing != "off") StatusRing = "auto";   // ค่าเก่า (water/todo) ที่ไม่มีแล้ว

        if (Language != "auto" && Language != "th" && Language != "en") Language = "auto";
        PomoFocusMin = Math.Clamp(PomoFocusMin, 1, 180);
        PomoShortMin = Math.Clamp(PomoShortMin, 1, 60);
        PomoLongMin = Math.Clamp(PomoLongMin, 1, 120);
        PomoRounds = Math.Clamp(PomoRounds, 1, 12);
        WorldClocks = string.Join(",", WorldClockModel.Parse(WorldClocks).ConvertAll(c => c.Key));
        GameExes = GameList.Join(GameList.Parse(GameExes));
        if (!string.IsNullOrEmpty(HkToggle) && !HotkeySpec.TryParse(HkToggle, out _)) HkToggle = HotkeyService.DefaultToggle;
        if (!string.IsNullOrEmpty(HkPomodoro) && !HotkeySpec.TryParse(HkPomodoro, out _)) HkPomodoro = HotkeyService.DefaultPomodoro;
        HkTabMods ??= "";
        if (HkTabMods.Length > 0) HkTabMods = HotkeySpec.ModsText(HotkeySpec.ParseMods(HkTabMods));
    }
}

/// <summary>เปิดโปรแกรมพร้อม Windows (ลงทะเบียนที่ HKCU ...\Run ไม่ต้องใช้สิทธิ์ผู้ดูแล)</summary>
internal static class StartupRegistration
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "NotchLite";

    public static string? ExePath => Environment.ProcessPath;

    public static bool IsEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(KeyPath);
            return k?.GetValue(ValueName) is string s && s.Length > 0;
        }
        catch { return false; }
    }

    public static bool Set(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (on)
            {
                var path = ExePath;
                if (string.IsNullOrEmpty(path)) return false;
                k.SetValue(ValueName, "\"" + path + "\"");
            }
            else
            {
                k.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch { return false; }
    }
}
