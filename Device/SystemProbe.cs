using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace NotchLite;

/// <summary>
/// อ่านค่าเครื่องแบบครั้งเดียว (ไม่มีสถานะ) ใช้ร่วมกันระหว่างหน้าระบบ (อ่านทุกวินาที) กับตัวเตือนเบื้องหลัง (อ่านนาน ๆ ครั้ง)
/// ไม่ใช้สิทธิ์ผู้ดูแล ไม่ส่งข้อมูลออกไปไหน
/// </summary>
internal static class SystemProbe
{
    // ---------- RAM ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    public static (double pct, double used, double total) ReadRam()
    {
        try
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return (0, 0, 0);
            double total = m.ullTotalPhys, avail = m.ullAvailPhys;
            double used = Math.Max(0, total - avail);
            return (used * 100.0 / total, used, total);
        }
        catch { return (0, 0, 0); }
    }

    // ---------- เครือข่าย ----------
    /// <summary>ไบต์รับ/ส่งรวมของการ์ดเครือข่ายจริงที่ต่ออยู่ (ไม่นับเสมือน/อุโมงค์/loopback) คืน false ถ้าอ่านไม่ได้</summary>
    public static bool ReadNetTotals(out long rx, out long tx)
    {
        rx = 0; tx = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                if (SystemStatsModel.IgnoreAdapter(ni.Name, ni.Description)) continue;
                try
                {
                    var st = ni.GetIPStatistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
                catch { }
            }
            return true;
        }
        catch { return false; }
    }

    // ---------- GPU (NVIDIA ผ่าน nvidia-smi ที่มากับไดรเวอร์) ----------
    private static string? _smiPath;
    private static bool _smiSearched;

    private static string? FindSmi()
    {
        if (_smiSearched) return _smiPath;
        _smiSearched = true;
        try
        {
            var cands = new List<string>
            {
                Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
            };
            // ไม่ค้นตาม PATH: รันเฉพาะไฟล์ที่ไดรเวอร์ NVIDIA ติดตั้งไว้ในที่มาตรฐานของ Windows
            _smiPath = cands.FirstOrDefault(File.Exists);
        }
        catch { }
        return _smiPath;
    }

    /// <summary>คืนข้อมูลการ์ดจอ หรือ null พร้อมเหตุผลใน note</summary>
    public static GpuInfo? QueryGpu(out string note)
    {
        note = "";
        try
        {
            string? exe = FindSmi();
            if (exe == null)
            {
                note = Loc.T("ไม่พบ nvidia-smi (โปรแกรมนี้อ่านได้เฉพาะการ์ด NVIDIA ที่ลงไดรเวอร์แล้ว)", "nvidia-smi not found (only NVIDIA cards with the driver installed can be read)");
                return null;
            }

            var psi = new ProcessStartInfo(exe,
                "--query-gpu=name,utilization.gpu,temperature.gpu,memory.used,memory.total --format=csv,noheader,nounits")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p == null) { note = Loc.T("เปิด nvidia-smi ไม่ได้", "Could not start nvidia-smi"); return null; }
            var outTask = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(4000))
            {
                try { p.Kill(true); } catch { }
                note = Loc.T("nvidia-smi ตอบช้าเกินไป", "nvidia-smi took too long to answer");
                return null;
            }
            string text = outTask.Wait(1000) ? outTask.Result : "";
            var info = SystemStatsModel.ParseNvidiaSmi(text);
            if (info == null) note = Loc.T("อ่านค่าจาก nvidia-smi ไม่ได้", "Could not read values from nvidia-smi");
            return info;
        }
        catch (Exception ex)
        {
            note = Loc.T("อ่านค่า GPU ไม่ได้: ", "Could not read the GPU: ") + ex.Message;
            return null;
        }
    }

    // ---------- อุณหภูมิ (โซนความร้อน ACPI ผ่าน WMI) ----------
    public static double? QueryAcpiTemp(out string note)
    {
        note = "";
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\CIMV2", "SELECT Name, Temperature, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            double? best = null;
            int zones = 0;
            foreach (System.Management.ManagementBaseObject o in searcher.Get())
            {
                zones++;
                double? hp = o["HighPrecisionTemperature"] is null ? null : Convert.ToDouble(o["HighPrecisionTemperature"]);
                double? k = o["Temperature"] is null ? null : Convert.ToDouble(o["Temperature"]);
                double? c = SystemStatsModel.ThermalToCelsius(hp, k);
                if (c != null && (best == null || c > best)) best = c;
            }
            note = best != null ? ""
                : zones == 0 ? Loc.T("เครื่องนี้ไม่เปิดข้อมูลโซนความร้อนให้อ่านโดยไม่ใช้สิทธิ์ผู้ดูแล", "This PC does not expose thermal zones without administrator rights")
                : Loc.T("โซนความร้อนของเครื่องนี้ไม่ได้รายงานอุณหภูมิที่ใช้ได้", "This PC's thermal zones report no usable temperature");
            return best;
        }
        catch
        {
            note = Loc.T("อ่านอุณหภูมิ CPU ไม่ได้ (ต้องใช้สิทธิ์ผู้ดูแลหรือโปรแกรมอ่านเฉพาะรุ่น)", "Could not read the CPU temperature (needs administrator rights or a model-specific tool)");
            return null;
        }
    }
}
