using System;

namespace NotchLite;

/// <summary>เลือกข้อความไทย/อังกฤษสำหรับไฟล์ตรรกะล้วน ๆ (ไม่แตะ WPF) โปรแกรมหลักตั้ง Thai ให้ตามภาษาที่เลือก ค่าเริ่มต้น = ไทย</summary>
internal static class PureLoc
{
    public static Func<bool> Thai = () => true;
    public static string T(string th, string en) => Thai() ? th : en;
}
