using System;
using System.IO;
using System.Text;

namespace NotchLite;

/// <summary>เก็บโน้ตช่องเดียวเป็นไฟล์ข้อความธรรมดาในเครื่อง (ไม่ส่งออกไปไหน ไม่บันทึกลง log) เขียนแบบไฟล์ชั่วคราวแล้วสลับทับกันไฟล์เสียตอนไฟดับ</summary>
internal sealed class NoteStore
{
    public const int MaxChars = 20000;

    public string FilePath { get; }

    public NoteStore(string dir) => FilePath = Path.Combine(dir, "note.txt");

    public string Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return "";
            string t = File.ReadAllText(FilePath, Encoding.UTF8).Replace("\r\n", "\n");
            return t.Length > MaxChars ? t[..MaxChars] : t;
        }
        catch { return ""; }
    }

    public bool Save(string text)
    {
        try
        {
            if (text.Length > MaxChars) text = text[..MaxChars];
            string dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            string tmp = FilePath + ".tmp";
            // บันทึกเป็น CRLF ให้เปิดใน Notepad รุ่นเก่าแล้วขึ้นบรรทัดถูก
            File.WriteAllText(tmp, text.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
            return true;
        }
        catch { return false; }
    }
}
