using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NotchLite;

// ตัวบอกว่ากล้อง/ไมค์กำลังถูกใช้: จุดสีข้าง notch ตอนย่อ (เขียว = กล้อง, ส้ม = ไมค์) ชี้ดูชื่อแอป
// + ป้ายสั้น ๆ ตอนแอปเริ่มใช้ + ข้อความเล็ก ๆ ที่แถบด้านบนตอน notch ขยาย
// อ่านจากทะเบียนความเป็นส่วนตัวของ Windows อย่างเดียว ไม่ได้แตะกล้อง/ไมค์เอง ไม่เก็บ/ไม่ส่งข้อมูลไปไหน
// ไม่ครอบคลุมการอัดหน้าจอ (ยังไม่มีวิธีที่ตรวจสอบได้ว่าอ่านได้จริง)
public partial class MainWindow
{
    private PrivacyService? _priv;
    private IReadOnlyList<PrivacyUse> _privActive = Array.Empty<PrivacyUse>();
    private bool _privShown;

    private static readonly Brush PrivCamBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)));
    private static readonly Brush PrivMicBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));

    private void StartPrivacy()
    {
        Pill.SizeChanged += (_, _) => PositionPrivacy();
        try
        {
            _priv = new PrivacyService(Dispatcher);
            _priv.Changed += OnPrivacyChanged;
            _priv.Started += OnPrivacyStarted;
        }
        catch { /* ตัวบอกไมค์/กล้องเสียก็ไม่ควรทำให้ notch ล่ม */ }
        UpdatePrivacyUi();
    }

    private void DisposePrivacy()
    {
        try { _priv?.Dispose(); } catch { }
    }

    /// <summary>ข้อความสรุปว่าตอนนี้โปรแกรมเห็นกล้อง/ไมค์อะไรบ้าง (ปุ่ม "ตรวจสอบ" ในตั้งค่า) เรียกจากเธรดเบื้องหลังได้</summary>
    internal string PrivacyDiagnose(bool detail = false) => _priv?.Diagnose(detail) ?? Loc.T("ตัวบอกไมค์/กล้องยังไม่ทำงาน", "Mic/camera indicator is not running");

    private void OnPrivacyChanged(IReadOnlyList<PrivacyUse> active)
    {
        _privActive = active;
        UpdatePrivacyUi();
    }

    private void OnPrivacyStarted(PrivacyUse u)
    {
        if (!S.PrivacyEnabled || !S.PrivacyBanner) return;
        bool cam = u.Kind == PrivacyKind.Camera;
        // AlwaysShowText: ป้ายนี้บอกชื่อแอปที่ใช้กล้อง/ไมค์ ไม่ใช่เนื้อหาข้อความ จึงโชว์แม้เปิดโหมดซ่อนข้อความแจ้งเตือน
        ShowNotify(new NotifyMessage(cam ? "cam" : "mic", PrivacyModel.Label(u.Kind), u.Name,
            cam ? Loc.T("กำลังใช้กล้อง", "Camera in use") : Loc.T("กำลังใช้ไมค์", "Microphone in use"), null, AlwaysShowText: true));
    }

    private static string PrivNames(IEnumerable<PrivacyUse> uses) => PrivacyModel.Names(uses);

    /// <summary>อัปเดตจุด + ข้อความตามสถานะล่าสุด (เรียกตอนมีการเปลี่ยน, เปิด/ปิดฟีเจอร์, ขยาย/ย่อ)</summary>
    private void UpdatePrivacyUi(int showDelayMs = 0)
    {
        var active = S.PrivacyEnabled ? _privActive : (IReadOnlyList<PrivacyUse>)Array.Empty<PrivacyUse>();
        var cams = active.Where(u => u.Kind == PrivacyKind.Camera).ToList();
        var mics = active.Where(u => u.Kind == PrivacyKind.Mic).ToList();
        bool cam = cams.Count > 0, mic = mics.Count > 0;

        PrivCamHit.Visibility = cam ? Visibility.Visible : Visibility.Collapsed;
        PrivMicHit.Visibility = mic ? Visibility.Visible : Visibility.Collapsed;
        PrivCamHit.ToolTip = cam ? Loc.T("กล้อง: ", "Camera: ") + PrivNames(cams) : null;
        PrivMicHit.ToolTip = mic ? Loc.T("ไมค์: ", "Mic: ") + PrivNames(mics) : null;
        PositionPrivacy();

        // ข้อความตอนขยาย (แทนที่วันที่ตรงกลางหัว)
        if (cam || mic)
        {
            string label = cam && mic ? Loc.T("กล้อง+ไมค์", "Camera + mic") : cam ? Loc.T("กล้อง", "Camera") : Loc.T("ไมค์", "Mic");
            PrivacyExpandedText.Inlines.Clear();
            PrivacyExpandedText.Inlines.Add(new Run("● ") { Foreground = cam ? PrivCamBrush : PrivMicBrush });
            PrivacyExpandedText.Inlines.Add(new Run(label + " · " + PrivacyModel.NamesShort(active)));
            PrivacyExpandedText.Visibility = Visibility.Visible;
            HdrDate.Visibility = Visibility.Collapsed;   // ข้อความนี้มาแทนวันที่ จะได้ไม่เบียดกัน
        }
        else
        {
            PrivacyExpandedText.Inlines.Clear();
            PrivacyExpandedText.Visibility = Visibility.Collapsed;
            HdrDate.Visibility = Visibility.Visible;
        }

        // จุดข้าง notch: โชว์เฉพาะตอนย่ออยู่ (ตอนขยายมีข้อความบอกแทน)
        bool want = (cam || mic) && !_expanded;
        if (want)
        {
            PrivacyHost.Visibility = Visibility.Visible;
            if (!_privShown)
            {
                // เคลียร์แอนิเมชันเก่าแล้วตั้งโปร่งใสไว้ก่อน ไม่งั้นช่วงรอ (BeginTime) จะวาบขึ้นมาเต็มแล้วค่อยหาย
                PrivacyHost.BeginAnimation(OpacityProperty, null);
                PrivacyHost.Opacity = 0;
                PrivacyHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
                {
                    BeginTime = TimeSpan.FromMilliseconds(showDelayMs),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
            }
        }
        else if (_privShown)
        {
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
            a.Completed += (_, _) => { if (!_privShown) PrivacyHost.Visibility = Visibility.Collapsed; };
            PrivacyHost.BeginAnimation(OpacityProperty, a);
        }
        else
        {
            PrivacyHost.Visibility = Visibility.Collapsed;
        }
        _privShown = want;
    }

    /// <summary>วางจุดไว้ข้างขวาของ notch (ตามความกว้างปัจจุบันที่กำลังขยับอยู่)</summary>
    private void PositionPrivacy()
    {
        double dotsW = (PrivCamHit.Visibility == Visibility.Visible ? 16 : 0) + (PrivMicHit.Visibility == Visibility.Visible ? 16 : 0);
        double w = Pill.ActualWidth > 0 ? Pill.ActualWidth : _collapsedW;
        PrivacyShift.X = w / 2 + 4 + dotsW / 2;
        PrivacyHost.Margin = new Thickness(0, TopGap, 0, 0);
    }
}
