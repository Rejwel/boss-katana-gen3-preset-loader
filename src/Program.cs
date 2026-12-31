using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyTitle("Katana Preset Loader")]
[assembly: AssemblyProduct("Katana Preset Loader")]
[assembly: AssemblyVersion("0.9.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace KatanaLoader
{
    static class Program
    {
        /// <summary>
        /// KatanaPresetLoader.exe [--demo | --mcp] [files...]
        /// --demo pretends that an amp is connected, --mcp has no window and serves an AI instead. Files get added to the library.
        /// </summary>
        [STAThread]
        static int Main(string[] arguments)
        {
            // An AI keeps its copy running all day, so that one must not count as the open window.
            if (arguments.Contains("--mcp")) return Mcp.Run(Begin());

            var files = arguments.Where(File.Exists).Select(Path.GetFullPath).ToArray();
            bool demo = arguments.Contains("--demo"), first;
            using (new Mutex(true, "KatanaPresetLoader", out first))
            {
                if (!first && !demo) { ShowTheOther(files); return 0; }

                var home = Begin();
                Log.File = Path.Combine(home.Folder, "log.txt");
                Log.Write("started, " + Environment.OSVersion.Version);
                var app = new Application();
                Look.Use();
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                app.DispatcherUnhandledException += (s, e) => {
                    Log.Write(e.Exception.ToString());
                    MessageBox.Show(e.Exception.Message + "\n\n" + Log.File, "Katana Preset Loader");
                    e.Handled = true;
                };

                var desk = new Desk(home, new Library(home.Presets), demo ? null : new Finder());
                var window = new MainWindow(desk, home);
                if (demo) window.Loaded += (s, e) => { var opening = desk.Open(new DemoLink(false)); };
                if (files.Length > 0) desk.Import(files);
                Remote.Listen(words => (string)app.Dispatcher.Invoke(new Func<string>(() => Remote.Answer(desk, words))));
                return app.Run(window);
            }
        }

        static Home Begin()
        {
            var home = new Home();
            if (home["language"] != "") Text.Polish = home["language"] == "pl";
            home.Unpack("Humbuckers.txt");
            return home;
        }

        // Already running: hand the files over and bring that window up instead.
        static void ShowTheOther(string[] files)
        {
            if (files.Length > 0) Remote.Ask(new[] { "open" }.Concat(files).ToArray());
            var window = FindWindow(null, "Katana Preset Loader");
            if (window == IntPtr.Zero) return;
            ShowWindow(window, 9);
            SetForegroundWindow(window);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string type, string title);
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr window, int how);
    }
}
