using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NotchLite;

public sealed record LyricLine(double Seconds, string Text);

/// <summary>
/// ดึงเนื้อเพลงซิงก์ (รูปแบบ LRC) จาก LRCLIB (https://lrclib.net) ฟรี ไม่ต้องมีบัญชี
/// แคชไว้ที่ %LocalAppData%\NotchLite เพื่อไม่ต้องโหลดซ้ำ
/// </summary>
public sealed class LyricsService
{
    private static readonly HttpClient Http = CreateClient();

    private static readonly Regex TimeTag =
        new(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);

    // (Official Video), [Lyrics], (Audio) ฯลฯ ที่ YouTube ชอบต่อท้ายชื่อเพลง
    private static readonly Regex NoiseBrackets = new(
        @"[\(\[\{][^\)\]\}]*(official|video|audio|lyrics?|visualizer|m/v|\bmv\b|\bhd\b|4k|remaster(ed)?)[^\)\]\}]*[\)\]\}]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ArtistSplit = new(
        @"\s*(?:,|&|;|\sx\s|\sfeat\.?\s|\sft\.?\s|\sfeaturing\s)\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly string _root;
    private readonly string _lyricsDir;
    private readonly string _offsetsFile;
    private Dictionary<string, double>? _offsets;

    public LyricsService()
    {
        _root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchLite");
        _lyricsDir = Path.Combine(_root, "lyrics");
        _offsetsFile = Path.Combine(_root, "offsets.json");
        try { Directory.CreateDirectory(_lyricsDir); } catch { }
    }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient
        {
            BaseAddress = new Uri("https://lrclib.net/"),
            Timeout = TimeSpan.FromSeconds(8),
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NotchLite/0.3 (personal project)");
        return c;
    }

    // ---------- คีย์ของเพลง + offset ที่ผู้ใช้ปรับไว้ ----------
    public string TrackKey(string artist, string title) =>
        (artist.Trim() + "|" + CleanTitle(title, artist)).ToLowerInvariant();

    public double GetOffset(string key)
    {
        LoadOffsets();
        return _offsets!.TryGetValue(key, out var v) ? v : 0;
    }

    public void SetOffset(string key, double seconds)
    {
        LoadOffsets();
        if (Math.Abs(seconds) < 0.001) _offsets!.Remove(key);
        else _offsets![key] = seconds;
        try
        {
            Directory.CreateDirectory(_root);
            File.WriteAllText(_offsetsFile, JsonSerializer.Serialize(_offsets));
        }
        catch { }
    }

    /// <summary>ขนาดแคชเนื้อเพลงรวม (ไบต์)</summary>
    public long CacheBytes()
    {
        try
        {
            long total = 0;
            foreach (var f in Directory.EnumerateFiles(_lyricsDir, "*.lrc")) total += new FileInfo(f).Length;
            return total;
        }
        catch { return 0; }
    }

    public void ClearCache()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_lyricsDir, "*.lrc")) File.Delete(f);
        }
        catch { }
    }

    /// <summary>ล้างค่าเวลาที่เคยปรับไว้รายเพลงทั้งหมด</summary>
    public void ResetOffsets()
    {
        _offsets = new();
        try { if (File.Exists(_offsetsFile)) File.Delete(_offsetsFile); } catch { }
    }

    private void LoadOffsets()
    {
        if (_offsets != null) return;
        try
        {
            _offsets = File.Exists(_offsetsFile)
                ? JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(_offsetsFile)) ?? new()
                : new();
        }
        catch { _offsets = new(); }
    }

    // ---------- ดึงเนื้อเพลง ----------
    public async Task<IReadOnlyList<LyricLine>?> GetAsync(
        string artist, string title, string album, double durationSec, CancellationToken ct)
    {
        string cleanTitle = CleanTitle(title, artist);
        string cacheFile = Path.Combine(_lyricsDir, Sha1(TrackKey(artist, title)) + ".lrc");

        try
        {
            if (File.Exists(cacheFile))
            {
                var cached = Parse(await File.ReadAllTextAsync(cacheFile, ct));
                if (cached != null) return cached;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        string? lrc = null;

        // 1) ค้นแบบตรงตัว (ต้องมีอัลบั้มและความยาวเพลง)
        if (durationSec > 0 && !string.IsNullOrWhiteSpace(album))
            lrc = await TryGetExactAsync(artist, cleanTitle, album, durationSec, ct);

        // 2) ค้นหาด้วยชื่อเพลง + ศิลปิน (ลองทั้งชื่อเต็มและศิลปินคนแรก)
        if (lrc == null)
        {
            foreach (var a in ArtistCandidates(artist))
            {
                lrc = await TrySearchAsync(
                    "api/search?track_name=" + Uri.EscapeDataString(cleanTitle) +
                    "&artist_name=" + Uri.EscapeDataString(a), durationSec, ct);
                if (lrc != null) break;
            }
        }

        // 3) ค้นแบบกว้าง
        if (lrc == null)
        {
            string first = ArtistCandidates(artist).LastOrDefault() ?? "";
            lrc = await TrySearchAsync(
                "api/search?q=" + Uri.EscapeDataString((cleanTitle + " " + first).Trim()), durationSec, ct);
        }

        if (lrc == null) return null;

        try { await File.WriteAllTextAsync(cacheFile, lrc, ct); } catch (OperationCanceledException) { throw; } catch { }
        return Parse(lrc);
    }

    private async Task<string?> TryGetExactAsync(
        string artist, string title, string album, double dur, CancellationToken ct)
    {
        try
        {
            string url = "api/get?artist_name=" + Uri.EscapeDataString(artist) +
                         "&track_name=" + Uri.EscapeDataString(title) +
                         "&album_name=" + Uri.EscapeDataString(album) +
                         "&duration=" + Math.Round(dur).ToString(System.Globalization.CultureInfo.InvariantCulture);
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            return SyncedOf(doc.RootElement);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private async Task<string?> TrySearchAsync(string url, double dur, CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

            string? best = null;
            double bestDiff = double.MaxValue;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                string? synced = SyncedOf(item);
                if (synced == null) continue;

                if (dur <= 0) return synced; // ไม่รู้ความยาว เอาอันแรกที่มีซิงก์

                double d = item.TryGetProperty("duration", out var dp) && dp.ValueKind == JsonValueKind.Number
                    ? dp.GetDouble() : double.MaxValue;
                double diff = Math.Abs(d - dur);
                if (diff < bestDiff) { bestDiff = diff; best = synced; }
            }
            // ความยาวต่างเกิน 6 วินาที มักเป็นคนละเวอร์ชัน เวลาจะเพี้ยน
            return bestDiff <= 6 ? best : null;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static string? SyncedOf(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (e.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String)
        {
            var text = s.GetString();
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        return null;
    }

    // ---------- แปลง LRC ----------
    private static IReadOnlyList<LyricLine>? Parse(string lrc)
    {
        var lines = new List<LyricLine>();
        foreach (var raw in lrc.Split('\n'))
        {
            var matches = TimeTag.Matches(raw);
            if (matches.Count == 0) continue;
            string text = TimeTag.Replace(raw, "").Trim();

            foreach (Match m in matches)
            {
                double sec = int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value);
                if (m.Groups[3].Success)
                {
                    string frac = m.Groups[3].Value;
                    sec += int.Parse(frac) / Math.Pow(10, frac.Length);
                }
                lines.Add(new LyricLine(sec, text));
            }
        }
        if (lines.Count == 0) return null;
        lines.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
        return lines;
    }

    // ---------- ทำความสะอาดชื่อเพลง/ศิลปินจาก YouTube Music ----------
    public static string CleanTitle(string title, string artist)
    {
        string t = NoiseBrackets.Replace(title, "").Trim();

        // "ศิลปิน - ชื่อเพลง" -> "ชื่อเพลง"
        int dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0 && artist.Length > 0 &&
            t[..dash].Trim().Equals(artist.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            t = t[(dash + 3)..].Trim();
        }
        return Regex.Replace(t, @"\s{2,}", " ").Trim();
    }

    private static IEnumerable<string> ArtistCandidates(string artist)
    {
        string a = artist.Trim();
        if (a.Length == 0) yield break;
        yield return a;

        string first = ArtistSplit.Split(a)[0].Trim();
        if (first.Length > 0 && !first.Equals(a, StringComparison.OrdinalIgnoreCase))
            yield return first;
    }

    private static string Sha1(string s) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)));
}
