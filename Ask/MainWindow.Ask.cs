using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NotchLite;

// ถาม AI: แท็บใน notch (พิมพ์คำถามแล้วกด Enter) + หน้าต่างใหญ่ ใช้ Claude Code ในเครื่อง
// ส่งข้อความไปเฉพาะตอนผู้ใช้กด Enter / ปุ่มส่งเอง ไม่ส่งคลิปบอร์ดหรือ OCR อัตโนมัติ
public partial class MainWindow
{
    private AskChat? _ask;
    private AskWindow? _askWin;
    private DispatcherTimer? _askCopyTimer;

    private static readonly Brush AskErrorBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80)));
    private static readonly Brush AskTextBrush = Frozen(new SolidColorBrush(Colors.White));

    private void StartAsk()
    {
        try
        {
            _ask = new AskChat(Dispatcher);
            _ask.Changed += RenderAsk;
            _ask.TurnFinished += OnAskFinished;
        }
        catch { /* ถาม AI เสียก็ไม่ควรทำให้ notch ล่ม */ }

        // กดปุ่มส่ง/หยุดไม่ต้องดึงโฟกัสมาที่ notch
        AskSendBtn.MouseLeftButtonDown += (_, e) => e.Handled = true;
        HookTyping();
        RenderAsk();
    }

    private void DisposeAsk()
    {
        try { _ask?.Cancel(); } catch { }
        try { _askWin?.Close(); } catch { }
    }

    private static string AskModelLabel(string m) => m switch
    {
        "opus" => "Opus",
        "haiku" => "Haiku",
        _ => "Sonnet",
    };

    /// <summary>กดชื่อ AI ที่หัวหน้า: สลับไปเจ้าถัดไป (Claude Code ในเครื่อง → เจ้าที่เพิ่มไว้ทีละเจ้า → วนกลับ)</summary>
    private void AskHead_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_ask?.Busy == true) return;
        var ids = new System.Collections.Generic.List<string> { "" };
        ids.AddRange(AiProviders.Store.Providers.Select(p => p.Id));
        if (ids.Count < 2) return;
        string cur = AiProviders.Active()?.Id ?? "";
        int i = ids.IndexOf(cur);
        S.AiActive = ids[(i + 1) % ids.Count];
        AppSettings.Save();
        RenderAsk();
    }

    // ---------- วาดหน้า ----------
    private void RenderAsk()
    {
        var chat = _ask;
        bool has = chat != null && chat.Turns.Count > 0;
        bool busy = chat?.Busy ?? false;

        var prov = AiProviders.Active();
        AskHeadText.Text = Loc.T("ถาม AI · ", "Ask AI · ") + (prov != null ? prov.Name + " · " + prov.Model : "Claude " + AskModelLabel(S.AskModel));
        bool many = AiProviders.Store.Providers.Count > 0;
        AskHeadText.Cursor = many ? Cursors.Hand : Cursors.Arrow;
        AskHeadText.ToolTip = many ? Loc.T("กดเพื่อสลับ AI เจ้าอื่น (เพิ่ม/แก้ที่ตั้งค่า > ถาม AI)", "Click to switch to another AI (add/edit in Settings > Ask AI)") : null;
        AskEmptyText.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        AskScroll.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        AskCopyText.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        AskNewText.Visibility = has ? Visibility.Visible : Visibility.Collapsed;

        AskSendIcon.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        AskStopIcon.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        AskSendBtn.ToolTip = busy ? Loc.T("หยุด", "Stop") : Loc.T("ส่ง (Enter)", "Send (Enter)");

        if (!has || chat == null) return;

        var t = chat.Turns[^1];
        bool newTurn = AskQuestionText.Text != t.Question;
        AskQuestionText.Text = t.Question;

        string ans;
        Brush brush = AskTextBrush;
        if (t.Error != null) { ans = t.Error; brush = AskErrorBrush; }
        else
        {
            ans = t.AnswerText;
            if (t.Cancelled) ans = ans.Length > 0 ? ans + Loc.T("\n(หยุดแล้ว)", "\n(stopped)") : Loc.T("(หยุดแล้ว)", "(stopped)");
            else if (ans.Length == 0 && busy) ans = chat.Status.Length > 0 ? chat.Status : Loc.T("กำลังคิด…", "Thinking…");
        }
        AskAnswerText.Foreground = brush;
        AskAnswerText.Opacity = t.Answer.Length == 0 && t.Error == null && busy ? 0.55 : 1;
        AskAnswerText.Text = ans;
        if (newTurn) AskScroll.ScrollToTop();
    }

    private void OnAskFinished(AskTurn t)
    {
        // ตอบเสร็จตอน notch ย่ออยู่ และไม่ได้เปิดหน้าต่างใหญ่ดูอยู่: เด้งป้ายสั้น ๆ ให้รู้
        if (!S.AskEnabled) return;
        if (_expanded || _previewExpanded) return;
        if (_askWin != null && _askWin.IsActive) return;

        string first = (AskService.Plain(t.Answer.ToString()).Split('\n')
            .Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0)) ?? "";
        if (first.Length > 120) first = first[..120] + "…";
        ShowNotify(new NotifyMessage("ai", AiProviders.Active()?.Name ?? "Claude", Loc.T("ตอบแล้ว", "Answered"), first, null));
    }

    // ---------- พิมพ์ในช่องถาม ----------
    // กลไกรับ/คืนโฟกัสอยู่ใน MainWindow.Typing.cs (ใช้ร่วมกับช่องโน้ต)
    private void AskInput_MouseDown(object sender, MouseButtonEventArgs e)
    {
        BeginTyping(AskBox);
        e.Handled = true;
    }

    private void AskBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        BeginTyping(AskBox);   // ไม่ Handled ปล่อยให้คลิกวางเคอร์เซอร์ตามปกติ
    }

    private void AskBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            AskSubmit();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            EndTyping(restoreFocus: true);
        }
    }

    private void AskBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        AskHint.Visibility = AskBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AskSubmit()
    {
        if (_ask == null) return;
        string q = AskBox.Text.Trim();
        if (q.Length == 0 || _ask.Busy) return;
        if (_ask.Ask(q)) AskBox.Clear();
    }

    private void AskSend_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_ask == null) return;
        if (_ask.Busy) _ask.Cancel();
        else AskSubmit();
    }

    // ---------- ปุ่มหัวหน้า ----------
    private void AskCopy_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        string text = _ask?.LastAnswer() ?? "";
        if (text.Length == 0) return;
        try { System.Windows.Clipboard.SetDataObject(text, true); }
        catch { return; }

        AskCopyText.Text = Loc.T("คัดลอกแล้ว", "Copied");
        _askCopyTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
        _askCopyTimer.Tick -= AskCopyReset;
        _askCopyTimer.Tick += AskCopyReset;
        _askCopyTimer.Stop();
        _askCopyTimer.Start();
    }

    private void AskCopyReset(object? s, EventArgs e)
    {
        _askCopyTimer?.Stop();
        AskCopyText.Text = Loc.T("คัดลอก", "Copy");
    }

    private void AskNew_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _ask?.NewChat();
    }

    private void AskBig_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_ask == null) return;
        EndTyping(restoreFocus: false);

        if (_askWin == null || !_askWin.IsLoaded)
        {
            _askWin = new AskWindow(_ask);
            _askWin.Closed += (_, _) => _askWin = null;
            _askWin.Show();
        }
        else
        {
            if (_askWin.WindowState == WindowState.Minimized) _askWin.WindowState = WindowState.Normal;
            _askWin.Activate();
        }
    }
}
