using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace NotchLite;

internal enum WxStatus { Off, Loading, Ok, NoLocation, Error }

/// <summary>
/// ดึงสภาพอากาศ (Open-Meteo) + ค่าฝุ่น PM2.5 (Open-Meteo Air Quality) ทุก ~20 นาที
/// ตำแหน่ง: อัตโนมัติ (ตำแหน่งของ Windows แล้วค่อยเดาจาก IP) หรือพิมพ์ชื่อเมืองเอง
/// ถ้าขัดข้องจะลองใหม่เรื่อย ๆ และแสดงข้อมูลล่าสุดที่เก็บไว้ได้ถึง 90 นาที
/// </summary>
internal sealed class WeatherService : IDisposable
{
    private static readonly HttpClient Http = MakeClient();
    private static readonly string CacheFile = Path.Combine(AppSettings.DataDir, "weather.json");
    private static readonly string LocFile = Path.Combine(AppSettings.DataDir, "weather-loc.json");

    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan CacheValid = TimeSpan.FromMinutes(90);
    private static readonly TimeSpan AutoLocValid = TimeSpan.FromHours(12);

    private readonly DispatcherTimer _timer;
    private DateTime _nextAt;
    private int _failCount;
    private bool _busy;
    private int _generation;     // เพิ่มเมื่อตั้งค่าตำแหน่งเปลี่ยน เพื่อทิ้งผลของคำขอเก่า
    private string _appliedKey = "";
    private bool _disposed;

    public WxStatus Status { get; private set; } = WxStatus.Off;
    public WeatherData? Data { get; private set; }
    public string Place { get; private set; } = "";
    public string ErrorText { get; private set; } = "";

    /// <summary>เกิดขึ้นบน UI thread ทุกครั้งที่สถานะหรือข้อมูลเปลี่ยน</summary>
    public event Action? Changed;

    private static AppSettings S => AppSettings.Current;

    public WeatherService(Dispatcher dispatcher)
    {
        LoadCache();
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        ApplySettings();
    }

