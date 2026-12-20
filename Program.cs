namespace Fleck;

static class Program
{
    internal static readonly int ShowExistingMessage = Native.RegisterWindowMessage("Fleck_ShowExistingInstance_v1");

    [STAThread]
    static void Main()
    {
        // Aynı anda tek Fleck çalışsın: zaten açıksa mevcut pencereyi öne getir ve çık
        using var singleInstance = new Mutex(true, @"Local\Fleck_SingleInstance_v1", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            if (ShowExistingMessage != 0)
                Native.PostMessage(Native.HWND_BROADCAST, ShowExistingMessage, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => LogCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash(e.ExceptionObject as Exception);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Form1());
        GC.KeepAlive(singleInstance);
    }

    private static void LogCrash(Exception? ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fleck");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { }
    }
}
