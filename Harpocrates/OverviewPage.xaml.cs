using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Harpocrates
{
    public partial class OverviewPage : Page
    {
        private static readonly Brush ActiveCyanBrush = CreateFrozenBrush(0, 210, 255);
        private static readonly Brush IdleSlateBrush = CreateFrozenBrush(113, 128, 150);
        private static readonly Brush EnabledBgBrush = CreateFrozenBrush(22, 45, 34);
        private static readonly Brush EnabledAccentBrush = CreateFrozenBrush(52, 199, 89);
        private static readonly Brush DisabledBgBrush = CreateFrozenBrush(48, 22, 24);
        private static readonly Brush DisabledAccentBrush = CreateFrozenBrush(248, 81, 73);
        private static readonly Brush DividerBrush = CreateFrozenBrush(32, 32, 38);
        private static readonly Brush ActivityTextBrush = CreateFrozenBrush(226, 232, 240);

        private readonly MasterAuthService _authService = new();

        public OverviewPage()
        {
            InitializeComponent();
            Loaded += OverviewPage_Loaded;
            Unloaded += OverviewPage_Unloaded;
        }

        private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void OverviewPage_Loaded(object sender, RoutedEventArgs e)
        {
            AppSessionState.StateChanged += OnStateChanged;
            RefreshDashboard();
        }

        private void OverviewPage_Unloaded(object sender, RoutedEventArgs e)
        {
            AppSessionState.StateChanged -= OnStateChanged;
        }

        private void OnStateChanged()
        {
            Dispatcher.InvokeAsync(RefreshDashboard);
        }

        public void RefreshDashboard()
        {
            PhotosCleanedCountText.Text = AppSessionState.PhotosCleaned.ToString();
            FilesLockedCountText.Text = AppSessionState.FilesEncrypted.ToString();
            AlertsCountText.Text = AppSessionState.InteractionsLogged.ToString();

            if (AppSessionState.SharedAuditService.IsRunning && !string.IsNullOrWhiteSpace(AppSessionState.ActiveMonitorTarget))
            {
                AuditorTargetText.Text = $"Active: {Path.GetFileName(AppSessionState.ActiveMonitorTarget)}";
                AuditorTargetText.Foreground = ActiveCyanBrush;
            }
            else
            {
                AuditorTargetText.Text = "Auditor is currently idle";
                AuditorTargetText.Foreground = IdleSlateBrush;
            }

            bool isKeyActive = _authService.IsAuthPromptEnabled();
            if (isKeyActive)
            {
                KeyStatusBadge.Background = EnabledBgBrush;
                KeyStatusBadge.BorderBrush = EnabledAccentBrush;
                KeyStatusText.Foreground = EnabledAccentBrush;
                KeyStatusText.Text = "ENABLED";
                KeyDescriptionText.Text = "Master key active: Protected vault access and shutdown authorization enabled.";
                ManagePasswordBtn.Content = "Change Password";
            }
            else
            {
                KeyStatusBadge.Background = DisabledBgBrush;
                KeyStatusBadge.BorderBrush = DisabledAccentBrush;
                KeyStatusText.Foreground = DisabledAccentBrush;
                KeyStatusText.Text = "DISABLED";
                KeyDescriptionText.Text = "Master key protection is disabled. System settings and vault can be altered freely.";
                ManagePasswordBtn.Content = "Enable Password";
            }

            RecentActivityPanel.Children.Clear();
            if (AppSessionState.RecentActivities.Count == 0)
            {
                RecentActivityPanel.Children.Add(EmptyActivityText);
            }
            else
            {
                foreach (var act in AppSessionState.RecentActivities)
                {
                    var item = new Border
                    {
                        Padding = new Thickness(8),
                        BorderBrush = DividerBrush,
                        BorderThickness = new Thickness(0, 0, 0, 1)
                    };

                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var desc = new TextBlock
                    {
                        Text = act.Description,
                        FontSize = 12,
                        Foreground = ActivityTextBrush
                    };
                    Grid.SetColumn(desc, 0);

                    var time = new TextBlock
                    {
                        Text = act.Time,
                        FontSize = 11,
                        Foreground = IdleSlateBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(time, 1);

                    grid.Children.Add(desc);
                    grid.Children.Add(time);
                    item.Child = grid;

                    RecentActivityPanel.Children.Add(item);
                }
            }
        }

        private void ManagePasswordBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_authService.IsMasterPasswordConfigured())
            {
                var setupWindow = new MainWindow(AuthMode.Startup)
                {
                    Owner = Window.GetWindow(this)
                };
                setupWindow.ShowDialog();
                RefreshDashboard();
                return;
            }

            if (!_authService.IsAuthPromptEnabled())
            {
                _authService.SetAuthPromptEnabled(true);
                RefreshDashboard();
                return;
            }

            var changeWindow = new ChangePasswordWindow
            {
                Owner = Window.GetWindow(this)
            };

            changeWindow.ShowDialog();
            RefreshDashboard();
        }
    }
}