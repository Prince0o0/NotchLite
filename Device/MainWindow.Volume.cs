using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NotchLite;

// แถบปรับเสียงทั้งเครื่องในหน้าเพลง: ชี้ที่ลำโพง -> แถบเลื่อนโผล่มาแทนปุ่มควบคุม (ลากหรือหมุนลูกกลิ้งปรับ, กดลำโพงบนแถบ = ปิด/เปิดเสียง)
public partial class MainWindow
{
    private bool _volOpen;                  // แถบเสียงโผล่อยู่
    private bool _volDrag;                  // กำลังลากแถบ
    private float _volLevel;                // 0..1
    private bool _volMuted;
    private DispatcherTimer? _volTimer;     // หน่วงก่อนโผล่ / หน่วงก่อนหุบ
    private bool _volTimerOpens;

    private void VolTimerStart(bool opens, int ms)
    {
        _volTimerOpens = opens;
        if (_volTimer == null)
        {
            _volTimer = new DispatcherTimer(DispatcherPriority.Input);
            _volTimer.Tick += (_, _) =>
            {
                _volTimer!.Stop();
                if (_volTimerOpens) OpenVolPanel(); else if (!_volDrag) CloseVolPanel(immediate: false);
            };
        }
        _volTimer.Stop();
        _volTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _volTimer.Start();
    }

    private void VolBtn_MouseEnter(object sender, MouseEventArgs e) { if (!_volOpen) VolTimerStart(opens: true, 120); }
    private void VolBtn_MouseLeave(object sender, MouseEventArgs e) { if (!_volOpen) _volTimer?.Stop(); }
    private void VolPanel_MouseEnter(object sender, MouseEventArgs e) { if (_volOpen) _volTimer?.Stop(); }
    private void VolPanel_MouseLeave(object sender, MouseEventArgs e) { if (_volOpen && !_volDrag) VolTimerStart(opens: false, 450); }

    private void OpenVolPanel()
    {
        if (_volOpen || !_expanded && !_previewExpanded) return;
        var v = CoreAudio.Read();
        if (v == null) return;   // อ่านอุปกรณ์เสียงไม่ได้ = ใช้ปุ่มลำโพงปิด/เปิดเสียงอย่างเดียว

        _volOpen = true;
        _volLevel = v.Value.Level;
        _volMuted = v.Value.Mute;
        VolPanel.Visibility = Visibility.Visible;
        UpdateVolUi();

        var dur = TimeSpan.FromMilliseconds(140 * Spd);
        VolPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur));
        FadeControls(0, dur);
    }

    /// <summary>หุบแถบเสียง แล้วเอาปุ่มควบคุม (เนื้อเพลง/เล่น/ถัดไป/ลำโพง) กลับมา</summary>
    private void CloseVolPanel(bool immediate)
    {
        _volTimer?.Stop();
        _volDrag = false;
        if (VolTrackHost.IsMouseCaptured) VolTrackHost.ReleaseMouseCapture();
        if (!_volOpen && VolPanel.Visibility != Visibility.Visible) return;
        _volOpen = false;

        if (immediate)
        {
            VolPanel.BeginAnimation(OpacityProperty, null);
            VolPanel.Opacity = 0;
            VolPanel.Visibility = Visibility.Collapsed;
            FadeControls(1, TimeSpan.Zero);
            return;
        }

        var dur = TimeSpan.FromMilliseconds(140 * Spd);
        var fade = new DoubleAnimation(0, dur);
        fade.Completed += (_, _) => { if (!_volOpen) VolPanel.Visibility = Visibility.Collapsed; };
        VolPanel.BeginAnimation(OpacityProperty, fade);
        FadeControls(1, dur);
    }

    private void FadeControls(double to, TimeSpan dur)
    {
        foreach (var el in new UIElement[] { CcBtn, Transport, VolBtn })
        {
            if (dur == TimeSpan.Zero) { el.BeginAnimation(OpacityProperty, null); el.Opacity = to; }
            else el.BeginAnimation(OpacityProperty, new DoubleAnimation(to, dur));
        }
    }

    // ---------- แถบเลื่อน ----------
    private void VolTrack_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _volDrag = true;
        VolTrackHost.CaptureMouse();
        SetVolFromMouse(e);
    }

    private void VolTrack_Move(object sender, MouseEventArgs e)
    {
        if (_volDrag) SetVolFromMouse(e);
    }

    private void VolTrack_Up(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_volDrag) return;
        SetVolFromMouse(e);
        _volDrag = false;
        VolTrackHost.ReleaseMouseCapture();
        if (!VolPanel.IsMouseOver) VolTimerStart(opens: false, 450);
    }

    private void SetVolFromMouse(MouseEventArgs e)
    {
        double w = VolTrackHost.ActualWidth - 12;   // ลูกบิดกว้าง 12 เลยเดินได้ (กว้าง - 12)
        if (w <= 1) return;
        double x = e.GetPosition(VolTrackHost).X - 6;
        ApplyVol((float)Math.Clamp(x / w, 0, 1));
    }

    private void VolWheel(int delta) => ApplyVol((float)Math.Clamp(_volLevel + Math.Sign(delta) * 0.02, 0, 1));

    private void ApplyVol(float level)
    {
        _volLevel = level;
        // ลากให้เสียงดังขึ้นตอนปิดเสียงอยู่ = เปิดเสียงให้ (เหมือนตัวปรับเสียงของ Windows)
        bool unmute = _volMuted && level > 0;
        if (unmute) _volMuted = false;
        CoreAudio.Write(level, unmute ? false : null);
        UpdateVolUi();
    }

    private void VolMuteBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var v = CoreAudio.Read();
        _volMuted = !(v?.Mute ?? _volMuted);
        CoreAudio.Write(null, _volMuted);
        UpdateVolUi();
    }

    private void VolTrack_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateVolUi();

    private void UpdateVolUi()
    {
        double w = Math.Max(0, VolTrackHost.ActualWidth - 12);
        double x = _volMuted ? 0 : _volLevel * w;
        VolThumb.Margin = new Thickness(x, 0, 0, 0);
        VolFill.Width = x + 6;
        VolFill.Opacity = _volMuted ? 0.35 : 1;
        VolThumb.Opacity = _volMuted ? 0.55 : 1;
        VolPct.Text = _volMuted ? Loc.T("ปิด", "Muted") : Math.Round(_volLevel * 100).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
        bool silent = _volMuted || _volLevel <= 0.001f;
        VolWaves.Visibility = silent ? Visibility.Collapsed : Visibility.Visible;
        VolX.Visibility = silent ? Visibility.Visible : Visibility.Collapsed;
    }
}
