using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;
using Application = System.Windows.Application;
using MessageBox = Harpocrates.ModernDialog;

namespace Harpocrates
{
    public partial class DashboardPage : Window
    {
        private Forms.NotifyIcon? _notifyIcon;
        private bool _isExplicitExit = false;
        private readonly MasterAuthService _authService = new();

        public DashboardPage()
        {
            InitializeComponent();
            InitializeSystemTray();

            Loaded += (s, e) => RootNavigation.Navigate(typeof(OverviewPage));
        }

        private void InitializeSystemTray()
        {
            _notifyIcon = new Forms.NotifyIcon
            {
                Text = "Harpocrates Security Suite",
                Visible = true
            };

            try
            {
                string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app_icon.ico");
                if (File.Exists(iconPath))
                {
                    _notifyIcon.Icon = new System.Drawing.Icon(iconPath);
                }
                else
                {
                    _notifyIcon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)
                                       ?? System.Drawing.SystemIcons.Shield;
                }
            }
            catch
            {
                _notifyIcon.Icon = System.Drawing.SystemIcons.Shield;
            }

            // Double-click tray icon to restore window
            _notifyIcon.DoubleClick += (s, e) => RestoreWindowFromTray();

            // Right-click dark modern tray menu
            var contextMenu = new Forms.ContextMenuStrip
            {
                Renderer = new DarkTrayRenderer(),
                ShowImageMargin = false,
                BackColor = System.Drawing.Color.FromArgb(24, 24, 29),
                ForeColor = System.Drawing.Color.White,
                Font = new System.Drawing.Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Regular)
            };

            var openItem = new Forms.ToolStripMenuItem("Open Harpocrates")
            {
                ForeColor = System.Drawing.Color.FromArgb(0, 210, 255),
                Padding = new Forms.Padding(8, 6, 14, 6)
            };
            openItem.Click += (s, e) => RestoreWindowFromTray();
            contextMenu.Items.Add(openItem);

            contextMenu.Items.Add(new Forms.ToolStripSeparator());

            var exitItem = new Forms.ToolStripMenuItem("Exit Application")
            {
                ForeColor = System.Drawing.Color.FromArgb(248, 81, 73),
                Padding = new Forms.Padding(8, 6, 14, 6)
            };
            exitItem.Click += (s, e) => RequestExitApplication();
            contextMenu.Items.Add(exitItem);

            _notifyIcon.ContextMenuStrip = contextMenu;
        }

        private void RestoreWindowFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            Focus();
        }

        // Close button ('X') intercepts and minimizes to the system tray
        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_isExplicitExit)
            {
                e.Cancel = true;
                Hide();
                _notifyIcon?.ShowBalloonTip(
                    1500,
                    "Harpocrates",
                    "Application running in background. Access via system tray icon.",
                    Forms.ToolTipIcon.None
                );
            }
            else
            {
                CleanupTray();
                base.OnClosing(e);
            }
        }

        private void RequestExitApplication()
        {
            // 1. Enforce Master Password verification if enabled
            if (_authService.IsAuthPromptEnabled() && _authService.IsMasterPasswordConfigured())
            {
                var verifyDialog = new MainWindow(AuthMode.Verify);
                verifyDialog.Topmost = true;
                verifyDialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

                bool? authResult = verifyDialog.ShowDialog();

                if (authResult != true || !verifyDialog.IsAuthenticated)
                {
                    return; // Authentication cancelled or failed: abort exit
                }
            }

            // 2. Warn if background operations are active
            var activeTasks = new List<string>();

            if (AppSessionState.IsBatchProcessing)
            {
                activeTasks.Add("• Batch Image Metadata Sanitization");
            }

            if (AppSessionState.SharedAuditService.IsRunning)
            {
                activeTasks.Add("• Real-Time Kernel File Access Auditor");
            }

            if (activeTasks.Count > 0)
            {
                string taskList = string.Join("\n", activeTasks);
                string message = $"The following background operations are currently active:\n\n" +
                                 $"{taskList}\n\n" +
                                 "Exiting now will abort these operations and halt real-time auditing.\n\n" +
                                 "Are you sure you want to terminate Harpocrates?";

                var result = MessageBox.Show(
                    message,
                    "Active Operations in Progress",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (result != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            // 3. Authenticated and confirmed: proceed with shutdown
            ForceExit();
        }

        private void ForceExit()
        {
            _isExplicitExit = true;

            AppSessionState.BatchCts?.Cancel();
            AppSessionState.SharedAuditService.StopMonitoring();

            CleanupTray();
            Application.Current.Shutdown();
        }

        private void CleanupTray()
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
        }

        private void ChangePasswordItem_Click(object sender, RoutedEventArgs e)
        {
            var changePassDialog = new ChangePasswordWindow
            {
                Owner = this
            };

            changePassDialog.ShowDialog();
        }

        private class DarkTrayRenderer : Forms.ToolStripProfessionalRenderer
        {
            public DarkTrayRenderer() : base(new DarkTrayColors()) { }

            protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
            {
                var rect = new System.Drawing.Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);

                var fillColor = e.Item.Selected
                    ? System.Drawing.Color.FromArgb(40, 40, 48)   // Subtle dark slate hover
                    : System.Drawing.Color.FromArgb(24, 24, 29);  // Default dark background

                using var brush = new System.Drawing.SolidBrush(fillColor);
                e.Graphics.FillRectangle(brush, rect);

                if (e.Item.Selected)
                {
                    using var borderPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(58, 58, 70));
                    e.Graphics.DrawRectangle(borderPen, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
                }
            }

            protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(43, 43, 54));
                e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        private class DarkTrayColors : Forms.ProfessionalColorTable
        {
            private static readonly System.Drawing.Color Bg = System.Drawing.Color.FromArgb(24, 24, 29);
            private static readonly System.Drawing.Color Hover = System.Drawing.Color.FromArgb(38, 38, 48);
            private static readonly System.Drawing.Color Border = System.Drawing.Color.FromArgb(43, 43, 54);

            public override System.Drawing.Color ToolStripDropDownBackground => Bg;
            public override System.Drawing.Color MenuBorder => Border;
            public override System.Drawing.Color MenuItemBorder => Hover;
            public override System.Drawing.Color MenuItemSelected => Hover;
            public override System.Drawing.Color MenuItemSelectedGradientBegin => Hover;
            public override System.Drawing.Color MenuItemSelectedGradientEnd => Hover;
            public override System.Drawing.Color SeparatorDark => Border;
            public override System.Drawing.Color SeparatorLight => Bg;
        }
    }
}