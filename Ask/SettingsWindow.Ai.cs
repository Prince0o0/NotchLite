using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace NotchLite;

// ตั้งค่า > ถาม AI: เพิ่ม/แก้/ลบ AI เจ้าอื่น (OpenAI, Anthropic API, Gemini, OpenRouter, Ollama หรือเจ้าที่ใช้รูปแบบ OpenAI) ด้วยคีย์ของผู้ใช้เอง
// คีย์เข้ารหัสด้วย Windows DPAPI ตอนบันทึก และไม่เคยโชว์กลับ (เห็นแค่ท้าย 4 ตัว)  ตรรกะอยู่ใน AiModels.cs / AiProviderStore.cs
public partial class SettingsWindow
{
    private AiProvider? _aiDraft;
    private bool _aiDraftNew;
    private string _aiHint = "";
    private TextBlock? _aiNoteTb;
    private bool _aiTesting;

    private static AiProviderStore AiStore => AiProviders.Store;

    private TextBox AiField(string text, double width, string? tip = null)
    {
        var box = new TextBox
        {
            Text = text, MinWidth = width, FontSize = 13, Padding = new Thickness(9, 6, 9, 6), Foreground = ThemeManager.Text, CaretBrush = ThemeManager.Text,
            Background = SegBg, BorderThickness = new Thickness(1), BorderBrush = DividerBrush, VerticalContentAlignment = VerticalAlignment.Center,
        };
        if (tip != null) box.ToolTip = tip;
        return box;
    }

