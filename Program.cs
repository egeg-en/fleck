using System.Reflection;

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

        // Gömülü NAudio DLL'lerini tek Fleck.exe içinden doğrudan belleğe yükle (diskte ekstra dosya yok!)
        AppDomain.CurrentDomain.AssemblyResolve += (s, args) =>
        {
            string shortName = new AssemblyName(args.Name).Name + ".dll";
            string resName = "Fleck.Libs." + shortName;
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName);
            if (stream == null) return null;
            byte[] data = new byte[stream.Length];
            int read = 0;
            while (read < data.Length)
            {
                int n = stream.Read(data, read, data.Length - read);
                if (n <= 0) break;
                read += n;
            }
            return Assembly.Load(data);
        };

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
            File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { }
    }
}
