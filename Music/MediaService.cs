using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace NotchLite;

/// <summary>
/// อ่านข้อมูลเพลงจาก Windows media session (ตัวเดียวกับที่ใช้แสดงในแผงเสียงของ Windows)
/// ใช้ได้กับ YouTube Music ใน Chrome/Edge, Spotify และเครื่องเล่นทั่วไป
/// </summary>
public sealed class MediaService
{
    private readonly Dispatcher _ui;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    private TimeSpan _basePosition;
    private TimeSpan _start;
    private DateTimeOffset _baseTime = DateTimeOffset.UtcNow;

    /// <summary>ถูกเรียกบน UI thread เมื่อข้อมูลเพลงหรือสถานะเปลี่ยน</summary>
    public event Action? Changed;

    public bool HasSession { get; private set; }
    public bool IsPlaying { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Album { get; private set; } = "";
    public BitmapImage? Thumbnail { get; private set; }
    public TimeSpan Duration { get; private set; }

    public TimeSpan Position
    {
        get
        {
            if (!IsPlaying) return _basePosition;
            var p = _basePosition + (DateTimeOffset.UtcNow - _baseTime);
            if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
            return p < TimeSpan.Zero ? TimeSpan.Zero : p;
        }
    }

    public MediaService(Dispatcher ui) => _ui = ui;

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += (_, _) => _ = RefreshSessionAsync();
            _manager.CurrentSessionChanged += (_, _) => _ = RefreshSessionAsync();
            await RefreshSessionAsync();
        }
        catch
        {
            // ถ้า Windows ไม่ให้เข้าถึง ก็แค่ไม่แสดงเพลง
        }
    }

    /// <summary>เลือก session ที่กำลังเล่นอยู่ (ถ้าไม่มีก็ใช้ตัวปัจจุบัน) แล้วอ่านข้อมูลใหม่ถ้าเปลี่ยนตัว</summary>
    public async Task RefreshSessionAsync()
    {
        if (_manager == null) return;
        await _gate.WaitAsync();
        try
        {
            var picked = PickSession();
            if (picked?.SourceAppUserModelId != _session?.SourceAppUserModelId)
            {
                Detach();
                _session = picked;
                Attach();
                await ReadPropertiesAsync();
            }
            ReadPlayback();
            NotifyChanged();
        }
        catch { }
        finally { _gate.Release(); }
    }

    private GlobalSystemMediaTransportControlsSession? PickSession()
    {
        try
        {
            foreach (var s in _manager!.GetSessions())
            {
                if (s.GetPlaybackInfo().PlaybackStatus ==
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    return s;
            }
            return _manager.GetCurrentSession();
        }
        catch { return null; }
    }

    private void Attach()
    {
        if (_session == null) return;
        _session.MediaPropertiesChanged += OnPropertiesChanged;
        _session.PlaybackInfoChanged += OnPlaybackChanged;
        _session.TimelinePropertiesChanged += OnPlaybackChanged;
    }

    private void Detach()
    {
        if (_session == null) return;
        try
        {
            _session.MediaPropertiesChanged -= OnPropertiesChanged;
            _session.PlaybackInfoChanged -= OnPlaybackChanged;
            _session.TimelinePropertiesChanged -= OnPlaybackChanged;
        }
        catch { }
    }

    private async void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession s, object e)
    {
        await _gate.WaitAsync();
        try { await ReadPropertiesAsync(); NotifyChanged(); }
        catch { }
        finally { _gate.Release(); }
    }

    private async void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, object e)
    {
        await _gate.WaitAsync();
        try { ReadPlayback(); NotifyChanged(); }
        catch { }
        finally { _gate.Release(); }
    }

    private void ReadPlayback()
    {
        if (_session == null)
        {
            HasSession = false;
            IsPlaying = false;
            Duration = TimeSpan.Zero;
            _basePosition = TimeSpan.Zero;
            return;
        }

        HasSession = true;
        var info = _session.GetPlaybackInfo();
        IsPlaying = info.PlaybackStatus ==
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        var tl = _session.GetTimelineProperties();
        Duration = tl.EndTime - tl.StartTime;
        _start = tl.StartTime;
        _basePosition = tl.Position - tl.StartTime;
        _baseTime = tl.LastUpdatedTime;
        // บางแอปส่งเวลาอัปเดตมาเป็นค่าเก่ามาก ถือว่าเป็นตอนนี้
        if (_baseTime < DateTimeOffset.UtcNow.AddHours(-12)) _baseTime = DateTimeOffset.UtcNow;
    }

    private async Task ReadPropertiesAsync()
    {
        if (_session == null)
        {
            Title = Artist = Album = "";
            Thumbnail = null;
            return;
        }

        var props = await _session.TryGetMediaPropertiesAsync();
        Title = props.Title ?? "";
        Artist = props.Artist ?? "";
        Album = props.AlbumTitle ?? "";

        byte[]? bytes = null;
        try
        {
            if (props.Thumbnail != null)
            {
                using var raw = await props.Thumbnail.OpenReadAsync();
                using var stream = raw.AsStreamForRead();
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                bytes = ms.ToArray();
            }
        }
        catch { }

        Thumbnail = await _ui.InvokeAsync(() => MakeBitmap(bytes));
    }

    private static BitmapImage? MakeBitmap(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 200;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private void NotifyChanged() => _ui.BeginInvoke(() => Changed?.Invoke());

    // ---------- ปุ่มควบคุม ----------
    public async Task TogglePlayPauseAsync()
    {
        var s = _session;
        if (s == null) return;
        try { await s.TryTogglePlayPauseAsync(); } catch { }
    }

    /// <summary>กรอไปยังตำแหน่งที่ต้องการ (ขึ้นกับว่าเว็บ/แอปเพลงรองรับการกรอผ่าน Windows หรือไม่)</summary>
    public async Task SeekAsync(TimeSpan position)
    {
        var s = _session;
        if (s == null) return;

        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (Duration > TimeSpan.Zero && position > Duration) position = Duration;

        try
        {
            bool ok = await s.TryChangePlaybackPositionAsync((_start + position).Ticks);
            if (ok)
            {
                // ให้แถบเลื่อนไปที่ใหม่ทันที ไม่ต้องรอ Windows ส่งค่ามายืนยัน
                _basePosition = position;
                _baseTime = DateTimeOffset.UtcNow;
            }
        }
        catch { }
    }

    public async Task NextAsync()
    {
        var s = _session;
        if (s == null) return;
        try { await s.TrySkipNextAsync(); } catch { }
    }

    public async Task PreviousAsync()
    {
        var s = _session;
        if (s == null) return;
        try { await s.TrySkipPreviousAsync(); } catch { }
    }
}
