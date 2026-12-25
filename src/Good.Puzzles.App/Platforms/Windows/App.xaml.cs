namespace Good.Puzzles.App.WinUI;

public partial class App : MauiWinUIApplication
{
    public App()
    {
        InitializeComponent();
#if DEBUG
        UnhandledException += (_, e) => Console.Error.WriteLine(e.Exception);
#endif
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
