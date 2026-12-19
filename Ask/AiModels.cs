using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace NotchLite;

// ตรรกะล้วน ๆ ของ "AI หลายเจ้า": โมเดลผู้ให้บริการ, ค่าสำเร็จรูป, ตรวจลิงก์, สร้างคำขอ (OpenAI-compatible / Anthropic / Gemini),
// ถอดข้อความจาก stream (SSE), แปล error  ไม่พึ่ง WPF/เน็ต จึงทดสอบแยกได้  ส่วนต่อเน็ตจริงอยู่ใน AiService.cs

internal static class AiKind
{
    public const string OpenAi = "openai";        // OpenAI และเจ้าที่ใช้รูปแบบเดียวกัน (OpenRouter, Ollama, LM Studio, Groq, DeepSeek ...)
    public const string Anthropic = "anthropic";
    public const string Gemini = "gemini";

    public static readonly string[] All = { OpenAi, Anthropic, Gemini };
    public static bool Valid(string? k) => k != null && All.Contains(k);

    public static string Label(string kind) => kind switch
    {
        Anthropic => "Anthropic",
        Gemini => "Gemini",
        _ => "OpenAI-compatible",
    };
}

/// <summary>ผู้ให้บริการ AI หนึ่งเจ้า (คีย์เก็บแยกแบบเข้ารหัส ไม่อยู่ในออบเจ็กต์นี้เป็นข้อความเปล่า)</summary>
internal sealed class AiProvider
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = AiKind.OpenAi;
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    public string? KeyProtected { get; set; }     // DPAPI base64
    public bool NeedsKey { get; set; } = true;     // เจ้าในเครื่อง (Ollama) ไม่ต้องมีคีย์
}

internal sealed record AiMsg(string Role, string Text);   // Role = "user" | "assistant"

internal sealed record AiRequest(string Url, Dictionary<string, string> Headers, string Body);

internal sealed record AiPreset(string Label, string Name, string Kind, string BaseUrl, string Model, bool NeedsKey, string KeyHint);

internal static class AiPresets
{
    // ชื่อโมเดลเปลี่ยนบ่อย: เป็นแค่ค่าเริ่มต้น ผู้ใช้แก้ในช่องได้เสมอ
    public static AiPreset[] All => new AiPreset[]
    {
        new("OpenAI", "OpenAI", AiKind.OpenAi, "https://api.openai.com/v1", "gpt-4o-mini", true, PureLoc.T("คีย์ขึ้นต้น sk-… จาก platform.openai.com", "Key starts with sk-… from platform.openai.com")),
        new("Anthropic", "Claude API", AiKind.Anthropic, "https://api.anthropic.com", "claude-sonnet-5-5", true, PureLoc.T("คีย์ขึ้นต้น sk-ant-… จาก console.anthropic.com (คนละอย่างกับ Claude Pro)", "Key starts with sk-ant-… from console.anthropic.com (separate from Claude Pro)")),
        new("Gemini", "Gemini", AiKind.Gemini, "https://generativelanguage.googleapis.com", "gemini-2.5-flash", true, PureLoc.T("คีย์จาก aistudio.google.com", "Key from aistudio.google.com")),
        new("OpenRouter", "OpenRouter", AiKind.OpenAi, "https://openrouter.ai/api/v1", "openai/gpt-4o-mini", true, PureLoc.T("คีย์ขึ้นต้น sk-or-… จาก openrouter.ai", "Key starts with sk-or-… from openrouter.ai")),
        new("Ollama", PureLoc.T("Ollama (ในเครื่อง)", "Ollama (local)"), AiKind.OpenAi, "http://localhost:11434/v1", "llama3.2", false, PureLoc.T("ไม่ต้องใช้คีย์ ต้องเปิด Ollama ไว้และ pull โมเดลก่อน", "No key needed; keep Ollama running and pull a model first")),
        new(PureLoc.T("อื่น ๆ", "Other"), PureLoc.T("AI ของฉัน", "My AI"), AiKind.OpenAi, "https://", "", true, PureLoc.T("ใส่ Base URL ของเจ้าที่ใช้รูปแบบ OpenAI (…/v1)", "Enter the Base URL of a provider that uses the OpenAI format (…/v1)")),
    };
}

