using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace NotchLite;

/// <summary>สิ่งที่จะแชร์: ไฟล์ (ถ้ามี) หรือลิงก์ หรือข้อความ อย่างใดอย่างหนึ่ง</summary>
internal sealed class ShareContent
{
    public string Title { get; set; } = "NotchLite";
    public string? Text { get; set; }
    public Uri? Link { get; set; }
    public List<string> Files { get; } = new();
}

/// <summary>
/// เปิดหน้าต่างแชร์ของ Windows (Nearby Share, อีเมล, Teams ฯลฯ)
/// notch ไม่รับโฟกัสตามปกติ จึงใช้หน้าต่างช่วยเล็กจิ๋วโปร่งใสที่เคอร์เซอร์เป็นตัวยึดให้หน้าต่างแชร์
/// </summary>
internal static class WinShare
{
    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow(IntPtr appWindow);
    }

    private static readonly Guid DataTransferManagerIid = new("a5caee9b-8708-49d1-8d36-67d25a8da00c");

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWL(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWL(IntPtr h, int i, int v);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private static Window? _host;
    private static IntPtr _hostHwnd;
    private static ShareContent? _content;
    private static bool _hooked;

    /// <summary>เปิดหน้าต่างแชร์ คืน true ถ้าเปิดได้ (error = เหตุผลสั้น ๆ ถ้าไม่ได้)</summary>
    public static bool Show(ShareContent content, out string? error)
    {
        error = null;
        try
        {
            if (content.Files.Count == 0 && content.Link == null && string.IsNullOrEmpty(content.Text))
            {
                error = Loc.T("ไม่มีอะไรให้แชร์", "Nothing to share");
                return false;
            }
            _content = content;

            var host = EnsureHost();
            if (GetCursorPos(out var cp))
                SetWindowPos(_hostHwnd, new IntPtr(-1), cp.X, cp.Y, 1, 1, 0x0010 | 0x0040);   // NOACTIVATE | SHOWWINDOW
            host.Activate();

            var interop = DataTransferManager.As<IDataTransferManagerInterop>();
            var iid = DataTransferManagerIid;
            IntPtr abi = interop.GetForWindow(_hostHwnd, ref iid);
            var dtm = WinRT.MarshalInterface<DataTransferManager>.FromAbi(abi);
            if (!_hooked)
            {
                dtm.DataRequested += OnDataRequested;
                _hooked = true;
            }
            interop.ShowShareUIForWindow(_hostHwnd);
            return true;
        }
        catch (Exception ex)
        {
            error = Loc.T("เปิดหน้าต่างแชร์ไม่ได้", "Couldn't open the share window");
            try { File.AppendAllText(App.LogPath, $"{DateTime.Now:s} WinShare: {ex.GetType().Name} {ex.Message}\n"); } catch { }
            return false;
        }
    }

    private static Window EnsureHost()
    {
        if (_host != null) return _host;
        var w = new Window
        {
            Width = 1, Height = 1, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -100, Top = -100,
        };
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            SetWL(h, GWL_EXSTYLE, GetWL(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);
        };
        w.Show();
        _host = w;
        _hostHwnd = new WindowInteropHelper(w).EnsureHandle();
        return w;
    }

    private static async void OnDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
    {
        var c = _content;
        if (c == null) return;
        var deferral = args.Request.GetDeferral();
        try
        {
            var data = args.Request.Data;
            data.Properties.Title = string.IsNullOrWhiteSpace(c.Title) ? "NotchLite" : c.Title;

            if (c.Files.Count > 0)
            {
                var items = new List<IStorageItem>();
                foreach (var path in c.Files)
                {
                    try { items.Add(await StorageFile.GetFileFromPathAsync(path)); }
                    catch
                    {
                        try { items.Add(await StorageFolder.GetFolderFromPathAsync(path)); } catch { }
                    }
                }
                if (items.Count == 0) { args.Request.FailWithDisplayText(Loc.T("ไม่พบไฟล์ต้นทาง", "The source file wasn't found")); return; }
                data.SetStorageItems(items);
            }
            else if (c.Link != null)
            {
                data.SetWebLink(c.Link);
            }
            else if (!string.IsNullOrEmpty(c.Text))
            {
                data.SetText(c.Text);
            }
        }
        catch
        {
            try { args.Request.FailWithDisplayText(Loc.T("แชร์ไม่สำเร็จ", "Share failed")); } catch { }
        }
        finally { deferral.Complete(); }
    }
}
