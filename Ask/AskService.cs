using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NotchLite;

internal sealed record AskOptions(string Model, string Effort);

internal sealed record AskResult(bool Ok, string Text, string Error, bool Cancelled, bool NotInstalled)
{
    public static AskResult Success(string text) => new(true, text, "", false, false);
    public static AskResult Fail(string error) => new(false, "", error, false, false);
    public static AskResult Cancel() => new(false, "", "", true, false);
    public static AskResult Missing() => new(false, "", AskService.InstallHelp, false, true);
}

/// <summary>
/// อ่านเหตุการณ์ stream-json ที่ `claude -p` พ่นออกมาทีละบรรทัด (ไม่แตะ WPF จึงทดสอบแยกได้)
/// </summary>
internal sealed class AskStreamParser
{
    public string? SessionId { get; private set; }
    public bool ResultSeen { get; private set; }
    public bool IsError { get; private set; }
    public string ResultText { get; private set; } = "";
    public bool GotDelta { get; private set; }
    public StringBuilder Text { get; } = new();

    private string _assistantText = "";

    public event Action<string>? Delta;
    public event Action<string>? Status;

    public string FinalText =>
        Text.Length > 0 ? Text.ToString() : ResultText.Length > 0 ? ResultText : _assistantText;

    public void Feed(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || line[0] != '{') return;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(line); }
        catch { return; }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            string type = Str(root, "type");

            switch (type)
            {
                case "system":
                    {
                        string sub = Str(root, "subtype");
                        string sid = Str(root, "session_id");
                        if (sid.Length > 0 && (sub == "init" || SessionId == null)) SessionId = sid;
                        if (sub == "api_retry")
                        {
                            int attempt = Int(root, "attempt"), max = Int(root, "max_retries");
                            string err = Str(root, "error");
                            Status?.Invoke($"ติดขัดชั่วคราว ({err}) กำลังลองใหม่ {attempt}/{max}");
                        }
                        break;
                    }
                case "stream_event":
                    {
                        if (!root.TryGetProperty("event", out var ev) || ev.ValueKind != JsonValueKind.Object) break;
                        string et = Str(ev, "type");
                        if (et == "content_block_start" && ev.TryGetProperty("content_block", out var cb) && Str(cb, "type") == "thinking")
                            Status?.Invoke("กำลังคิด…");
                        else if (et == "content_block_delta" && ev.TryGetProperty("delta", out var d) && Str(d, "type") == "text_delta")
                        {
                            string t = Str(d, "text");
                            if (t.Length > 0)
                            {
                                GotDelta = true;
                                Text.Append(t);
                                Delta?.Invoke(t);
                            }
                        }
                        break;
                    }
                case "assistant":
                    {
                        if (root.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.Array)
                        {
                            var sb = new StringBuilder();
                            foreach (var b in c.EnumerateArray())
                                if (Str(b, "type") == "text") sb.Append(Str(b, "text"));
                            if (sb.Length > 0) _assistantText = sb.ToString();
                        }
                        break;
                    }
                case "result":
                    {
                        ResultSeen = true;
                        IsError = root.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
                        ResultText = Str(root, "result");
                        string sid = Str(root, "session_id");
                        if (sid.Length > 0) SessionId = sid;
                        break;
                    }
            }
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static int Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)
            ? i : 0;
}