    private static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NotchLite/0.10 (personal desktop widget)");
        return c;
    }

    // ---------- ตั้งค่าเปลี่ยน ----------
    public void ApplySettings()
    {
        string key = S.WeatherEnabled
            ? $"{S.WeatherLocationMode}|{S.WeatherLat:F3}|{S.WeatherLon:F3}|{S.WeatherCity}"
            : "off";
        if (key == _appliedKey) return;
        bool first = _appliedKey == "";
        bool wasOff = first || _appliedKey == "off";
        _appliedKey = key;
        _generation++;

        if (!S.WeatherEnabled)
        {
            Status = WxStatus.Off;
            Raise();
            return;
        }

        // ย้ายตำแหน่ง = ข้อมูลเก่าใช้ไม่ได้แล้ว
        if (!wasOff) { Data = null; Place = ""; }
        if (Data == null) Status = WxStatus.Loading;
        _failCount = 0;
        _nextAt = DateTime.UtcNow.AddSeconds(first ? 3 : 0);   // เปิดโปรแกรมใหม่: รอให้ notch ขึ้นก่อนค่อยโหลด
        Raise();
        Tick();
    }

    /// <summary>กดรีเฟรชเอง (จากหน้าตั้งค่า หรือแตะที่แท็บเมื่อเกิดข้อผิดพลาด)</summary>
    public void RefreshNow()
    {
        if (!S.WeatherEnabled) return;
        _failCount = 0;
        _nextAt = DateTime.UtcNow;
        if (Data == null) { Status = WxStatus.Loading; Raise(); }
        Tick();
    }

    private void Tick()
    {
        if (_disposed || !S.WeatherEnabled || _busy) return;
        if (DateTime.UtcNow < _nextAt) return;
        _ = RefreshAsync();
    }

    // ---------- ดึงข้อมูล ----------
    private async Task RefreshAsync()
    {
        _busy = true;
        int gen = _generation;
        try
        {
            var loc = await ResolveLocationAsync();
            if (gen != _generation || _disposed) return;

            if (loc == null)
            {
                Fail(WxStatus.NoLocation, Loc.T("หาตำแหน่งไม่ได้", "Couldn't find your location"));
                return;
            }

            string lat = loc.Value.lat.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            string lon = loc.Value.lon.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);

            string fUrl = "https://api.open-meteo.com/v1/forecast?latitude=" + lat + "&longitude=" + lon +
                "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,precipitation" +
                "&hourly=temperature_2m,precipitation_probability,weather_code,is_day" +
                "&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max" +
                "&timezone=auto&forecast_days=2";
            string aUrl = "https://air-quality-api.open-meteo.com/v1/air-quality?latitude=" + lat + "&longitude=" + lon +
                "&current=pm2_5,us_aqi";

            var fTask = Http.GetStringAsync(fUrl);
            var aTask = SafeGetAsync(aUrl);   // ฝุ่นล้มเหลวได้ อากาศยังต้องแสดง
            string forecast = await fTask;
            string? air = await aTask;
            if (gen != _generation || _disposed) return;

            var data = WeatherParser.Parse(forecast, air, DateTime.Now);
            Data = data;
            Place = loc.Value.place;
            Status = WxStatus.Ok;
            ErrorText = "";
            _failCount = 0;
            _nextAt = DateTime.UtcNow + RefreshEvery;
            SaveCache();
            Raise();
        }
        catch (Exception ex)
        {
            if (gen == _generation && !_disposed)
                Fail(Data != null ? WxStatus.Ok : WxStatus.Error, ex is TaskCanceledException ? Loc.T("เชื่อมต่อช้าเกินไป", "Connection too slow") : Loc.T("เชื่อมต่อไม่ได้", "Couldn't connect"));
        }
        finally
        {
            _busy = false;
            if (gen != _generation) Tick();   // ตั้งค่าเปลี่ยนระหว่างโหลด: เริ่มรอบใหม่ทันที
        }
    }

    private void Fail(WxStatus status, string text)
    {
        _failCount++;
        // ลองใหม่: 1 นาที แล้วเว้นห่างขึ้นเป็น 5 นาที
        _nextAt = DateTime.UtcNow + (_failCount <= 1 ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(5));
        ErrorText = text;

        // ข้อมูลเก่าเกิน 90 นาทีแล้วไม่ควรโชว์ต่อ
        if (Data != null && DateTime.Now - Data.Updated > CacheValid) Data = null;
        Status = Data != null ? WxStatus.Ok : status;
        Raise();
    }

    private static async Task<string?> SafeGetAsync(string url)
    {
        try { return await Http.GetStringAsync(url); }
        catch { return null; }
    }

    private void Raise() => Changed?.Invoke();

    // ---------- ตำแหน่ง ----------
    private sealed class LocCache
    {
        public double Lat { get; set; }
        public double Lon { get; set; }
        public string Place { get; set; } = "";
        public DateTime Time { get; set; }
    }

    private async Task<(double lat, double lon, string place)?> ResolveLocationAsync()
    {
        if (S.WeatherLocationMode == "manual")
        {
            if (Math.Abs(S.WeatherLat) < 0.0001 && Math.Abs(S.WeatherLon) < 0.0001) return null;
            return (S.WeatherLat, S.WeatherLon, string.IsNullOrWhiteSpace(S.WeatherCity) ? Loc.T("ตำแหน่งที่เลือก", "Chosen location") : S.WeatherCity);
        }

        // อัตโนมัติ: ใช้ตำแหน่งที่จำไว้ถ้ายังไม่เกิน 12 ชั่วโมง (กันไอคอนตำแหน่งของ Windows กะพริบทุกครั้ง)
        var cached = LoadJson<LocCache>(LocFile);
        if (cached != null && DateTime.UtcNow - cached.Time < AutoLocValid && !(cached.Lat == 0 && cached.Lon == 0))
            return (cached.Lat, cached.Lon, cached.Place);

        (double lat, double lon)? pos = await TryWindowsLocationAsync() ?? await TryIpLocationAsync();
        if (pos == null)
        {
            // เครือข่ายล่มชั่วคราว: ใช้ตำแหน่งเก่าที่จำไว้ดีกว่าไม่มีอะไรเลย
            if (cached != null && !(cached.Lat == 0 && cached.Lon == 0)) return (cached.Lat, cached.Lon, cached.Place);
            return null;
        }

        string place = await ReversePlaceAsync(pos.Value.lat, pos.Value.lon) ?? cached?.Place ?? Loc.T("ตำแหน่งปัจจุบัน", "Current location");
        SaveJson(LocFile, new LocCache { Lat = pos.Value.lat, Lon = pos.Value.lon, Place = place, Time = DateTime.UtcNow });
        return (pos.Value.lat, pos.Value.lon, place);
    }

    private static async Task<(double, double)?> TryWindowsLocationAsync()
    {
        try
        {
            var access = await Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();
            if (access != Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed) return null;

            var gl = new Windows.Devices.Geolocation.Geolocator
            {
                DesiredAccuracyInMeters = 5000,   // ระดับเมืองพอ ไม่ต้องรอ GPS
            };
            var op = gl.GetGeopositionAsync(TimeSpan.FromHours(1), TimeSpan.FromSeconds(8)).AsTask();
            var done = await Task.WhenAny(op, Task.Delay(TimeSpan.FromSeconds(10)));
            if (done != op) return null;
            var pt = (await op).Coordinate.Point.Position;
            if (double.IsNaN(pt.Latitude) || double.IsNaN(pt.Longitude)) return null;
            return (pt.Latitude, pt.Longitude);
        }
        catch { return null; }
    }

    private static async Task<(double, double)?> TryIpLocationAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://ipwho.is/"));
            var r = doc.RootElement;
            if (r.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False) return null;
            if (!r.TryGetProperty("latitude", out var la) || !r.TryGetProperty("longitude", out var lo)) return null;
            return (la.GetDouble(), lo.GetDouble());
        }
        catch { return null; }
    }

    /// <summary>ชื่อจังหวัด/รัฐจากพิกัด (BigDataCloud) ตัดคำว่า "จังหวัด" ออกให้สั้น</summary>
    private static async Task<string?> ReversePlaceAsync(double lat, double lon)
    {
        try
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string url = "https://api.bigdatacloud.net/data/reverse-geocode-client?latitude=" + lat.ToString("F4", inv) +
                         "&longitude=" + lon.ToString("F4", inv) + "&localityLanguage=th";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var r = doc.RootElement;
            string? sub = Str(r, "principalSubdivision");
            string? city = Str(r, "city") ?? Str(r, "locality");
            string name = !string.IsNullOrWhiteSpace(sub) ? sub! : city ?? "";
            name = name.Replace("จังหวัด", "").Replace("Changwat", "").Trim();
            if (name.StartsWith("กรุงเทพ")) name = "กรุงเทพฯ";
            return name.Length > 0 ? name : null;
        }
        catch { return null; }
    }

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // ---------- ค้นหาเมือง (หน้าตั้งค่า) ----------
    public sealed record CityHit(string Label, double Lat, double Lon);

    public static async Task<List<CityHit>> SearchCityAsync(string name)
    {
        var list = new List<CityHit>();
        if (string.IsNullOrWhiteSpace(name)) return list;
        try
        {
            string url = "https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(name.Trim()) +
                         "&count=5&language=th&format=json";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("results", out var res)) return list;
            foreach (var r in res.EnumerateArray())
            {
                string? n = Str(r, "name");
                if (n == null || !r.TryGetProperty("latitude", out var la) || !r.TryGetProperty("longitude", out var lo)) continue;
                string? admin = Str(r, "admin1");
                string? country = Str(r, "country");
                string label = n;
                if (!string.IsNullOrEmpty(admin) && admin != n) label += ", " + admin;
                else if (!string.IsNullOrEmpty(country)) label += ", " + country;
                list.Add(new CityHit(label, la.GetDouble(), lo.GetDouble()));
            }
        }
        catch { }
        return list;
    }

    // ---------- แคช ----------
    private sealed class DataCache
    {
        public WeatherData? Data { get; set; }
        public string Place { get; set; } = "";
    }

    private void LoadCache()
    {
        var c = LoadJson<DataCache>(CacheFile);
        if (c?.Data == null) return;
        if (DateTime.Now - c.Data.Updated > CacheValid) return;
        Data = c.Data;
        Place = c.Place;
        Status = WxStatus.Ok;
    }

    private void SaveCache() => SaveJson(CacheFile, new DataCache { Data = Data, Place = Place });

    private static T? LoadJson<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch { return null; }
    }

    private static void SaveJson<T>(string path, T obj)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(obj));
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
    }
}
