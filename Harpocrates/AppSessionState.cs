using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows;
using Windows.UI.Notifications;

namespace Harpocrates
{
    public class ActivityEvent
    {
        public string Description { get; set; } = string.Empty;
        public string Time { get; set; } = DateTime.Now.ToString("hh:mm tt");
    }

    public static class AppSessionState
    {
        private const int MaxLogEntries = 300;
        private static DateTime _lastToastTime = DateTime.MinValue;
        private static readonly TimeSpan ToastCooldown = TimeSpan.FromSeconds(1.5);

        private static readonly object _activityLock = new();
        private static readonly List<ActivityEvent> _recentActivities = new();

        public static int PhotosCleaned { get; private set; }
        public static int FilesEncrypted { get; private set; }
        public static int InteractionsLogged { get; private set; }
        public static string ActiveMonitorTarget { get; private set; } = string.Empty;

        public static IReadOnlyList<ActivityEvent> RecentActivities
        {
            get
            {
                lock (_activityLock)
                {
                    return _recentActivities.ToArray();
                }
            }
        }

        public static FileAuditService SharedAuditService { get; } = new();
        public static ObservableCollection<AuditEntry> SharedAuditLog { get; } = new();
        public static bool ToastNotificationsEnabled { get; set; } = true;

        // --- Batch Sanitization Persistent State ---
        public static bool IsBatchProcessing { get; set; }
        public static CancellationTokenSource? BatchCts { get; set; }
        public static BatchProgressReport? CurrentBatchProgress { get; set; }
        public static event Action<BatchProgressReport>? BatchProgressUpdated;
        public static event Action? BatchCompleted;

        private static readonly Channel<AuditEntry> _toastChannel = Channel.CreateUnbounded<AuditEntry>(new UnboundedChannelOptions { SingleReader = true });

        public static event Action? StateChanged;

        public static void NotifySecuritySettingsChanged()
        {
            StateChanged?.Invoke();
        }

        public static void ReportBatchProgress(BatchProgressReport report)
        {
            CurrentBatchProgress = report;
            BatchProgressUpdated?.Invoke(report);
        }

        public static void FinishBatch()
        {
            IsBatchProcessing = false;
            BatchCts?.Dispose();
            BatchCts = null;
            CurrentBatchProgress = null;
            BatchCompleted?.Invoke();
        }

        static AppSessionState()
        {
            SharedAuditService.FileAccessDetected += OnFileAccessDetected;
            SharedAuditService.TargetRenamed += OnTargetRenamed;
            Task.Run(ProcessToastQueueAsync);
        }

        private static void OnFileAccessDetected(AuditEntry entry)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.HasShutdownStarted)
            {
                dispatcher.InvokeAsync(() =>
                {
                    SharedAuditLog.Insert(0, entry);

                    if (SharedAuditLog.Count > MaxLogEntries)
                    {
                        SharedAuditLog.RemoveAt(SharedAuditLog.Count - 1);
                    }

                    AddInteraction(entry.ProcessName, entry.FileName);

                    if (ToastNotificationsEnabled)
                    {
                        DateTime now = DateTime.UtcNow;
                        if (now - _lastToastTime >= ToastCooldown)
                        {
                            _lastToastTime = now;
                            _toastChannel.Writer.TryWrite(entry);
                        }
                    }
                });
            }
        }

        private static void OnTargetRenamed(string oldPath, string newPath)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.HasShutdownStarted)
            {
                dispatcher.InvokeAsync(() =>
                {
                    SetMonitorTarget(newPath);
                    LogActivity($"Target renamed: \"{Path.GetFileName(oldPath)}\" -> \"{Path.GetFileName(newPath)}\"");
                });
            }
        }

        private static async Task ProcessToastQueueAsync()
        {
            var reader = _toastChannel.Reader;
            while (await reader.WaitToReadAsync())
            {
                while (reader.TryRead(out var entry))
                {
                    DispatchToast(entry);
                    await Task.Delay(1000);
                }
            }
        }

        private static void DispatchToast(AuditEntry entry)
        {
            try
            {
                var template = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
                var textNodes = template.GetElementsByTagName("text");

                textNodes[0].AppendChild(template.CreateTextNode("🛡️ Harpocrates File Alert"));
                textNodes[1].AppendChild(template.CreateTextNode($"{entry.ActionDescription}\n{entry.FileName} (PID: {entry.ProcessId})"));

                var toast = new ToastNotification(template);
                ToastNotificationManager.CreateToastNotifier("Harpocrates").Show(toast);
            }
            catch
            {
                // Graceful fallback if background notification API is restricted
            }
        }

        public static void AddPhotosCleaned(int count)
        {
            PhotosCleaned += count;
            LogActivity($"Sanitized {count} image{(count > 1 ? "s" : "")} (GPS and metadata stripped)");
        }

        public static void AddFileEncrypted(string fileName)
        {
            FilesEncrypted++;
            LogActivity($"Encrypted \"{fileName}\" into private vault");
        }

        public static void AddFilesEncrypted(int count, string folderName)
        {
            if (count <= 0) return;
            FilesEncrypted += count;
            LogActivity($"Encrypted {count} file{(count > 1 ? "s" : "")} in \"{folderName}\"");
        }

        public static void AddFileDecrypted(string fileName)
        {
            FilesEncrypted = Math.Max(0, FilesEncrypted - 1);
            LogActivity($"Decrypted \"{fileName}\"");
        }

        public static void AddFilesDecrypted(int count, string folderName)
        {
            if (count <= 0) return;
            FilesEncrypted = Math.Max(0, FilesEncrypted - count);
            LogActivity($"Decrypted {count} file{(count > 1 ? "s" : "")} in \"{folderName}\"");
        }

        public static void AddInteraction(string procName, string fileName)
        {
            InteractionsLogged++;
            LogActivity($"{procName} accessed \"{fileName}\"");
        }

        public static void SetMonitorTarget(string target)
        {
            ActiveMonitorTarget = target;
            StateChanged?.Invoke();
        }

        private static void LogActivity(string description)
        {
            lock (_activityLock)
            {
                _recentActivities.Insert(0, new ActivityEvent { Description = description });

                if (_recentActivities.Count > 5)
                {
                    _recentActivities.RemoveAt(_recentActivities.Count - 1);
                }
            }

            StateChanged?.Invoke();
        }
    }
}