/// <summary>
/// ถาม Claude ผ่าน Claude Code CLI (`claude -p`) ที่ติดตั้งในเครื่องและล็อกอินด้วยบัญชีของผู้ใช้
/// - ไม่มี API key ในโปรแกรมนี้ ใช้โควตาบัญชี Claude ของผู้ใช้เอง
/// - ส่งเฉพาะข้อความที่ผู้ใช้พิมพ์แล้วกดถาม (ผ่าน stdin) ไม่ส่งคลิปบอร์ด ภาพหน้าจอ หรือไฟล์ใด ๆ
/// - ปิดเครื่องมือทั้งหมดของ Claude Code (อ่านไฟล์/สั่งคำสั่ง/MCP) ให้ตอบเป็นข้อความอย่างเดียว
/// ไม่แตะ WPF
/// </summary>
internal sealed class AskService
{
    private const string SystemPromptTh =
        "คุณเป็นผู้ช่วยตัวเล็กที่อยู่ในแถบ notch บนหน้าจอคอมพิวเตอร์ของผู้ใช้ " +
        "ตอบเป็นภาษาไทยเสมอ ยกเว้นผู้ใช้ขอภาษาอื่นหรือถามเรื่องที่ต้องใช้ภาษาอื่น " +
        "ตอบสั้นกระชับก่อน ประมาณ 1-4 ประโยค ถ้าเรื่องซับซ้อนให้ตอบประเด็นหลักก่อนแล้วบอกสั้น ๆ ว่าถามต่อเพื่อดูรายละเอียดได้ " +
        "ใช้ข้อความธรรมดา ห้ามใช้ markdown (ไม่ใช้ ** # ตาราง หรือบล็อกโค้ด) ถ้าต้องแสดงลำดับให้ใช้ 1. 2. หรือขึ้นต้นบรรทัดด้วย - " +
        "คุณไม่มีเครื่องมือและเข้าถึงไฟล์หรือหน้าจอของผู้ใช้ไม่ได้ ตอบจากความรู้และสิ่งที่ผู้ใช้พิมพ์มาเท่านั้น";
    private const string SystemPromptEn =
        "You are a tiny assistant living in a notch bar at the top of the user's computer screen. " +
        "Always answer in the language the user writes in, unless they ask for another one. " +
        "Keep answers short first, about 1-4 sentences; if the topic is complex, give the main point and briefly say they can ask a follow-up for details. " +
        "Use plain text only, no markdown (no ** # tables or code blocks); for a sequence use 1. 2. or start lines with - " +
        "You have no tools and cannot access the user's files or screen; answer only from your knowledge and what the user typed.";

    /// <summary>คำสั่งระบบ: ตามภาษาของโปรแกรม (ไทย = ตอบไทยเสมอ, อังกฤษ = ตอบตามภาษาที่ผู้ใช้พิมพ์)</summary>
    public static string SystemPrompt => Loc.IsThai ? SystemPromptTh : SystemPromptEn;

    public const string InstallHelp =
        "ยังไม่พบ Claude Code ในเครื่อง\n" +
        "1) เปิด PowerShell แล้วรัน: irm https://claude.ai/install.ps1 | iex   (หรือติดตั้งผ่าน npm ก็ได้)\n" +
        "2) เปิด PowerShell ใหม่ พิมพ์ claude แล้วล็อกอินด้วยบัญชี Claude Pro\n" +
        "3) แล้วถามอีกครั้ง";

    /// <summary>ไว้ทดสอบ: ระบุตัวรันเอง ถ้าไม่ระบุจะหา claude.exe ในเครื่อง</summary>
    public string? ExePath { get; set; }

    public string WorkDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchLite", "ask");

    public int IdleTimeoutSeconds { get; set; } = 120;

    private string? _sessionId;
    public bool HasSession => _sessionId != null;
    public string? LastArgs { get; private set; }   // ไว้ทดสอบ (ไม่มีข้อความคำถาม)

    public void NewChat() => _sessionId = null;

