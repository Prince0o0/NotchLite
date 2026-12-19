using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace NotchLite;

internal sealed class AskTurn
{
    public string Question { get; init; } = "";
    public StringBuilder Answer { get; } = new();
    public string? Error { get; set; }
    public bool Done { get; set; }
    public bool Cancelled { get; set; }

    /// <summary>คำตอบที่จัดเป็นข้อความธรรมดาแล้ว</summary>
    public string AnswerText => AskService.Plain(Answer.ToString());
}

/// <summary>
/// บทสนทนากับ AI หนึ่งแชต (ใช้ร่วมกันระหว่างแท็บใน notch กับหน้าต่างใหญ่)
/// ทุกอีเวนต์ยิงบน UI thread ส่งข้อความไปเฉพาะตอนผู้ใช้เรียก Ask() เท่านั้น
/// </summary>
internal sealed class AskChat
{
    private static AppSettings S => AppSettings.Current;

    private readonly Dispatcher _ui;
    private readonly AskService _svc = new();
    private readonly AiService _ai = new();
    private CancellationTokenSource? _cts;

    public List<AskTurn> Turns { get; } = new();
    public bool Busy { get; private set; }
    public string Status { get; private set; } = "";

    public event Action? Changed;
    public event Action<AskTurn>? TurnFinished;   // ตอบสำเร็จ

    public AskChat(Dispatcher ui) => _ui = ui;

    public bool Ask(string question)
    {
        question = (question ?? "").Trim();
        if (Busy || question.Length == 0) return false;

        var turn = new AskTurn { Question = question };
        Turns.Add(turn);
        Busy = true;
        Status = Loc.T("กำลังคิด…", "Thinking…");
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var opt = new AskOptions(S.AskModel, S.AskEffort);

        // เจ้าที่เลือก (ไม่ใช่ Claude Code ในเครื่อง): ส่งประวัติแชตนี้ไปให้เจ้านั้น (ถอดรหัสคีย์ตอนนี้ บน UI thread ก่อนเข้า Task)
        AiProvider? prov = null; string? key = null; List<AiMsg>? hist = null;
        try
        {
            prov = AiProviders.Active();
            if (prov != null)
            {
                key = AiProviders.Store.GetKey(prov);
                hist = new List<AiMsg>();
                foreach (var t in Turns)
                {
                    if (ReferenceEquals(t, turn)) break;
                    if (t.Done && t.Answer.Length > 0) { hist.Add(new AiMsg("user", t.Question)); hist.Add(new AiMsg("assistant", t.Answer.ToString())); }
                }
                hist.Add(new AiMsg("user", question));
            }
        }
        catch { prov = null; }
        Changed?.Invoke();

        _ = Task.Run(async () =>
        {
            AskResult r;
            try
            {
                Action<string> onDelta = d => _ui.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    turn.Answer.Append(d);
                    Status = "";
                    Changed?.Invoke();
                }));
                Action<string> onStatus = st => _ui.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    if (turn.Answer.Length == 0) { Status = st; Changed?.Invoke(); }
                }));
                r = prov != null && hist != null
                    ? await _ai.AskAsync(prov, key, hist, onDelta, onStatus, ct)
                    : await _svc.AskAsync(question, opt, onDelta, onStatus, ct);
            }
            catch (Exception ex)
            {
                r = AskResult.Fail(Loc.T("ผิดพลาด: ", "Error: ") + ex.Message);
            }
            _ = _ui.BeginInvoke(DispatcherPriority.Normal, new Action(() => Finish(turn, r)));
        });
        return true;
    }

    private void Finish(AskTurn turn, AskResult r)
    {
        Busy = false;
        Status = "";
        if (r.Ok)
        {
            turn.Answer.Clear();
            turn.Answer.Append(r.Text);   // ใช้ข้อความสุดท้ายที่ครบ แทนที่ที่ต่อมาทีละชิ้น
            turn.Done = true;
        }
        else if (r.Cancelled) turn.Cancelled = true;
        else turn.Error = r.Error;

        Changed?.Invoke();
        if (r.Ok) TurnFinished?.Invoke(turn);
    }

    public void Cancel() { try { _cts?.Cancel(); } catch { } }

    public void NewChat()
    {
        if (Busy) Cancel();
        Turns.Clear();
        _svc.NewChat();
        Status = "";
        Changed?.Invoke();
    }

    /// <summary>คำตอบสุดท้ายที่ตอบสำเร็จ (ไว้ปุ่มคัดลอก) ว่างถ้ายังไม่มี</summary>
    public string LastAnswer()
    {
        var t = Turns.LastOrDefault(x => x.Done);
        return t?.AnswerText ?? "";
    }
}
