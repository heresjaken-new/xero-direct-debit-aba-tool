using DirectDebitTool.Core;

namespace DirectDebitTool.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Ui.Error(null, e.Exception);

        AppPaths paths;
        try
        {
            paths = AppPaths.Resolve(args);
            Directory.CreateDirectory(paths.DataDir);
        }
        catch (Exception ex)
        {
            Ui.Error(null, ex, "The app couldn't open its folder");
            return;
        }

        Application.Run(new MainForm(paths));
    }
}
