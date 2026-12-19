namespace NotchLite;

/// <summary>ตัวถือร่วมของแอป: ที่เก็บผู้ให้บริการ + เจ้าที่เลือกใช้ตอนนี้ (AppSettings.AiActive, ว่าง = Claude Code ในเครื่อง)</summary>
internal static class AiProviders
{
    private static AiProviderStore? _store;
    public static AiProviderStore Store => _store ??= new AiProviderStore(AppSettings.DataDir);

    /// <summary>เจ้าที่เลือกอยู่ (null = Claude Code ในเครื่อง หรือเจ้าที่เลือกไว้ถูกลบไปแล้ว)</summary>
    public static AiProvider? Active()
    {
        string id = AppSettings.Current.AiActive;
        return string.IsNullOrEmpty(id) ? null : Store.Find(id);
    }
}
