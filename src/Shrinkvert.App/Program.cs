using System.Windows;

namespace Shrinkvert.App;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        switch (args)
        {
            case ["register"]:
                ExplorerMenu.Register(Environment.ProcessPath!);
                return 0;
            case ["unregister"]:
                ExplorerMenu.Unregister();
                return 0;
        }

        Invocation? invocation = null;
        if (args.Length > 0 && (invocation = Invocation.Parse(args)) is null) return 2;

        if (invocation is null)
        {
            var setup = new App();
            setup.InitializeComponent();
            setup.ShutdownMode = ShutdownMode.OnLastWindowClose;
            return setup.Run(new SetupWindow());
        }

        // Explorer starts one process per selected file; the first one collects the work of the others.
        using var instance = SingleInstance.AcquireOrForward(args);
        if (instance is null) return 0;

        var app = new App();
        app.InitializeComponent();
        var controller = new Controller(app);
        app.Startup += (_, _) =>
        {
            controller.Handle(invocation);
            instance.Listen(forwarded => app.Dispatcher.Invoke(() =>
                !controller.IsShuttingDown && Invocation.Parse(forwarded) is { } next && controller.Handle(next)));
        };
        return app.Run();
    }
}