internal static class AiLogic
{
    public const int MaxHistoryMessages = 12;
    public const int MaxNameLen = 40;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---------------------------------------------------------------- ตรวจข้อมูลที่ผู้ใช้กรอก
    public static bool IsLocalHost(string host)
    {
        host = host.Trim('[', ']').ToLowerInvariant();
        if (host == "localhost" || host.EndsWith(".localhost") || host == "::1") return true;
        if (!System.Net.IPAddress.TryParse(host, out var ip)) return false;
        if (System.Net.IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();   // เครือข่ายในบ้าน/ออฟฟิศ (RFC1918)
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    /// <summary>ลิงก์ฐานต้องเป็น https (ยกเว้นเครื่องตัวเอง/วงในบ้าน ที่ http ได้) เพื่อไม่ให้คีย์วิ่งเป็นข้อความเปล่าบนอินเทอร์เน็ต</summary>
    public static bool TryNormalizeBaseUrl(string? raw, out string url, out string why)
    {
        url = ""; why = "";
        raw = (raw ?? "").Trim().Trim('"');
        if (raw.Length == 0) { why = PureLoc.T("ยังไม่ได้ใส่ Base URL", "No Base URL entered"); return false; }
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) || string.IsNullOrEmpty(u.Host))
        { why = PureLoc.T("Base URL ไม่ถูกต้อง (ต้องขึ้นต้น https://)", "Invalid Base URL (must start with https://)"); return false; }
        if (u.Scheme == Uri.UriSchemeHttp && !IsLocalHost(u.Host))
        { why = PureLoc.T("ใช้ http ได้เฉพาะเครื่องตัวเองหรือเครือข่ายในบ้าน เจ้าอื่นต้องเป็น https:// เพื่อความปลอดภัยของคีย์", "http is only allowed for this PC or your home network; other providers must use https:// to keep the key safe"); return false; }
        if (!string.IsNullOrEmpty(u.UserInfo)) { why = PureLoc.T("ห้ามใส่ชื่อผู้ใช้/รหัสในลิงก์ ให้ใส่คีย์ในช่องคีย์แทน", "Do not put a user name/password in the link; use the key field instead"); return false; }
        url = u.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return true;
    }

    public static string? Validate(AiProvider p, bool hasKey)
    {
        if (string.IsNullOrWhiteSpace(p.Name)) return PureLoc.T("ยังไม่ได้ตั้งชื่อ", "No name set");
        if (!AiKind.Valid(p.Kind)) return PureLoc.T("ชนิดไม่ถูกต้อง", "Invalid type");
        if (!TryNormalizeBaseUrl(p.BaseUrl, out _, out string why)) return why;
        if (string.IsNullOrWhiteSpace(p.Model)) return PureLoc.T("ยังไม่ได้ใส่ชื่อโมเดล", "No model name entered");
        if (p.NeedsKey && !hasKey) return PureLoc.T("ยังไม่ได้ใส่คีย์ API", "No API key entered");
        return null;
    }