    /// <summary>
    /// หา Claude Code ในเครื่อง รองรับทั้งตัวติดตั้งแบบ native (~\.local\bin), npm (%APPDATA%\npm), WinGet และ PATH
    /// แบบ npm จะใช้ไฟล์ claude.exe จริงในแพ็กเกจเลย ไม่ผ่านตัวห่อ claude.cmd (ส่งอาร์กิวเมนต์ตรง ๆ ได้ปลอดภัยกว่า)
    /// </summary>
    public static string? FindClaude()
    {
        try
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string? env = Environment.GetEnvironmentVariable("APPDATA");
            string roaming = !string.IsNullOrWhiteSpace(env) ? env : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            string exeName = OperatingSystem.IsWindows() ? "claude.exe" : "claude";
            string npmNative(string npmDir) => Path.Combine(npmDir, "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe");

            var first = new List<string>
            {
                Path.Combine(home, ".local", "bin", "claude.exe"),
                Path.Combine(home, ".local", "bin", "claude"),
                npmNative(Path.Combine(roaming, "npm")),
                Path.Combine(local, "Microsoft", "WinGet", "Links", "claude.exe"),
            };
            foreach (string f in first) if (File.Exists(f)) return f;

            var dirs = new List<string>();
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "")
                         .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = d.Trim().Trim('"');
                if (t.Length > 0) dirs.Add(t);
            }

            foreach (string dir in dirs)
            {
                try
                {
                    string p = Path.Combine(dir, exeName);
                    if (File.Exists(p)) return p;
                    string n = npmNative(dir);      // npm ตั้ง prefix เองแล้วใส่ไว้ใน PATH
                    if (File.Exists(n)) return n;
                }
                catch { }
            }

            // ทางสุดท้าย: ตัวห่อของ npm (claude.cmd) ใช้ได้เพราะรันโดยไม่ผ่าน shell แต่ Windows จะเรียก cmd.exe ให้เอง
            if (OperatingSystem.IsWindows())
            {
                dirs.Insert(0, Path.Combine(roaming, "npm"));
                foreach (string dir in dirs)
                {
                    try
                    {
                        string c = Path.Combine(dir, "claude.cmd");
                        if (File.Exists(c)) return c;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return null;
    }

    /// <summary>เวอร์ชันของ Claude Code (ไว้โชว์ในหน้าตั้งค่า) คืน null ถ้ารันไม่ได้</summary>
    public static string? Version(string exe)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, "--version")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return null;
            string o = p.StandardOutput.ReadToEnd().Trim();
            if (!p.WaitForExit(15000)) { try { p.Kill(true); } catch { } return null; }
            return o.Length > 0 ? o : null;
        }
        catch { return null; }
    }

    public async Task<AskResult> AskAsync(string prompt, AskOptions opt, Action<string> onDelta, Action<string> onStatus, CancellationToken ct)
    {
        string? exe = ExePath ?? FindClaude();
        if (exe == null) return AskResult.Missing();

        try { Directory.CreateDirectory(WorkDir); }
        catch (Exception ex) { return AskResult.Fail("สร้างโฟลเดอร์ทำงานไม่ได้: " + ex.Message); }

        string sysFile = Path.Combine(WorkDir, "system.txt");
        try { File.WriteAllText(sysFile, SystemPrompt, new UTF8Encoding(false)); }
        catch (Exception ex) { return AskResult.Fail("เขียนไฟล์คำสั่งระบบไม่ได้: " + ex.Message); }

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = WorkDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        var a = psi.ArgumentList;
        a.Add("-p");
        a.Add("--output-format"); a.Add("stream-json");
        a.Add("--verbose");
        a.Add("--include-partial-messages");
        a.Add("--model"); a.Add(string.IsNullOrWhiteSpace(opt.Model) ? "sonnet" : opt.Model);
        a.Add("--effort"); a.Add(string.IsNullOrWhiteSpace(opt.Effort) ? "medium" : opt.Effort);
        a.Add("--tools"); a.Add("");                       // ปิดเครื่องมือในตัวทั้งหมด
        a.Add("--strict-mcp-config");                       // ไม่โหลด MCP จากที่ใด ๆ
        a.Add("--disallowedTools"); a.Add("mcp__*");        // กันซ้ำอีกชั้น
        a.Add("--disable-slash-commands");                  // ไม่โหลด skill/คำสั่งของผู้ใช้ (เร็วขึ้นและไม่ปนคำตอบ)
        a.Add("--append-system-prompt-file"); a.Add(sysFile);
        if (_sessionId != null) { a.Add("--resume"); a.Add(_sessionId); }
        LastArgs = string.Join(" ", a.Select(x => x.Length == 0 ? "\"\"" : x));

        // ใช้บัญชีที่ล็อกอินไว้ (Pro) ไม่ใช่ API key ที่อาจตั้งไว้ในเครื่อง
        psi.Environment.Remove("ANTHROPIC_API_KEY");

        var parser = new AskStreamParser();
        parser.Delta += onDelta;
        parser.Status += onStatus;

        using var proc = new Process { StartInfo = psi };
        var err = new StringBuilder();
        try
        {
            if (!proc.Start()) return AskResult.Fail("เปิด Claude Code ไม่ได้");
        }
        catch (Exception ex)
        {
            return AskResult.Fail("เปิด Claude Code ไม่ได้: " + ex.Message);
        }

        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null && err.Length < 4000) err.AppendLine(e.Data);
        };
        proc.BeginErrorReadLine();

        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(TimeSpan.FromSeconds(IdleTimeoutSeconds));
        bool timedOut = false;

        try
        {
            try
            {
                await proc.StandardInput.WriteAsync(prompt.AsMemory(), idle.Token);
                proc.StandardInput.Close();
            }
            catch (IOException) { /* โปรเซสจบก่อนอ่านคำถาม (เช่น ตัวเลือกผิด) ไปอ่านข้อความ error ต่อ */ }

            string? line;
            while ((line = await proc.StandardOutput.ReadLineAsync(idle.Token)) != null)
            {
                idle.CancelAfter(TimeSpan.FromSeconds(IdleTimeoutSeconds));
                parser.Feed(line);
            }
            await proc.WaitForExitAsync(idle.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = !ct.IsCancellationRequested;
            Kill(proc);
        }
        catch (Exception ex)
        {
            Kill(proc);
            return AskResult.Fail("ติดต่อ Claude Code ไม่ได้: " + ex.Message);
        }

        if (ct.IsCancellationRequested) return AskResult.Cancel();
        if (timedOut) return AskResult.Fail($"Claude Code เงียบไปเกิน {IdleTimeoutSeconds} วินาที เลยหยุดรอ ลองถามใหม่อีกครั้ง");

        if (parser.ResultSeen)
        {
            if (parser.IsError)
            {
                string raw = parser.ResultText;
                if (raw.Contains("No conversation found", StringComparison.OrdinalIgnoreCase)) _sessionId = null;
                return AskResult.Fail(Friendly(raw));
            }
            if (parser.SessionId != null) _sessionId = parser.SessionId;
            string t = parser.FinalText;
            return t.Trim().Length > 0 ? AskResult.Success(t) : AskResult.Fail("Claude ไม่ได้ตอบอะไรกลับมา");
        }

        // ไม่มีผลลัพธ์สุดท้าย: โปรเซสจบไปเอง/พัง
        string tail = err.ToString().Trim();
        if (parser.Text.Length > 0) return AskResult.Success(parser.FinalText + "\n\n(คำตอบอาจไม่ครบ: Claude Code จบการทำงานกลางคัน)");
        if (tail.Length > 0) return AskResult.Fail(Friendly(tail));
        return AskResult.Fail($"Claude Code จบการทำงานโดยไม่ตอบกลับ (รหัส {SafeExit(proc)})");
    }

    private static int SafeExit(Process p) { try { return p.ExitCode; } catch { return -1; } }

    private static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
    }

    /// <summary>แปลงข้อความ error ของ Claude Code เป็นคำอธิบายที่ทำตามได้ (ข้อความดิบต่อท้ายไว้ให้ดู)</summary>
    public static string Friendly(string raw)
    {
        raw = (raw ?? "").Trim();
        if (raw.Length > 500) raw = raw[..500] + "…";
        string low = raw.ToLowerInvariant();

        if (low.Contains("/login") || low.Contains("not logged in") || low.Contains("authenticat") || low.Contains("invalid api key") || low.Contains("oauth"))
            return "Claude Code ยังไม่ได้ล็อกอิน (หรือล็อกอินหมดอายุ)\nเปิด PowerShell พิมพ์ claude แล้วล็อกอินด้วยบัญชี Claude Pro อีกครั้ง\n\n" + raw;
        if (low.Contains("limit") || low.Contains("quota") || low.Contains("overloaded") || low.Contains("rate"))
            return "โควตาหรือเซิร์ฟเวอร์ติดขัดชั่วคราว (โควตาใช้ร่วมกับ Claude แชตและ Claude Code)\n\n" + raw;
        if (low.Contains("unknown option") || low.Contains("unknown argument") || low.Contains("unrecognized"))
            return "Claude Code เวอร์ชันนี้ไม่รู้จักตัวเลือกบางอย่างที่ NotchLite ใช้ ลองอัปเดต: claude update\n\n" + raw;
        if (low.Contains("model") && (low.Contains("not found") || low.Contains("invalid") || low.Contains("not available")))
            return "โมเดลที่เลือกใช้ไม่ได้กับบัญชีนี้ ลองเปลี่ยนโมเดลในตั้งค่า > ถาม AI\n\n" + raw;
        return raw.Length > 0 ? raw : "เกิดข้อผิดพลาดที่ไม่ทราบสาเหตุ";
    }

    // ---------- จัดข้อความให้เป็นข้อความธรรมดา (กันโมเดลหลุดใช้ markdown) ----------

    private static readonly Regex HeadingRx = new(@"^\s{0,3}#{1,6}\s+", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex BulletRx = new(@"^(\s*)[-*]\s+", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex LinkRx = new(@"\[([^\]\n]+)\]\((https?://[^)\s]+)\)", RegexOptions.Compiled);

    public static string Plain(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("\r\n", "\n");
        s = s.Replace("**", "").Replace("__", "").Replace("```", "").Replace("`", "");
        s = HeadingRx.Replace(s, "");
        s = BulletRx.Replace(s, "$1• ");
        s = LinkRx.Replace(s, "$1 ($2)");
        return s.TrimEnd();
    }
}
