using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace NotchLite;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private bool _errorShown;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);
    private const int ASFW_ANY = -1;

    public static string LogPath
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchLite");
            try { Directory.CreateDirectory(dir); } catch { }
            return Path.Combine(dir, "error.log");
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // จับ error ทุกชนิด: เขียนลง error.log และเด้งข้อความ (ไม่ปล่อยให้พังเงียบ ๆ)
        DispatcherUnhandledException += (_, ev) =>
        {
            ReportError("DispatcherUnhandledException", ev.Exception);
            ev.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
            ReportError("UnhandledException", ev.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ev) =>
        {
            try { File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] UnobservedTask: {ev.Exception}\r\n\r\n"); } catch { }
            ev.SetObserved();
        };

        AppIcon.InitProcess();

        // เปิดได้ทีละตัวเท่านั้น (กันปัญหาเปิดซ้อนจนไฟล์ถูกล็อก)
        _mutex = new Mutex(true, "NotchLite.SingleInstance", out _ownsMutex);

        // ช่องส่งสัญญาณระหว่างตัวที่เปิดอยู่กับตัวที่เปิดซ้ำ (ใครสร้างก่อนก็ได้ ชื่อเดียวกันใช้ร่วมกัน)
        try { _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "NotchLite.ShowSettings"); }
        catch { _showEvent = null; }

        if (!_ownsMutex)
        {
            // เปิดซ้ำ (เช่น ดับเบิลคลิกไฟล์อีกรอบ) = สั่งตัวที่เปิดอยู่ให้เปิดหน้าตั้งค่า แล้วปิดตัวเองเงียบ ๆ
            bool signalled = false;
            if (_showEvent != null)
            {
                try
                {
                    AllowSetForegroundWindow(ASFW_ANY);
                    signalled = _showEvent.Set();
                }
                catch { }
            }
            if (!signalled)
            {
                MessageBox.Show(
                    Loc.T("NotchLite เปิดอยู่แล้ว (ตัวนี้เลยปิดตัวเอง)\n\n", "NotchLite is already running (this copy closed itself).\n\n") +
                    Loc.T("ถ้าไม่เห็นหน้าต่างของตัวที่เปิดอยู่ ให้เปิด Task Manager (Ctrl+Shift+Esc) ", "If you can't see the running one, open Task Manager (Ctrl+Shift+Esc) ") +
                    Loc.T("แล้ว End task ทุกตัวที่ชื่อ NotchLite ก่อน จากนั้นเปิดใหม่", "and End task every process named NotchLite, then start it again"),
                    "NotchLite", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }

        if (_showEvent != null)
        {
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, timedOut) =>
            {
                if (timedOut) return;
                Dispatcher.BeginInvoke(new Action(() => (MainWindow as MainWindow)?.ShowSettingsFromOutside()));
            }, null, Timeout.Infinite, false);
        }

        base.OnStartup(e);
        try { AppFonts.Apply(); }   // ต้องมาก่อนสร้างหน้าต่างใด ๆ (หน้าต่างอ้างฟอนต์ผ่าน DynamicResource)
        catch (Exception ex) { ReportError(Loc.T("โหลดฟอนต์", "loading fonts"), ex); }
        try { ThemeManager.Init(); }   // ธีม/สีเน้น (ทรัพยากร Th... ที่หน้าต่างตั้งค่าอ้างผ่าน DynamicResource)
        catch (Exception ex) { ReportError(Loc.T("โหลดธีม", "loading theme"), ex); }
        try
        {
            new MainWindow().Show();
        }
        catch (Exception ex)
        {
            ReportError(Loc.T("เปิดหน้าต่างหลัก", "opening the main window"), ex);
            Shutdown();
        }
    }

    private void ReportError(string where, Exception? ex)
    {
        try
        {
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}: {ex}\r\n\r\n");
        }
        catch { }

        if (_errorShown) return; // เด้งครั้งเดียวต่อรอบ กันข้อความท่วมจอ
        _errorShown = true;
        try
        {
            MessageBox.Show(
                Loc.T($"NotchLite เจอข้อผิดพลาด ({where})\n\n{ex?.GetType().Name}: {ex?.Message}\n\n", $"NotchLite hit an error ({where})\n\n{ex?.GetType().Name}: {ex?.Message}\n\n") +
                Loc.T($"รายละเอียดเต็มอยู่ที่\n{LogPath}", $"Full details are in\n{LogPath}"),
                "NotchLite", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch { }
        finally { _errorShown = false; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _showWait?.Unregister(null); } catch { }
        _showEvent?.Dispose();
        if (_ownsMutex)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
        }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