    /// <summary>คีย์ที่วางมาอาจติดช่องว่าง/ขึ้นบรรทัดใหม่/คำว่า Bearer</summary>
    public static string CleanKey(string? k)
    {
        k = (k ?? "").Trim().Trim('"', '\'');
        if (k.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) k = k.Substring(7).Trim();
        return new string(k.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c)).ToArray());
    }

    /// <summary>ชื่อคีย์สำหรับโชว์: เห็นแค่ท้าย 4 ตัว</summary>
    public static string MaskKey(string? k)
    {
        if (string.IsNullOrEmpty(k)) return "";
        return k.Length <= 8 ? "••••" : "••••" + k.Substring(k.Length - 4);
    }

    // ---------------------------------------------------------------- ประวัติแชต
    /// <summary>ตัดประวัติให้เหลือ N ข้อความล่าสุด เริ่มที่ข้อความของผู้ใช้เสมอ และสลับ user/assistant (บางเจ้าปฏิเสธถ้าซ้อนกัน)</summary>
    public static List<AiMsg> TrimHistory(IEnumerable<AiMsg> msgs, int max = MaxHistoryMessages)
    {
        var clean = new List<AiMsg>();
        foreach (var m in msgs)
        {
            if (string.IsNullOrWhiteSpace(m.Text)) continue;
            if (clean.Count > 0 && clean[^1].Role == m.Role) clean[^1] = m;   // ซ้อนกัน: เก็บอันหลัง
            else clean.Add(m);
        }
        if (clean.Count > max) clean = clean.Skip(clean.Count - max).ToList();
        while (clean.Count > 0 && clean[0].Role != "user") clean.RemoveAt(0);
        return clean;
    }

    // ---------------------------------------------------------------- สร้างคำขอ
    public static AiRequest Build(AiProvider p, string? key, IReadOnlyList<AiMsg> msgs, string system)
    {
        if (!TryNormalizeBaseUrl(p.BaseUrl, out string b, out string why)) throw new ArgumentException(why);
        var h = new Dictionary<string, string>();
        string url, body;

        switch (p.Kind)
        {
            case AiKind.Anthropic:
            {
                url = b.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? b + "/messages" : b + "/v1/messages";
                if (!string.IsNullOrEmpty(key)) h["x-api-key"] = key;
                h["anthropic-version"] = "2023-06-01";
                body = JsonSerializer.Serialize(new
                {
                    model = p.Model.Trim(), max_tokens = 1500, stream = true, system,
                    messages = msgs.Select(m => new { role = m.Role, content = m.Text }).ToArray(),
                }, Json);
                break;
            }
            case AiKind.Gemini:
            {
                string model = p.Model.Trim();
                if (model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) model = model.Substring(7);
                url = b + "/v1beta/models/" + Uri.EscapeDataString(model) + ":streamGenerateContent?alt=sse";
                if (!string.IsNullOrEmpty(key)) h["x-goog-api-key"] = key;
                body = JsonSerializer.Serialize(new
                {
                    systemInstruction = new { parts = new[] { new { text = system } } },
                    contents = msgs.Select(m => new { role = m.Role == "assistant" ? "model" : "user", parts = new[] { new { text = m.Text } } }).ToArray(),
                }, Json);
                break;
            }
            default:
            {
                url = b + "/chat/completions";
                if (!string.IsNullOrEmpty(key)) h["Authorization"] = "Bearer " + key;
                var all = new List<object> { new { role = "system", content = system } };
                all.AddRange(msgs.Select(m => (object)new { role = m.Role, content = m.Text }));
                body = JsonSerializer.Serialize(new { model = p.Model.Trim(), stream = true, messages = all.ToArray() }, Json);
                break;
            }
        }
        return new AiRequest(url, h, body);
    }

    // ---------------------------------------------------------------- อ่าน stream
    /// <summary>บรรทัด SSE: คืนข้อมูลหลัง "data:" (ว่าง/คอมเมนต์/event: = null)</summary>
    public static string? SseData(string line)
    {
        if (line.Length == 0 || !line.StartsWith("data:", StringComparison.Ordinal)) return null;
        return line.Substring(5).TrimStart();
    }

    /// <summary>ข้อความที่งอกใหม่ใน data ก้อนหนึ่ง (ไม่มี = null)</summary>
    public static string? DecodeDelta(string kind, string data)
    {
        if (string.IsNullOrWhiteSpace(data) || data == "[DONE]") return null;
        try
        {
            using var doc = JsonDocument.Parse(data);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            switch (kind)
            {
                case AiKind.Anthropic:
                    if (Str(r, "type") == "content_block_delta" && r.TryGetProperty("delta", out var d) && Str(d, "type") == "text_delta")
                        return Str(d, "text");
                    return null;
                case AiKind.Gemini:
                {
                    if (!r.TryGetProperty("candidates", out var cs) || cs.ValueKind != JsonValueKind.Array || cs.GetArrayLength() == 0) return null;
                    var sb = new StringBuilder();
                    if (cs[0].TryGetProperty("content", out var c) && c.TryGetProperty("parts", out var ps) && ps.ValueKind == JsonValueKind.Array)
                        foreach (var part in ps.EnumerateArray())
                            if (part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String && !(part.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True))
                                sb.Append(t.GetString());
                    return sb.Length > 0 ? sb.ToString() : null;
                }
                default:
                {
                    if (!r.TryGetProperty("choices", out var cs) || cs.ValueKind != JsonValueKind.Array || cs.GetArrayLength() == 0) return null;
                    if (cs[0].TryGetProperty("delta", out var d2) && d2.ValueKind == JsonValueKind.Object)
                    {
                        string t = Str(d2, "content");
                        return t.Length > 0 ? t : null;
                    }
                    return null;
                }
            }
        }
        catch { return null; }
    }

    /// <summary>error ที่มากลาง stream (Anthropic ส่ง type=error, เจ้าอื่นอาจส่ง {"error":{...}}) ไม่มี = null</summary>
    public static string? DecodeStreamError(string data)
    {
        if (string.IsNullOrWhiteSpace(data) || data[0] != '{') return null;
        try
        {
            using var doc = JsonDocument.Parse(data);
            return ErrorMessage(doc.RootElement);
        }
        catch { return null; }
    }

    private static string? ErrorMessage(JsonElement r)
    {
        if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("error", out var e)) return null;
        if (e.ValueKind == JsonValueKind.String) return e.GetString();
        if (e.ValueKind == JsonValueKind.Object)
        {
            string m = Str(e, "message");
            return m.Length > 0 ? m : "error";
        }
        return "error";
    }

    // ---------------------------------------------------------------- error
    /// <summary>สถานะ HTTP + เนื้อหา -> ข้อความที่ทำตามได้ (ไม่ใส่คีย์ในข้อความ)</summary>
    public static string FriendlyHttp(int status, string body, string providerName)
    {
        string msg = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            msg = ErrorMessage(r) ?? "";
            if (msg.Length == 0 && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0) msg = ErrorMessage(r[0]) ?? "";
        }
        catch { }
        if (msg.Length == 0) msg = (body ?? "").Trim();
        if (msg.Length > 300) msg = msg.Substring(0, 300) + "…";

        string head = status switch
        {
            400 => PureLoc.T($"{providerName} ไม่รับคำขอนี้ (400) ตรวจชื่อโมเดลและ Base URL ในตั้งค่า > ถาม AI", $"{providerName} rejected this request (400). Check the model name and Base URL in Settings > Ask AI"),
            401 => PureLoc.T($"{providerName} ปฏิเสธคีย์ (401) คีย์ผิด หมดอายุ หรือถูกยกเลิก ลองใส่คีย์ใหม่ในตั้งค่า > ถาม AI", $"{providerName} rejected the key (401). It may be wrong, expired or revoked; enter a new one in Settings > Ask AI"),
            402 => PureLoc.T($"{providerName}: เครดิตหมดหรือยังไม่ได้ผูกการชำระเงิน (402)", $"{providerName}: out of credit or no payment method attached (402)"),
            403 => PureLoc.T($"{providerName} ไม่อนุญาต (403) คีย์นี้อาจไม่มีสิทธิ์ใช้โมเดลนี้ หรือประเทศ/องค์กรถูกจำกัด", $"{providerName} refused (403). This key may not be allowed to use this model, or your country/organisation is restricted"),
            404 => PureLoc.T($"ไม่พบโมเดลหรือที่อยู่ที่ {providerName} (404) ตรวจชื่อโมเดลและ Base URL", $"Model or address not found at {providerName} (404). Check the model name and Base URL"),
            408 or 504 => PureLoc.T($"{providerName} ตอบช้าเกินไป ({status}) ลองใหม่อีกครั้ง", $"{providerName} took too long to answer ({status}). Try again"),
            429 => PureLoc.T($"{providerName}: ใช้เกินโควตาหรือถามถี่เกินไป (429) รอสักครู่หรือเช็กเครดิต", $"{providerName}: quota exceeded or asking too often (429). Wait a moment or check your credit"),
            >= 500 => PureLoc.T($"เซิร์ฟเวอร์ {providerName} มีปัญหาชั่วคราว ({status}) ลองใหม่ภายหลัง", $"The {providerName} server has a temporary problem ({status}). Try again later"),
            _ => PureLoc.T($"{providerName} ตอบกลับผิดปกติ ({status})", $"{providerName} gave an unexpected response ({status})"),
        };
        return msg.Length > 0 ? head + "\n\n" + msg : head;
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
