using System.Windows;

namespace Pickroute.ModuleHost;

// ProtoHost                        the window: the example module boxed, its page drawn with the app's Theme.xaml
// ProtoHost --shot <file.png>      the same, saves the window as a picture after the page arrives and closes
// ProtoHost --check [--out f.md]   every proof and the numbers (Check.cs)
// ProtoHost --orphan <dir>         used by --check: starts a module and kills itself
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--check")) return Check.Run(args).GetAwaiter().GetResult();
        if (args.Length == 2 && args[0] == "--orphan") return Check.Orphan(args[1]).GetAwaiter().GetResult();
        if (args.Length >= 3 && args[0] == "--try-exe")
        {
            using var p = Sandbox.Launcher.Start(new Sandbox.LaunchSpec(args[1], args[2], Path.GetDirectoryName(args[1])) { ShellParent = true });
            using var proc = System.Diagnostics.Process.GetProcessById(p.Pid);
            proc.WaitForExit(10000);
            Sandbox.Native.GetExitCodeProcess(p.Handle.DangerousGetHandle(), out var code);
            Console.WriteLine($"exit 0x{code:X8}");
            return 0;
        }
        if (args.Length >= 3 && args[0] == "--try") return Check.Try(args[1], args[2], args.Length > 3 ? args[3] : "").GetAwaiter().GetResult();

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProtoHost;component/Theme.xaml") });
        return app.Run(new HostWindow(args));
    }
}
