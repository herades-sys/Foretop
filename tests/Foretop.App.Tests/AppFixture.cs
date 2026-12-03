using System.Windows.Threading;
using Foretop.App.Services;

namespace Foretop.App.Tests;

/// <summary>
/// The app without its window: one UI thread with a running dispatcher, the app's resources (themes, styles,
/// converters) loaded as at a real start, and an <see cref="AppHost"/> on a data folder of its own. View models and
/// services are created and used on that thread through <see cref="OnUi(Func{Task})"/>, as in the running app.
/// There is one Application per process and <see cref="AppPaths"/> is static, so every test that needs the host is
/// in the "App" collection and they run one after another.
/// </summary>
public sealed class AppFixture : IDisposable
{
    private readonly Thread _thread;
    private Dispatcher _dispatcher = null!;

    public AppHost Host { get; private set; } = null!;
    public string DataDir { get; }

    public AppFixture()
    {
        DataDir = Path.Combine(Path.GetTempPath(), "foretop-tests", "app-" + Guid.NewGuid().ToString("N")[..8]);
        AppPaths.UseDataDir(DataDir); // never the real settings and database
        Exception? failed = null;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            try
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_dispatcher));
                // The resources of App.xaml without the app's start (see App.RunsStartup).
                new App { RunsStartup = false }.InitializeComponent();
                // No main window here: a window a test creates would become it, and closing that one would end the app.
                System.Windows.Application.Current.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
                Host = new AppHost();
            }
            catch (Exception ex)
            {
                failed = ex;
            }
            ready.Set();
            if (failed is null) Dispatcher.Run();
        })
        { IsBackground = true, Name = "App tests UI" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
        if (failed is not null) throw new InvalidOperationException("The app could not be set up for the tests: " + failed.Message, failed);
    }

    /// <summary>Runs the work on the UI thread and waits for it, awaits included. A failed assertion comes back to the test.</summary>
    public Task OnUi(Func<Task> work) => _dispatcher.InvokeAsync(work).Task.Unwrap();

    public Task OnUi(Action work) => _dispatcher.InvokeAsync(work).Task;

    public void Dispose()
    {
        _dispatcher.InvokeShutdown();
        _thread.Join(TimeSpan.FromSeconds(5));
        Host.Dispose();
    }
}

[CollectionDefinition("App")]
public sealed class AppCollection : ICollectionFixture<AppFixture>;
