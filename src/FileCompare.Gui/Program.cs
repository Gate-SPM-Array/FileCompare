using FileCompare.Core;

namespace FileCompare.Gui;

internal static class Program
{
    /// <summary>Messaggi del caricamento della lingua (file mancante, traduzioni scartate...).</summary>
    internal static IReadOnlyList<string> LanguageMessages { get; private set; } = Array.Empty<string>();
    /// <summary>Logger del programma: creato prima della finestra, così anche un errore all'avvio finisce nel SystemLOG.</summary>
    internal static CompareLogger Log { get; private set; } = null!;

    [STAThread]
    private static void Main()
    {
        // Prima di creare qualunque finestra: i testi dei controlli vengono tradotti quando i controlli sono creati.
        LanguageMessages = L.Load(AppSettings.Load().Language);
        Log = CompareLogger.ForApplication(AppPaths.LogDirectory, "GUI");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.System(LogLevel.Error, L.F("Errore imprevisto, il programma si chiude: {0}", e.ExceptionObject), notify: false);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.System(LogLevel.Error, L.F("Errore imprevisto in un'attività in background: {0}", e.Exception), notify: false);
            e.SetObserved();
        };
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Log.System(LogLevel.Error, L.F("Errore imprevisto: {0}", e.Exception), notify: false);
            MessageBox.Show(L.F("Errore imprevisto:\n\n{0}", e.Exception.Message), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        try
        {
            Application.Run(new MainForm());
        }
        finally
        {
            Log.System(LogLevel.Info, L.T("FileCompare chiuso."), notify: false);
            Log.Dispose();
        }
    }
}
