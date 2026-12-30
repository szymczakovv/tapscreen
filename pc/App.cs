using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Forms = System.Windows.Forms;
namespace Panel;

public static class Program
{
    static Core _core = null!;
    static MainWindow? _win;
    static Forms.NotifyIcon? _tray;

    [STAThread]
    public static void Main(string[] a)
    {
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TapScreenShow");
        using var one = new Mutex(true, @"Local\TapScreen", out bool first);
        using var end = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TapScreenQuit");
        if (!first)
        {
            (a.Contains("--zamknij") ? end : show).Set();
            return;
        }
        if (a.Contains("--zamknij"))
            return;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Styles.xaml") });
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Write("error: " + e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("fatal: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            if (e.Exception.InnerException is not(System.Net.Sockets.SocketException or ObjectDisposedException))
                Log.Write("task: " + e.Exception.InnerException);
            e.SetObserved();
        };
        // without it, work awaited during start comes back on another thread
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
        _core = new Core();
        _core.Start();
        Tray(app);
        Autostart(_core.S);
        new Thread(() =>
                   {
                       while (true)
                       {
                           show.WaitOne();
                           app.Dispatcher.BeginInvoke(Open);
                       }
                   }) { IsBackground = true }
            .Start();
        new Thread(() =>
                   {
                       end.WaitOne();
                       app.Dispatcher.BeginInvoke(Exit);
                   }) { IsBackground = true }
            .Start();
        app.SessionEnding += (_, _) => _core.Quit();
        if (!a.Contains("--w-tle"))
            Open();
        if (Array.IndexOf(a, "--zrzuty") is >= 0 and var i && a.Length > i + 1)
            Shots.Run(_core, _win!, a[i + 1]);
        if (a.Contains("--test"))
            Shots.Test(_core);
        app.Run();
        if (_tray != null)
            _tray.Visible = false;
    }

    static void Open()
    {
        if (_win == null)
        {
            _win = new MainWindow(_core);
            _win.Closed += (_, _) =>
            {
                _win = null;
                foreach (var x in Apps.All)
                    x.Icon = null;
                _ = Task.Delay(3000).ContinueWith(
                    _ => GC.Collect(2, GCCollectionMode.Aggressive, true, true));
            };
        }
        _win.Show();
        if (_win.WindowState == WindowState.Minimized)
            _win.WindowState = WindowState.Normal;
        _win.Activate();
    }

    static void Tray(Application app)
    {
        var ico = new System.Drawing.Icon(Application.GetResourceStream(new Uri("pack://application:,,,/Assets/panel.ico")).Stream,
                                          Forms.SystemInformation.SmallIconSize);
        var m = new Forms.ContextMenuStrip();
        m.Items.Add("Otwórz", null, (_, _) => Open());
        m.Items.Add("Zakończ", null, (_, _) => Exit());
        _tray = new Forms.NotifyIcon { Icon = ico, Text = "Tap Screen", ContextMenuStrip = m, Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                Open();
        };
        _core.Changed += () =>
        {
            if (_tray != null)
                _tray.Text = _core.Link.Up ? "Tap Screen: ekran połączony" : "Tap Screen: " + _core.Link.Problem;
        };
    }

    public static async void Exit()
    {
        // never leave the screen in the middle of an update
        if (_core.Quitting)
            return;
        _core.Quitting = true;
        _win?.Hide();
        for (int i = 0; i < 60 && _core.Up.Busy; i++)
            await Task.Delay(1000);
        _core.Quit();
        if (_tray != null)
            _tray.Visible = false;
        Application.Current.Shutdown();
    }

    public static void Autostart(Settings s)
    {
        var exe = Environment.ProcessPath!;
        if (exe.Contains(@"\bin\"))
            return;
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (s.Is("boot"))
                k.SetValue("TapScreen", $"\"{exe}\" --w-tle");
            else
                k.DeleteValue("TapScreen", false);
            var l = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Tap Screen.lnk");
            if (File.Exists(l))
                return;
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic c = sh.CreateShortcut(l);
            c.TargetPath = exe;
            c.WorkingDirectory = Path.GetDirectoryName(exe);
            c.Save();
        }
        catch (Exception e)
        {
            Log.Write("autostart: " + e.Message);
        }
    }
}
