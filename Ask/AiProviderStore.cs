using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NotchLite;

/// <summary>เก็บรายการผู้ให้บริการ AI ที่ผู้ใช้เพิ่มเอง (ai-providers.json) คีย์ถูกเข้ารหัสด้วย Windows DPAPI (ผูกกับบัญชี Windows นี้)
/// ถ้าเข้ารหัสไม่ได้จะไม่ยอมเก็บคีย์ (ไม่มีทางหลุดไปเป็นข้อความเปล่าในไฟล์)</summary>
internal sealed class AiProviderStore
{
    private sealed class FileModel { public List<AiProvider> Providers { get; set; } = new(); }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly string _path;
    private readonly Func<string, string?> _protect;
    private readonly Func<string?, string?> _unprotect;
    private FileModel _m = new();

    public event Action? Changed;

    public AiProviderStore(string dataDir, Func<string, string?>? protect = null, Func<string?, string?>? unprotect = null)
    {
        _path = Path.Combine(dataDir, "ai-providers.json");
        _protect = protect ?? Dpapi.Protect;
        _unprotect = unprotect ?? Dpapi.Unprotect;
        try
        {
            if (File.Exists(_path)) _m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path)) ?? new FileModel();
        }
        catch { _m = new FileModel(); }
        _m.Providers.RemoveAll(p => string.IsNullOrEmpty(p.Id) || !AiKind.Valid(p.Kind));
    }

    public IReadOnlyList<AiProvider> Providers => _m.Providers;
    public AiProvider? Find(string? id) => string.IsNullOrEmpty(id) ? null : _m.Providers.FirstOrDefault(p => p.Id == id);
    public bool HasKey(AiProvider p) => !string.IsNullOrEmpty(p.KeyProtected);
    public string? GetKey(AiProvider p) => string.IsNullOrEmpty(p.KeyProtected) ? null : _unprotect(p.KeyProtected);

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_m, JsonOpts));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
        Changed?.Invoke();
    }

    /// <summary>เพิ่ม/แก้เจ้าหนึ่ง  newKey = null ให้คงคีย์เดิม  คืนข้อความ error หรือ null ถ้าสำเร็จ</summary>
    public string? Upsert(AiProvider draft, string? newKey)
    {
        var existing = Find(draft.Id);
        string? cleaned = newKey == null ? null : AiLogic.CleanKey(newKey);
        string? protectedKey = existing?.KeyProtected;
        if (!string.IsNullOrEmpty(cleaned))
        {
            protectedKey = _protect(cleaned);
            if (protectedKey == null) return PureLoc.T("เข้ารหัสคีย์ด้วย Windows ไม่ได้ เลยไม่เก็บคีย์ (ไม่เก็บเป็นข้อความเปล่า)", "Windows could not encrypt the key, so it was not saved (it is never stored as plain text)");
        }
        var candidate = new AiProvider
        {
            Id = string.IsNullOrEmpty(draft.Id) ? Guid.NewGuid().ToString("N").Substring(0, 10) : draft.Id,
            Name = draft.Name.Trim().Length > AiLogic.MaxNameLen ? draft.Name.Trim().Substring(0, AiLogic.MaxNameLen) : draft.Name.Trim(),
            Kind = draft.Kind,
            BaseUrl = AiLogic.TryNormalizeBaseUrl(draft.BaseUrl, out string nb, out _) ? nb : draft.BaseUrl.Trim(),
            Model = draft.Model.Trim(),
            NeedsKey = draft.NeedsKey,
            KeyProtected = protectedKey,
        };
        string? err = AiLogic.Validate(candidate, !string.IsNullOrEmpty(protectedKey));
        if (err != null) return err;
        if (!candidate.NeedsKey && string.IsNullOrEmpty(cleaned)) { /* เจ้าในเครื่อง: ไม่มีคีย์ก็ได้ */ }

        if (existing == null) _m.Providers.Add(candidate);
        else _m.Providers[_m.Providers.IndexOf(existing)] = candidate;
        draft.Id = candidate.Id;
        Save();
        return null;
    }

    public void Remove(string id)
    {
        if (_m.Providers.RemoveAll(p => p.Id == id) > 0) Save();
    }
}
