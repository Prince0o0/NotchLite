using System.Windows;

namespace NotchLite;

/// <summary>
/// ข้อความที่เขียนไว้ใน MainWindow.xaml (ไทย) — ตั้งซ้ำตามภาษาที่เลือกตอนเริ่มและทุกครั้งที่เปลี่ยนการตั้งค่า
/// ตัวที่ข้อความเปลี่ยนตามสถานะ (ที่พักไฟล์ ประวัติ ถาม AI ฯลฯ) จะตั้งเฉพาะตอนเริ่ม แล้วโค้ดของมันเองเป็นคนอัปเดตต่อ
/// </summary>
public partial class MainWindow
{
    private void LocalizeStatic(bool initial)
    {
        TabMusic.ToolTip = Loc.T("เพลง", "Music");
        TabClip.ToolTip = Loc.T("คลิปบอร์ด", "Clipboard");
        TabToday.ToolTip = Loc.T("วันนี้", "Today");
        TabAsk.ToolTip = Loc.T("ถาม AI", "Ask AI");
        TabNote.ToolTip = Loc.T("โน้ต", "Notes");
        TabSys.ToolTip = Loc.T("ระบบ", "System");
        TabTools.ToolTip = Loc.T("เครื่องมือ", "Tools");
        TabCalc.ToolTip = Loc.T("คำนวณ", "Calc");
        TabCal.ToolTip = Loc.T("ปฏิทิน", "Calendar");
        TabGear.ToolTip = Loc.T("ตั้งค่า", "Settings");

        VolBtn.ToolTip = Loc.T("เสียง (ชี้เพื่อปรับ  กดเพื่อปิด/เปิดเสียง)", "Volume (hover to adjust, click to mute/unmute)");
        AskEmptyText.Text = Loc.T("พิมพ์คำถามด้านล่างแล้วกด Enter\nตอบเป็นภาษาไทย สั้นก่อน ถามต่อได้",
                                  "Type a question below and press Enter\nAnswers are short first; keep asking to go deeper");
        AskHint.Text = Loc.T("ถามอะไรก็ได้ แล้วกด Enter", "Ask anything, then press Enter");
        AskNewText.Text = Loc.T("แชตใหม่", "New chat");
        AskBigText.Text = Loc.T("หน้าต่างใหญ่", "Big window");
        NoteHint.Text = Loc.T("พิมพ์โน้ตตรงนี้ได้เลย บันทึกให้เองทันที", "Type your note here; it saves automatically");

        // ป้ายคงที่ (ไม่เปลี่ยนตามสถานะ) ตั้งซ้ำได้ทุกครั้งที่เปลี่ยนภาษา
        ShelfClearText.Text = Loc.T("ล้างทั้งหมด", "Clear all");
        ClipClearText.Text = Loc.T("ล้างทั้งหมด", "Clear all");
        AskHeadText.Text = Loc.T("ถาม AI", "Ask AI");
        AskCopyText.Text = Loc.T("คัดลอก", "Copy");
        NoteCopyText.Text = Loc.T("คัดลอก", "Copy");
        NoteClearText.Text = Loc.T("ล้าง", "Clear");

        if (!initial) return;
        CcBtn.ToolTip = Loc.T("เนื้อเพลง เปิด/ปิด", "Lyrics on/off");
        TitleText.Text = Loc.T("ยังไม่มีเพลงที่เล่นอยู่", "Nothing is playing");
        ShelfCountText.Text = Loc.T("ที่พักไฟล์", "File shelf");
        ShelfEmptyText.Text = Loc.T("ลากไฟล์ ข้อความ หรือลิงก์มาวางที่นี่", "Drop files, text or links here");
        ClipCountText.Text = Loc.T("ประวัติคลิปบอร์ด", "Clipboard history");
        ClipEmptyText.Text = Loc.T("ยังไม่มีอะไรในประวัติ ลองคัดลอกข้อความ รูป หรือไฟล์ดู", "Nothing here yet. Try copying some text, an image or a file.");
        NoteStatusText.Text = Loc.T("โน้ต", "Notes");
    }
}
