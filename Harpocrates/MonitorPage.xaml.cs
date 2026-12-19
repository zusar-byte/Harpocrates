using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MessageBox = Harpocrates.ModernDialog;

namespace Harpocrates
{
    public class TargetFileItem
    {
        public string FullPath { get; set; } = string.Empty;
        public string FileName => Path.GetFileName(FullPath);
    }

    public partial class MonitorPage : Page
    {
        private readonly ObservableCollection<TargetFileItem> _targetFiles = new();

        public MonitorPage()
        {
            InitializeComponent();

            AuditLogGrid.ItemsSource = AppSessionState.SharedAuditLog;
            TargetFilesList.ItemsSource = _targetFiles;

            Loaded += MonitorPage_Loaded;
            Unloaded += MonitorPage_Unloaded;
            NotificationsCheckBox.Click += NotificationsCheckBox_Click;
        }

        private void MonitorPage_Loaded(object sender, RoutedEventArgs e)
        {
            AppSessionState.StateChanged += OnAppStateChanged;
            AppSessionState.SharedAuditService.TargetDeleted += OnServiceTargetDeleted;
            AppSessionState.SharedAuditService.TargetRestored += OnServiceTargetRestored;
            AppSessionState.SharedAuditService.TargetRenamed += OnServiceTargetRenamed;

            NotificationsCheckBox.IsChecked = AppSessionState.ToastNotificationsEnabled;

            if (AppSessionState.SharedAuditService.IsRunning)
            {
                _targetFiles.Clear();
                foreach (var file in AppSessionState.SharedAuditService.MonitoredFiles)
                {
                    _targetFiles.Add(new TargetFileItem { FullPath = file });
                }
            }

            UpdateUIState();
        }

        private void MonitorPage_Unloaded(object sender, RoutedEventArgs e)
        {
            AppSessionState.StateChanged -= OnAppStateChanged;
            AppSessionState.SharedAuditService.TargetDeleted -= OnServiceTargetDeleted;
            AppSessionState.SharedAuditService.TargetRestored -= OnServiceTargetRestored;
            AppSessionState.SharedAuditService.TargetRenamed -= OnServiceTargetRenamed;
        }

        private void UpdateUIState()
        {
            TargetCountText.Text = $"{_targetFiles.Count}/5";
            AddFileButton.IsEnabled = _targetFiles.Count < 5 && !AppSessionState.SharedAuditService.IsRunning;

            bool isRunning = AppSessionState.SharedAuditService.IsRunning;
            bool hasTargets = _targetFiles.Count > 0;

            MonitoringToggle.IsEnabled = hasTargets;
            MonitoringToggle.IsChecked = isRunning;

            if (isRunning)
            {
                StatusText.Text = $"[ACTIVE] Kernel tracing engaged across {_targetFiles.Count} target asset(s).";
            }
            else if (hasTargets)
            {
                StatusText.Text = $"{_targetFiles.Count} target(s) configured. Toggle switch to engage kernel audit.";
            }
            else
            {
                StatusText.Text = "Status: Idle. Add target files (up to 5) to begin kernel auditing.";
            }
        }

        private void AddFileButton_Click(object sender, RoutedEventArgs e)
        {
            if (_targetFiles.Count >= 5) return;

            var dialog = new OpenFileDialog
            {
                Title = "Select File to Add to Audit Pool",
                Multiselect = true
            };

            if (dialog.ShowDialog() == true)
            {
                foreach (var file in dialog.FileNames)
                {
                    if (_targetFiles.Count >= 5) break;

                    if (!_targetFiles.Any(f => f.FullPath.Equals(file, System.StringComparison.OrdinalIgnoreCase)))
                    {
                        _targetFiles.Add(new TargetFileItem { FullPath = file });
                    }
                }

                UpdateUIState();
            }
        }

        private void RemoveTargetFile_Click(object sender, RoutedEventArgs e)
        {
            if (AppSessionState.SharedAuditService.IsRunning)
            {
                MessageBox.Show("Please stop active auditing before removing targets.", "Auditing Active", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return;
            }

            if (sender is Button btn && btn.Tag is string path)
            {
                var match = _targetFiles.FirstOrDefault(f => f.FullPath.Equals(path, System.StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    _targetFiles.Remove(match);
                    UpdateUIState();
                }
            }
        }

        private void MonitoringToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_targetFiles.Count == 0)
            {
                MonitoringToggle.IsChecked = false;
                return;
            }

            if (MonitoringToggle.IsChecked == true)
            {
                AppSessionState.SharedAuditService.StartMonitoring(_targetFiles.Select(f => f.FullPath));
                AddFileButton.IsEnabled = false;
                StatusText.Text = $"[ACTIVE] Kernel tracing engaged across {_targetFiles.Count} target asset(s).";
                AppSessionState.SetMonitorTarget($"{_targetFiles.Count} files active");
            }
            else
            {
                AppSessionState.SharedAuditService.StopMonitoring();
                AddFileButton.IsEnabled = _targetFiles.Count < 5;
                StatusText.Text = "Status: Auditing stopped.";

                AppSessionState.SetMonitorTarget(string.Empty);
            }
        }

        private void OnServiceTargetDeleted(string path)
        {
            Dispatcher.InvokeAsync(() =>
            {
                StatusText.Text = $"[ALERT] Target deleted/recycled: '{Path.GetFileName(path)}'";
            });
        }

        private void OnServiceTargetRestored(string path)
        {
            Dispatcher.InvokeAsync(() =>
            {
                StatusText.Text = $"[INFO] Target restored: '{Path.GetFileName(path)}'";
            });
        }

        private void OnServiceTargetRenamed(string oldPath, string newPath)
        {
            Dispatcher.InvokeAsync(() =>
            {
                var match = _targetFiles.FirstOrDefault(f => f.FullPath.Equals(oldPath, System.StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    match.FullPath = newPath;
                    TargetFilesList.Items.Refresh();
                }
                StatusText.Text = $"[INFO] Target renamed: '{Path.GetFileName(oldPath)}' -> '{Path.GetFileName(newPath)}'";
            });
        }

        private void OnAppStateChanged()
        {
            Dispatcher.InvokeAsync(UpdateUIState);
        }

        private void NotificationsCheckBox_Click(object sender, RoutedEventArgs e)
        {
            AppSessionState.ToastNotificationsEnabled = NotificationsCheckBox.IsChecked == true;
        }

        private void ClearLogButton_Click(object sender, RoutedEventArgs e)
        {
            AppSessionState.SharedAuditLog.Clear();
        }
    }
}