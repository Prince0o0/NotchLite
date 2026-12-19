using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NotchLite;

/// <summary>ถาม AI เจ้าที่ผู้ใช้ตั้งไว้ผ่าน HTTPS ด้วยคีย์ของผู้ใช้เอง (stream ทีละคำ)
/// ส่งเฉพาะข้อความแชตที่ผู้ใช้พิมพ์ (ประวัติสั้น ๆ ของแชตนี้) ไปที่ Base URL ที่ผู้ใช้ตั้งเท่านั้น ไม่ผ่านเซิร์ฟเวอร์ของเรา ไม่แนบคลิปบอร์ด/ภาพหน้าจอ
/// ไม่แตะ WPF</summary>
internal sealed class AiService
{
    private static readonly HttpClient Http = Make();
    public int IdleTimeoutSeconds { get; set; } = 90;

    private static HttpClient Make()
    {
        // ปิดการตาม redirect: กันคีย์ในเฮดเดอร์ไหลไปโฮสต์อื่นถ้าปลายทางเด้งไปที่อื่น
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NotchLite");
        return c;
    }

    public async Task<AskResult> AskAsync(AiProvider p, string? key, IReadOnlyList<AiMsg> history, Action<string> onDelta, Action<string> onStatus, CancellationToken ct)
    {
        if (p.NeedsKey && string.IsNullOrEmpty(key))
            return AskResult.Fail(Loc.T($"ยังไม่มีคีย์ของ {p.Name} (หรือถอดรหัสคีย์ไม่ได้ เช่น ย้ายมาจากเครื่อง/บัญชีอื่น) ใส่คีย์ใหม่ที่ ตั้งค่า > ถาม AI", $"No key for {p.Name} (or it could not be decrypted, e.g. copied from another PC/account). Enter a new key in Settings > Ask AI"));

        AiRequest req;
        try { req = AiLogic.Build(p, key, AiLogic.TrimHistory(history), AskService.SystemPrompt); }
        catch (Exception ex) { return AskResult.Fail(Loc.T("ตั้งค่า ", "Settings for ") + p.Name + Loc.T(" ไม่ถูกต้อง: ", " are invalid: ") + ex.Message); }

        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(TimeSpan.FromSeconds(IdleTimeoutSeconds));
        var sb = new StringBuilder();
        bool timedOut = false;

        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, req.Url) { Content = new StringContent(req.Body, new UTF8Encoding(false), "application/json") };
            foreach (var kv in req.Headers) msg.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            msg.Headers.Accept.ParseAdd("text/event-stream");

            using var resp = await Http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                string body = "";
                try { body = await resp.Content.ReadAsStringAsync(idle.Token).ConfigureAwait(false); } catch { }
                if (body.Length > 4000) body = body.Substring(0, 4000);
                int code = (int)resp.StatusCode;
                if (code >= 300 && code < 400) return AskResult.Fail(Loc.T($"{p.Name}: Base URL ถูกเด้งไปที่อื่น ({code}) ตรวจ Base URL ให้ตรงกับของจริง", $"{p.Name}: the Base URL redirected somewhere else ({code}). Check that the Base URL is exactly right"));
                return AskResult.Fail(AiLogic.FriendlyHttp(code, body, p.Name));
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? line;
            while ((line = await reader.ReadLineAsync(idle.Token).ConfigureAwait(false)) != null)
            {
                idle.CancelAfter(TimeSpan.FromSeconds(IdleTimeoutSeconds));
                string? data = AiLogic.SseData(line);
                if (data == null) continue;
                string? err = AiLogic.DecodeStreamError(data);
                if (err != null) return AskResult.Fail($"{p.Name}: {err}");
                string? d = AiLogic.DecodeDelta(p.Kind, data);
                if (d != null) { sb.Append(d); onDelta(d); }
            }
        }
        catch (OperationCanceledException)
        {
            timedOut = !ct.IsCancellationRequested;
        }
        catch (HttpRequestException ex)
        {
            return AskResult.Fail(Loc.T($"เชื่อมต่อ {p.Name} ไม่ได้: ", $"Couldn't connect to {p.Name}: ") + (ex.InnerException?.Message ?? ex.Message) + (p.BaseUrl.Contains("localhost") ? Loc.T("\n(เปิดโปรแกรมนั้นไว้หรือยัง?)", "\n(is that program running?)") : ""));
        }
        catch (Exception ex)
        {
            return AskResult.Fail(Loc.T($"ติดต่อ {p.Name} ไม่ได้: ", $"Couldn't reach {p.Name}: ") + ex.GetType().Name);
        }

        if (ct.IsCancellationRequested) return AskResult.Cancel();
        if (timedOut) return AskResult.Fail(Loc.T($"{p.Name} เงียบไปเกิน {IdleTimeoutSeconds} วินาที เลยหยุดรอ ลองถามใหม่อีกครั้ง", $"{p.Name} was silent for over {IdleTimeoutSeconds} seconds, so we stopped waiting. Try asking again"));
        string text = sb.ToString();
        return text.Trim().Length > 0 ? AskResult.Success(text) : AskResult.Fail(Loc.T($"{p.Name} ไม่ได้ตอบอะไรกลับมา (ตรวจชื่อโมเดล)", $"{p.Name} returned nothing (check the model name)"));
    }
}
