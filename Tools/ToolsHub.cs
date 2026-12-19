using System;
using System.Collections.Generic;
using System.Windows.Threading;

namespace NotchLite;

internal enum ToolAlertKind { Focus, Countdown, Reminder }

/// <summary>เหตุการณ์ที่ต้องเด้งบอกผู้ใช้: ตัวจับเวลาครบ / เตือนความจำถึงเวลา</summary>
internal sealed record ToolAlert(ToolAlertKind Kind, string Title, string Body, string? ReminderId = null, bool Late = false);

/// <summary>
/// ตัวคุมเครื่องมือเวลาทั้งหมด (ไม่มีหน้าตา): Pomodoro, นับถอยหลัง, นาฬิกาจับเวลา, เตือนความจำ, to-do, ปุ่มลัด
/// ใช้ตัวจับเวลาตัวเดียวแบบปรับความถี่เอง: 1 วินาทีเมื่อมีอะไรกำลังนับ/เตือนใกล้ถึง, 15 วินาทีเมื่อมีเตือนรออยู่ไกล ๆ, ไม่มีอะไรเลย = หยุดพักไม่กินเครื่อง
/// ข้อมูลอยู่ในเครื่องนี้เท่านั้น ข้อความที่ผู้ใช้พิมพ์ไม่ถูกเขียนลง log
/// </summary>
internal sealed class ToolsHub : IDisposable
{
    private static AppSettings S => AppSettings.Current;

    public PomodoroEngine Pomo { get; } = new();
    public CountdownTimer Countdown { get; } = new();
    public StopwatchModel Stopwatch { get; } = new();
    public ReminderStore? Reminders { get; }
    public TodoStore? Todos { get; }
    public LauncherStore? Launcher { get; }

    /// <summary>เกิดบน UI thread</summary>
    public event Action<ToolAlert>? Alert;
    /// <summary>ยิงทุกครั้งที่ตัวจับเวลาเดิน หรือสถานะเปลี่ยน (ให้หน้าจอ/ป้ายในแคปซูลอัปเดตตัวเลข)</summary>
    public event Action? Ticked;

    private readonly DispatcherTimer _timer;

    /// <summary>เตือนล่าสุดที่เด้งไปแล้ว (ให้กดเลื่อน 5 นาที/ปิดได้ภายใน 30 นาที)</summary>
    public ReminderFired? LastFired { get; private set; }
    public DateTime LastFiredAt { get; private set; }

    public ToolsHub(Dispatcher d, string dataDir)
    {
        try { Reminders = new ReminderStore(dataDir); } catch { }
        try { Todos = new TodoStore(dataDir); } catch { }
        try { Launcher = new LauncherStore(dataDir); } catch { }
        _timer = new DispatcherTimer(DispatcherPriority.Background, d);
        _timer.Tick += (_, _) => OnTick();
        Reconfigure();
    }

    /// <summary>อ่านค่าตั้งใหม่ (ความยาวช่วง Pomodoro ฯลฯ) ช่วงที่กำลังนับอยู่จะไม่ถูกแตะ</summary>
    public void Reconfigure()
    {
        Pomo.Configure(S.PomoFocusMin, S.PomoShortMin, S.PomoLongMin, S.PomoRounds, S.PomoAutoNext);
        Reschedule();
        Ticked?.Invoke();
    }

    /// <summary>มีอะไรกำลังนับอยู่ไหม (ใช้ตัดสินว่าต้องเดินตัวจับเวลา / โชว์ป้ายในแคปซูล)</summary>
    public bool AnythingRunning => Pomo.Running || Countdown.Running || Stopwatch.Running;

