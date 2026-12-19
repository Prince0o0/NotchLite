using System;
using System.Runtime.InteropServices;
using System.Text;

namespace NotchLite;

/// <summary>เข้ารหัสข้อความด้วย Windows DPAPI (ผูกกับบัญชีผู้ใช้ Windows ของเครื่องนี้) ใช้เก็บลิงก์ลับ/คีย์ API ไม่ให้เป็นข้อความเปล่าในไฟล์
/// เรียก crypt32 ตรง ๆ จึงไม่ต้องพึ่งแพ็กเกจเพิ่ม  ไฟล์ที่ถูกคัดลอกไปเครื่อง/บัญชีอื่นจะถอดรหัสไม่ได้</summary>
internal static class Dpapi
{
    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NotchLite/v1");

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    /// <summary>คืน base64 ของข้อมูลที่เข้ารหัสแล้ว (ล้มเหลว = null)</summary>
    public static string? Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        try
        {
            byte[]? res = Run(Encoding.UTF8.GetBytes(plain), protect: true);
            return res == null ? null : Convert.ToBase64String(res);
        }
        catch { return null; }
    }

    /// <summary>ถอดรหัสจาก base64 (ผิดบัญชี/ไฟล์เสีย = null)</summary>
    public static string? Unprotect(string? b64)
    {
        if (string.IsNullOrEmpty(b64)) return null;
        try
        {
            byte[]? res = Run(Convert.FromBase64String(b64), protect: false);
            return res == null ? null : Encoding.UTF8.GetString(res);
        }
        catch { return null; }
    }

    private static byte[]? Run(byte[] input, bool protect)
    {
        var inBlob = new DataBlob(); var entBlob = new DataBlob(); var outBlob = new DataBlob();
        IntPtr pin = IntPtr.Zero, pent = IntPtr.Zero;
        try
        {
            pin = Marshal.AllocHGlobal(input.Length);
            Marshal.Copy(input, 0, pin, input.Length);
            inBlob.cbData = input.Length; inBlob.pbData = pin;
            pent = Marshal.AllocHGlobal(Entropy.Length);
            Marshal.Copy(Entropy, 0, pent, Entropy.Length);
            entBlob.cbData = Entropy.Length; entBlob.pbData = pent;

            bool ok = protect
                ? CryptProtectData(ref inBlob, null, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob);
            if (!ok || outBlob.pbData == IntPtr.Zero) return null;
            var res = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, res, 0, res.Length);
            return res;
        }
        finally
        {
            if (pin != IntPtr.Zero) Marshal.FreeHGlobal(pin);
            if (pent != IntPtr.Zero) Marshal.FreeHGlobal(pent);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }
}
