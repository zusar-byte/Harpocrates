using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Harpocrates
{
    public partial class App : Application
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Hook into the Loaded routed event for every Window across the entire application
            EventManager.RegisterClassHandler(
                typeof(Window),
                FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnWindowLoaded));

            var authService = new MasterAuthService();

            if (authService.IsAuthPromptEnabled() || !authService.IsMasterPasswordConfigured())
            {
                var authWindow = new MainWindow();
                authWindow.Show();
            }
            else
            {
                var dashboard = new DashboardPage();
                dashboard.Show();
            }
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Window window)
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int darkMode = 1;
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
                }
            }
        }
    }
}