    /// <summary>เรียกทุกครั้งหลังเปลี่ยนสถานะ (กดเริ่ม/หยุด เพิ่มเตือน ฯลฯ) เพื่อคำนวณความถี่ตัวจับเวลาใหม่</summary>
    public void Reschedule()
    {
        if (!S.ToolsEnabled) { _timer.Stop(); return; }   // ปิดเครื่องมือ = ไม่เดินตัวจับเวลาเลย
        TimeSpan? iv = null;
        if (AnythingRunning) iv = TimeSpan.FromSeconds(1);
        else if (Reminders != null && Reminders.NextDue() is DateTime due)
        {
            var left = due - DateTime.Now;
            iv = left <= TimeSpan.FromSeconds(90) ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(15);
        }

        if (iv == null) { _timer.Stop(); return; }
        if (_timer.Interval != iv.Value) _timer.Interval = iv.Value;
        if (!_timer.IsEnabled) _timer.Start();
    }

    /// <summary>บอกว่ามีการเปลี่ยนแปลงจากหน้าจอ: คำนวณตัวจับเวลาใหม่ + ให้ทุกอย่างที่แสดงตัวเลขอัปเดต</summary>
    public void Touch()
    {
        Reschedule();
        Ticked?.Invoke();
    }

    private void OnTick()
    {
        try
        {
            var now = DateTime.UtcNow;

            var done = Pomo.Tick(now);
            if (done != null)
            {
                bool wasFocus = done == FocusPhase.Focus;
                string title = wasFocus
                    ? Loc.T("โฟกัสครบแล้ว", "Focus done")
                    : Loc.T("พักครบแล้ว", "Break over");
                string next = Pomo.Phase switch
                {
                    FocusPhase.ShortBreak => Loc.F("พักสั้น {0} นาที", "Short break · {0} min", Pomo.ShortMin),
                    FocusPhase.LongBreak => Loc.F("พักยาว {0} นาที", "Long break · {0} min", Pomo.LongMin),
                    _ => Loc.F("กลับมาโฟกัส {0} นาที", "Back to focus · {0} min", Pomo.FocusMin),
                };
                string body = Pomo.Running ? next : next + Loc.T(" · กดเริ่มเมื่อพร้อม", " · press start when ready");
                Raise(new ToolAlert(ToolAlertKind.Focus, title, body));
            }

            if (Countdown.Tick(now))
                Raise(new ToolAlert(ToolAlertKind.Countdown, Loc.T("จับเวลาครบ", "Timer done"), TimeFmt.Short(Countdown.Total, Loc.IsThai)));

            if (Reminders != null)
            {
                foreach (var f in Reminders.TakeDue(DateTime.Now))
                {
                    LastFired = f;
                    LastFiredAt = DateTime.Now;
                    string body = f.Text.Length > 0 ? f.Text : Loc.T("ถึงเวลาแล้ว", "It's time");
                    if (f.Late) body += "  ·  " + f.Due.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                    Raise(new ToolAlert(ToolAlertKind.Reminder, Loc.T("เตือนความจำ", "Reminder"), body, f.Id, f.Late));
                }
            }
        }
        catch { /* ตัวจับเวลาพลาดครั้งเดียวไม่ควรทำให้ notch ล่ม */ }

        Reschedule();
        Ticked?.Invoke();
    }

    private void Raise(ToolAlert a)
    {
        try { Alert?.Invoke(a); } catch { }
    }

    /// <summary>เลื่อนเตือนล่าสุดไปอีกกี่นาที (ค่าเริ่มต้น 5) คืน false ถ้าไม่มีให้เลื่อนหรือเลยกำหนดไปนานแล้ว</summary>
    public bool SnoozeLast(int minutes = 5)
    {
        if (LastFired == null || Reminders == null) return false;
        if (DateTime.Now - LastFiredAt > TimeSpan.FromMinutes(30)) return false;
        var f = LastFired;
        // เตือนที่ซ้ำ (ทุกวัน/วันธรรมดา) ถูกเลื่อนไปรอบหน้าไว้แล้ว เลื่อน 5 นาทีเป็นเตือนครั้งเดียวเพิ่มอีกอัน
        var it = Reminders.Add(DateTime.Now.AddMinutes(Math.Clamp(minutes, 1, 60)), f.Text, "none");
        if (it == null) return false;
        LastFired = null;
        Touch();
        return true;
    }

    public void DismissLast()
    {
        LastFired = null;
        Ticked?.Invoke();
    }

    public void Dispose()
    {
        _timer.Stop();
    }
}
