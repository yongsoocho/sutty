// ============================================================================
// STUDY NOTE — App.xaml.cs
// This is the application's entry-point class (the code-behind for App.xaml).
// It runs before any window exists and is responsible for creating and showing
// the first window. Think of it as the WinUI equivalent of Main()/WinMain().
// ============================================================================

// `using` directives below import namespaces so we can write short type names
// (e.g. `Window` instead of `Microsoft.UI.Xaml.Window`). Most of these are
// added automatically by the project template; only a few are actually used
// here (Microsoft.UI.Xaml for Application/Window, sutty.UI.Views for MainWindow).
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using sutty.UI.Views;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

// Declares where the App class lives. Its full name is `sutty.UI.App`, which is
// also referenced by the x:Class attribute in App.xaml.
namespace sutty.UI
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    // `partial` because the XAML compiler generates the other half (App.g.cs)
    // which contains InitializeComponent(). We inherit from the WinUI
    // `Application` base class, which owns the app lifecycle and resources.
    public partial class App : Application
    {
        // Holds a reference to the main window so it is NOT garbage-collected
        // while the app is running. `Window?` = nullable: it is null until the
        // app launches and we create the window in OnLaunched.
        private Window? _window;

        // Held for the life of the process that owns the shared window.
        private Services.SingleWindowLaunch? _singleWindowHost;

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            // Generated from App.xaml: loads application-level resources
            // (the merged resource dictionaries / themes) so they are available
            // to every window. Must run before any UI is created.
            InitializeComponent();

            // 처리되지 않은 예외는 비밀값이나 원문 메시지를 기록하지 않고
            // 진단 식별자만 남긴다 (%LOCALAPPDATA%\sutty\crash.log).
            UnhandledException += (_, e) =>
            {
                try
                {
                    var path = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "sutty", "crash.log");
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                    if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 1_048_576)
                        System.IO.File.WriteAllText(path, "");

                    var exceptionType = e.Exception?.GetType().FullName ?? "UnknownException";
                    var hresult = e.Exception?.HResult ?? 0;
                    System.IO.File.AppendAllText(path,
                        $"[{DateTimeOffset.Now:O}] type={exceptionType} hresult=0x{hresult:X8}\n");
                }
                catch { /* 로그 실패는 무시 */ }
            };
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        // `override` because Application defines a virtual OnLaunched method that
        // the framework calls automatically once startup is ready.
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            // 설정을 가장 먼저 로드해 둔다 (UI가 기본값으로 참조하기 전에).
            sutty.Setting.SettingsService.Load();

            // Create the main window (its constructor sets the title bar, icon,
            // navigation, etc. — see MainWindow.xaml.cs).
            var arguments = System.Environment.GetCommandLineArgs()[1..];
            if (arguments is ["--preview-tt-errors"])
            {
                _window = Controls.TtErrorCard.Preview();
                _window.Activate();
                return;
            }

            // Connection requests share one window per Windows user, logon session and
            // elevation level. A separate process of this same executable owns that
            // window. Every launch hands its arguments to it, waits for its own tab to
            // end and exits with that tab's result, whichever launch came first.
            if (arguments.Length == 1 && arguments[0] == Services.SingleWindowLaunch.HostArgument)
            {
                _singleWindowHost = Services.SingleWindowLaunch.TryBecomeHost();
                if (_singleWindowHost is null)
                {
                    // Two first launches raced. The other window serves both.
                    System.Environment.Exit(0);
                    return;
                }
                OpenMainWindow(sutty.Command.SuttyLaunchRequest.Default, hostOnly: true);
                return;
            }

            var launchRequest = sutty.Command.SuttyLaunchRequestParser.ParseForExecutable(System.Environment.ProcessPath, arguments);
            if (launchRequest.Action == sutty.Command.SuttyLaunchAction.Default)
            {
                // A window the user opened also receives later connection requests.
                _singleWindowHost = Services.SingleWindowLaunch.TryBecomeHost();
            }
            else if (Services.SingleWindowLaunch.CanForward(launchRequest))
            {
                var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    int? exitCode = null;
                    try { exitCode = await Services.SingleWindowLaunch.ForwardAsync(arguments); }
                    catch (Exception) { /* Fall back to this process's own window. */ }
                    if (exitCode is { } code)
                        System.Environment.Exit(code);
                    // No shared window could take the request: behave exactly as before.
                    dispatcher.TryEnqueue(() => OpenMainWindow(launchRequest));
                });
                return;
            }

            OpenMainWindow(launchRequest);
        }

        private void OpenMainWindow(sutty.Command.SuttyLaunchRequest launchRequest, bool hostOnly = false)
        {
            var window = new MainWindow(launchRequest, hostOnly);
            _window = window;

            // Show the window and give it focus. Without Activate() the window
            // is created but never appears on screen.
            window.Activate();
            if (_singleWindowHost is { } host)
            {
                host.Listen(window.HandleForwardedLaunchAsync);
                // Runs after the window's own Closed handler has decided every waiting
                // caller's result. Give those replies time to leave before the process ends.
                window.Closed += (_, _) => host.Drain(TimeSpan.FromSeconds(2));
            }
        }
    }
}