    private StackPanel AiLabeled(string label, UIElement field)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        p.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = SubtleText, Margin = new Thickness(0, 0, 0, 3) });
        p.Children.Add(field);
        return p;
    }

    private void BuildAiProviders()
    {
        Group(Loc.T("AI เจ้าอื่น (ใช้คีย์ API ของคุณเอง)", "Other AI providers (use your own API key)"));
        GroupLabel(Loc.T("ข้อความส่งตรงจากเครื่องคุณถึงเจ้าที่เลือกเท่านั้น คีย์เข้ารหัสด้วย Windows ไม่เก็บเป็นข้อความเปล่า", "Messages go straight from your PC to the chosen provider. Keys are encrypted by Windows, never stored as plain text."));

        string active = S.AiActive ?? "";
        bool claudeActive = AiProviders.Active() == null;
        Row("Claude Code (ในเครื่อง)", Loc.T("ใช้บัญชี Claude Pro ผ่าน Claude Code ไม่ต้องใช้คีย์", "Uses your Claude Pro account through Claude Code; no key needed"),
            claudeActive ? Label(Loc.T("● ใช้อยู่", "● In use")) : Button(Loc.T("ใช้เจ้านี้", "Use this one"), () => { S.AiActive = ""; AppSettings.Save(); Refresh(); }));

        foreach (var p in AiStore.Providers.ToList())
        {
            var prov = p;
            bool on = prov.Id == active;
            string host = "";
            try { host = new Uri(prov.BaseUrl).Host; } catch { }
            string keyInfo = !prov.NeedsKey ? Loc.T("ไม่ต้องใช้คีย์", "No key needed") : AiStore.HasKey(prov) ? Loc.T("คีย์บันทึกแล้ว", "Key saved") : Loc.T("ยังไม่มีคีย์", "No key yet");
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            if (on) btns.Children.Add(Label(Loc.T("● ใช้อยู่  ", "● In use  ")));
            else btns.Children.Add(Button(Loc.T("ใช้เจ้านี้", "Use this one"), () => { S.AiActive = prov.Id; AppSettings.Save(); Refresh(); }));
            var edit = Button(Loc.T("แก้ไข", "Edit"), () => { _aiDraft = Clone(prov); _aiDraftNew = false; _aiHint = ""; Refresh(); });
            edit.Margin = new Thickness(6, 0, 0, 0);
            btns.Children.Add(edit);
            var del = Button(Loc.T("ลบ", "Delete"), () =>
            {
                if (!Confirm(Loc.T($"ลบ \"{prov.Name}\" และคีย์ที่บันทึกไว้?", $"Delete \"{prov.Name}\" and its saved key?"))) return;
                AiStore.Remove(prov.Id);
                if (S.AiActive == prov.Id) { S.AiActive = ""; AppSettings.Save(); }
                if (_aiDraft?.Id == prov.Id) _aiDraft = null;
                Refresh();
            });
            del.Margin = new Thickness(6, 0, 0, 0);
            btns.Children.Add(del);
            Row(prov.Name, $"{AiKind.Label(prov.Kind)} · {prov.Model} · {host} · {keyInfo}", btns);
        }

        var presets = new WrapPanel();
        foreach (var ps in AiPresets.All)
        {
            var preset = ps;
            var b = Button(preset.Label, () =>
            {
                _aiDraft = new AiProvider { Name = preset.Name, Kind = preset.Kind, BaseUrl = preset.BaseUrl, Model = preset.Model, NeedsKey = preset.NeedsKey };
                _aiDraftNew = true;
                _aiHint = preset.KeyHint;
                Refresh();
            });
            b.Margin = new Thickness(0, 0, 6, 6);
            presets.Children.Add(b);
        }
        RowFull(Loc.T("เพิ่ม AI เจ้าใหม่", "Add a new AI provider"), Loc.T("เลือกเจ้า แล้วใส่คีย์ (ระบบใส่ URL และโมเดลตั้งต้นให้)", "Pick a provider, then enter your key (URL and a starting model are filled in)"), presets);

        if (_aiDraft != null) BuildAiEditor(_aiDraft);
    }

    private static AiProvider Clone(AiProvider p) => new()
    {
        Id = p.Id, Name = p.Name, Kind = p.Kind, BaseUrl = p.BaseUrl, Model = p.Model, NeedsKey = p.NeedsKey, KeyProtected = p.KeyProtected,
    };

    private void BuildAiEditor(AiProvider d)
    {
        var col = new StackPanel();

        var name = AiField(d.Name, 260);
        name.TextChanged += (_, _) => d.Name = name.Text;
        col.Children.Add(AiLabeled(Loc.T("ชื่อที่แสดง", "Display name"), name));

        var seg = Segmented(new[] { "OpenAI-compatible", "Anthropic", "Gemini" },
            () => d.Kind == AiKind.Anthropic ? 1 : d.Kind == AiKind.Gemini ? 2 : 0,
            i => d.Kind = i == 1 ? AiKind.Anthropic : i == 2 ? AiKind.Gemini : AiKind.OpenAi, width: 330);
        seg.HorizontalAlignment = HorizontalAlignment.Left;
        col.Children.Add(AiLabeled(Loc.T("รูปแบบ API (ส่วนใหญ่ใช้แบบ OpenAI)", "API format (most use the OpenAI format)"), seg));

        var url = AiField(d.BaseUrl, 360, Loc.T("เช่น https://api.openai.com/v1", "e.g. https://api.openai.com/v1"));
        url.TextChanged += (_, _) => d.BaseUrl = url.Text;
        col.Children.Add(AiLabeled(Loc.T("Base URL (ต้องเป็น https:// ยกเว้นเครื่องตัวเอง/วงในบ้าน)", "Base URL (must be https:// except for this PC / home network)"), url));

        var model = AiField(d.Model, 260);
        model.TextChanged += (_, _) => d.Model = model.Text;
        col.Children.Add(AiLabeled(Loc.T("ชื่อโมเดล", "Model name"), model));

        var needs = Toggle(() => d.NeedsKey, v => d.NeedsKey = v);
        var needRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        needRow.Children.Add(needs);
        needRow.Children.Add(new TextBlock { Text = Loc.T("  ต้องใช้คีย์ API (ปิดสำหรับ AI ในเครื่อง เช่น Ollama)", "  Needs an API key (turn off for local AI such as Ollama)"), Foreground = SubtleText, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        col.Children.Add(needRow);

        var existing = _aiDraftNew ? null : AiStore.Find(d.Id);
        string? oldKey = existing != null ? AiStore.GetKey(existing) : null;
        var pwd = new PasswordBox
        {
            MinWidth = 360, FontSize = 13, Padding = new Thickness(9, 6, 9, 6), Foreground = ThemeManager.Text, CaretBrush = ThemeManager.Text,
            Background = SegBg, BorderThickness = new Thickness(1), BorderBrush = DividerBrush, VerticalContentAlignment = VerticalAlignment.Center,
            MaxLength = 400,
        };
        string keyLabel = existing != null && AiStore.HasKey(existing)
            ? Loc.T("คีย์ API (บันทึกไว้แล้ว ", "API key (saved: ") + (oldKey != null ? AiLogic.MaskKey(oldKey) : Loc.T("แต่ถอดรหัสไม่ได้", "but cannot be decrypted")) + Loc.T(" เว้นว่าง = ใช้คีย์เดิม)", "; leave blank to keep it)")
            : Loc.T("คีย์ API", "API key") + (_aiHint.Length > 0 ? "  —  " + _aiHint : "");
        col.Children.Add(AiLabeled(keyLabel, pwd));

        _aiNoteTb = new TextBlock { FontSize = 11.5, Foreground = SubtleText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
        col.Children.Add(_aiNoteTb);

        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var save = Button(_aiDraftNew ? Loc.T("เพิ่มและใช้เจ้านี้", "Add and use") : Loc.T("บันทึก", "Save"), () =>
        {
            string? err = AiStore.Upsert(d, pwd.Password.Length > 0 ? pwd.Password : null);
            if (err != null) { SetAiNote(err, true); return; }
            if (_aiDraftNew) { S.AiActive = d.Id; AppSettings.Save(); }
            _aiDraft = null;
            Refresh();
        });
        var test = Button(_aiTesting ? Loc.T("กำลังทดสอบ…", "Testing…") : Loc.T("ทดสอบ", "Test"), () =>
        {
            if (_aiTesting) return;
            string k = AiLogic.CleanKey(pwd.Password);
            if (k.Length == 0) k = oldKey ?? "";
            string? err = AiLogic.Validate(d, k.Length > 0 || !d.NeedsKey);
            if (err != null) { SetAiNote(err, true); return; }
            RunAiTest(Clone(d), k.Length > 0 ? k : null);
        });
        var cancel = Button(Loc.T("ยกเลิก", "Cancel"), () => { _aiDraft = null; Refresh(); });
        test.Margin = new Thickness(8, 0, 0, 0);
        cancel.Margin = new Thickness(8, 0, 0, 0);
        btns.Children.Add(save);
        btns.Children.Add(test);
        btns.Children.Add(cancel);
        col.Children.Add(btns);

        RowFull(_aiDraftNew ? Loc.T("เพิ่ม: ", "Add: ") + d.Name : Loc.T("แก้ไข: ", "Edit: ") + d.Name, Loc.T("ปุ่ม ทดสอบ จะส่งคำถามสั้น ๆ เพื่อเช็กว่าคีย์ โมเดล และ URL ใช้ได้", "Test sends one short question to check the key, model and URL"), col);
    }

    private void SetAiNote(string text, bool error)
    {
        if (_aiNoteTb == null) return;
        _aiNoteTb.Text = text;
        _aiNoteTb.Foreground = error ? System.Windows.Media.Brushes.OrangeRed : SubtleText;
    }

    private void RunAiTest(AiProvider p, string? key)
    {
        _aiTesting = true;
        SetAiNote(Loc.T("กำลังส่งคำถามทดสอบไปที่ ", "Sending a test question to ") + p.Name + "…", false);
        var tb = _aiNoteTb;
        _ = Task.Run(async () =>
        {
            AskResult r;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            try { r = await new AiService { IdleTimeoutSeconds = 30 }.AskAsync(p, key, new List<AiMsg> { new("user", Loc.T("ตอบสั้น ๆ ว่า OK", "Reply with just OK")) }, _ => { }, _ => { }, cts.Token); }
            catch (Exception ex) { r = AskResult.Fail(ex.GetType().Name); }
            await Dispatcher.InvokeAsync(() =>
            {
                _aiTesting = false;
                if (!ReferenceEquals(tb, _aiNoteTb)) return;   // ปิดฟอร์มไปแล้ว
                if (r.Ok)
                {
                    string t = AskService.Plain(r.Text).Replace('\n', ' ').Trim();
                    SetAiNote(Loc.T("ใช้ได้ ✓ ตอบกลับว่า: ", "Works ✓ Reply: ") + (t.Length > 80 ? t.Substring(0, 80) + "…" : t), false);
                }
                else SetAiNote(r.Cancelled ? Loc.T("หมดเวลา", "Timed out") : r.Error, true);
            });
        });
    }
}
