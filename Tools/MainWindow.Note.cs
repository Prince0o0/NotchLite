using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace NotchLite;

// หน้าโน้ต: ช่องเดียว พิมพ์แล้วบันทึกให้เอง เก็บเป็นไฟล์ note.txt ในเครื่องเท่านั้น
// เนื้อหาโน้ตเป็นเรื่องส่วนตัว: ไม่เขียนลง log ไม่ส่งให้ AI ไม่ส่งออกไปไหน
public partial class MainWindow
{
    private NoteStore? _noteStore;
    private DispatcherTimer? _noteSaveTimer;
    private DispatcherTimer? _noteClearTimer;
    private DispatcherTimer? _noteCopyTimer;
    private bool _noteDirty;
    private bool _noteSuppress;
    private bool _noteClearArmed;
    private string _noteStatus = Loc.T("บันทึกแล้ว", "Saved");

    private void StartNote()
    {
        try { _noteStore = new NoteStore(AppSettings.DataDir); }
        catch { _noteStore = null; }

        NoteText.MaxLength = NoteStore.MaxChars;
        _noteSuppress = true;
        try { NoteText.Text = _noteStore?.Load() ?? ""; }
        catch { NoteText.Text = ""; }
        _noteSuppress = false;
        NoteText.CaretIndex = NoteText.Text.Length;
        UpdateNoteUi();
    }

    private void DisposeNote()
    {
        NoteFlush();
        _noteSaveTimer?.Stop();
        _noteClearTimer?.Stop();
        _noteCopyTimer?.Stop();
    }

    private void UpdateNoteUi()
    {
        bool has = NoteText.Text.Length > 0;
        NoteHint.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        NoteCopyText.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        NoteClearText.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        NoteStatusText.Text = Loc.T("โน้ต · ", "Note · ") + _noteStatus;
    }

    // ---------- บันทึก ----------
    private void NoteText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_noteSuppress) return;
        _noteDirty = true;
        _noteStatus = Loc.T("กำลังบันทึก…", "Saving…");
        UpdateNoteUi();

        _noteSaveTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _noteSaveTimer.Tick -= NoteSaveTick;
        _noteSaveTimer.Tick += NoteSaveTick;
        _noteSaveTimer.Stop();
        _noteSaveTimer.Start();
    }

    private void NoteSaveTick(object? s, EventArgs e) => NoteFlush();

    /// <summary>บันทึกทันทีถ้ามีที่ยังไม่ได้บันทึก (เรียกตอนเลิกพิมพ์ / notch หุบ / ปิดโปรแกรม)</summary>
    private void NoteFlush()
    {
        _noteSaveTimer?.Stop();
        if (!_noteDirty) return;
        _noteDirty = false;
        bool ok = false;
        try { ok = _noteStore?.Save(NoteText.Text) ?? false; }
        catch { ok = false; }
        _noteStatus = ok ? Loc.T("บันทึกแล้ว", "Saved") : Loc.T("บันทึกไม่ได้", "Couldn't save");
        if (!ok) _noteDirty = true;   // ลองใหม่รอบหน้า
        UpdateNoteUi();
    }

    // ---------- พิมพ์ ----------
    private void NoteArea_MouseDown(object sender, MouseButtonEventArgs e)
    {
        BeginTyping(NoteText);
        NoteText.CaretIndex = NoteText.Text.Length;
        e.Handled = true;
    }

    private void NoteText_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        BeginTyping(NoteText);   // ไม่ Handled ปล่อยให้คลิกวางเคอร์เซอร์ตามปกติ
    }

    private void NoteText_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            EndTyping(restoreFocus: true);
        }
    }

    // ---------- คัดลอก / ล้าง ----------
    private void NoteCopy_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        string text = NoteText.Text;
        if (text.Length == 0) return;
        try { System.Windows.Clipboard.SetDataObject(text, true); }
        catch { return; }

        NoteCopyText.Text = Loc.T("คัดลอกแล้ว", "Copied");
        _noteCopyTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
        _noteCopyTimer.Tick -= NoteCopyReset;
        _noteCopyTimer.Tick += NoteCopyReset;
        _noteCopyTimer.Stop();
        _noteCopyTimer.Start();
    }

    private void NoteCopyReset(object? s, EventArgs e)
    {
        _noteCopyTimer?.Stop();
        NoteCopyText.Text = Loc.T("คัดลอก", "Copy");
    }

    private void NoteClear_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (NoteText.Text.Length == 0) return;
        if (!_noteClearArmed)
        {
            _noteClearArmed = true;
            NoteClearText.Text = Loc.T("กดอีกครั้งเพื่อล้าง", "Click again to clear");
            NoteClearText.Opacity = 1;
            _noteClearTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _noteClearTimer.Tick -= NoteClearDisarm;
            _noteClearTimer.Tick += NoteClearDisarm;
            _noteClearTimer.Stop();
            _noteClearTimer.Start();
            return;
        }
        DisarmNoteClear();
        NoteText.Clear();   // TextChanged จะบันทึกโน้ตว่างให้เอง
        NoteFlush();
    }

    private void NoteClearDisarm(object? s, EventArgs e) => DisarmNoteClear();

    private void DisarmNoteClear()
    {
        _noteClearTimer?.Stop();
        _noteClearArmed = false;
        NoteClearText.Text = Loc.T("ล้าง", "Clear");
        NoteClearText.Opacity = 0.55;
    }

    /// <summary>ลูกกลิ้งบนหน้าโน้ต: เลื่อนข้อความก่อนถ้ายาวเกินช่อง คืน true ถ้าเลื่อนไปแล้ว</summary>
    private bool NoteWheel(int delta)
    {
        double max = NoteText.ExtentHeight - NoteText.ViewportHeight;
        if (max <= 1) return false;
        double off = NoteText.VerticalOffset;
        bool up = delta > 0;
        if (!((up && off > 0) || (!up && off < max))) return false;
        NoteText.ScrollToVerticalOffset(Math.Clamp(off - delta / 2.5, 0, max));
        return true;
    }
}
