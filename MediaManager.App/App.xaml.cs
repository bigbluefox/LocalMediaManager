using System.Windows;

namespace MediaManager.App;

public partial class App : Application
{
    public static AppState State { get; } = new();

    protected override void OnExit(ExitEventArgs e)
    {
        State.Logger.Dispose();
        base.OnExit(e);
    }
}
