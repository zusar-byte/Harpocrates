using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace Harpocrates
{
    public class FileAuditService : IDisposable
    {
        private const string SessionName = "Harpocrates_Kernel_File_Audit";
        public const int MaxMonitoredFiles = 5;

        private sealed record CachedProcessInfo(string Name, string? ExecutablePath, DateTime CachedAtUtc);

        private TraceEventSession? _kernelSession;
        private CancellationTokenSource? _cts;

        private readonly Dictionary<string, FileSystemWatcher> _directoryWatchers = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _monitoredFiles = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _deletedTargets = new(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<int, CachedProcessInfo> _processCache = new();
        private readonly ConcurrentDictionary<string, DateTime> _eventDebounceCache = new();

        private static readonly TimeSpan DebounceThreshold = TimeSpan.FromSeconds(1.0);
        private static readonly TimeSpan ProcessCacheTtl = TimeSpan.FromSeconds(15.0);

        public event Action<AuditEntry>? FileAccessDetected;
        public event Action<string, string>? TargetRenamed;
        public event Action<string>? TargetDeleted;
        public event Action<string>? TargetRestored;

        public bool IsRunning { get; private set; }

        public IReadOnlyCollection<string> MonitoredFiles
        {
            get
            {
                lock (_monitoredFiles)
                {
                    return _monitoredFiles.ToList().AsReadOnly();
                }
            }
        }

        private const bool HideKnownBenignProcesses = true;

        private static readonly HashSet<string> KnownBenignProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "MsMpEng",
            "SearchIndexer",
            "SearchProtocolHost",
            "SearchFilterHost",
            "System",
            "svchost",
            "Registry",
            "SecurityHealthService",
            "NisSrv",
            "dllhost"
        };

        public FileAuditService()
        {
            AppDomain.CurrentDomain.ProcessExit += (s, e) => StopMonitoring();
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return path.Replace('/', '\\').TrimEnd('\\');
            }
        }

        public void StartMonitoring(IEnumerable<string> targetPaths)
        {
            if (IsRunning) StopMonitoring();

            lock (_monitoredFiles)
            {
                _monitoredFiles.Clear();
                _deletedTargets.Clear();

                foreach (var path in targetPaths.Take(MaxMonitoredFiles))
                {
                    string norm = NormalizePath(path);
                    if (File.Exists(norm))
                    {
                        _monitoredFiles.Add(norm);
                    }
                }

                if (_monitoredFiles.Count == 0) return;
            }

            _cts = new CancellationTokenSource();
            _eventDebounceCache.Clear();
            _processCache.Clear();
            IsRunning = true;

            InitializeDirectoryWatchers();
            StartKernelTraceSession();
        }

        private void InitializeDirectoryWatchers()
        {
            List<string?> distinctDirectories;
            lock (_monitoredFiles)
            {
                distinctDirectories = _monitoredFiles
                    .Select(Path.GetDirectoryName)
                    .Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            foreach (var dir in distinctDirectories)
            {
                if (dir == null) continue;

                try
                {
                    var fsw = new FileSystemWatcher(dir)
                    {
                        Filter = "*.*",
                        NotifyFilter = NotifyFilters.FileName |
                                       NotifyFilters.Attributes |
                                       NotifyFilters.LastWrite |
                                       NotifyFilters.Size,
                        IncludeSubdirectories = false,
                        EnableRaisingEvents = true
                    };

                    fsw.Deleted += OnFswDeleted;
                    fsw.Renamed += OnFswRenamed;
                    fsw.Created += OnFswCreated;

                    _directoryWatchers[dir] = fsw;
                }
                catch { }
            }
        }

        private void StartKernelTraceSession()
        {
            if (_cts == null || _cts.IsCancellationRequested)
                _cts = new CancellationTokenSource();

            Task.Factory.StartNew(() => RunTraceSession(_cts.Token), TaskCreationOptions.LongRunning);
        }

        private void RunTraceSession(CancellationToken token)
        {
            try
            {
                try
                {
                    using (var existingSession = new TraceEventSession(SessionName))
                    {
                        existingSession.Stop(true);
                    }
                }
                catch { }

                _kernelSession = new TraceEventSession(SessionName)
                {
                    StopOnDispose = true
                };

                _kernelSession.EnableKernelProvider(KernelTraceEventParser.Keywords.FileIO | KernelTraceEventParser.Keywords.FileIOInit);

                var parser = _kernelSession.Source.Kernel;
                parser.FileIORead += data => ProcessKernelEvent(data.FileName, data.ProcessID, FileAccessType.Opened);
                parser.FileIOWrite += data => ProcessKernelEvent(data.FileName, data.ProcessID, FileAccessType.Modified);

                using (token.Register(() =>
                {
                    try { _kernelSession?.Stop(true); } catch { }
                    try { _kernelSession?.Dispose(); } catch { }
                }))
                {
                    _kernelSession.Source.Process();
                }
            }
            catch { }
            finally
            {
                IsRunning = false;
            }
        }

        private void ProcessKernelEvent(string? rawFileName, int processId, FileAccessType rawType)
        {
            if (!IsRunning || string.IsNullOrWhiteSpace(rawFileName)) return;
            if (processId == Environment.ProcessId) return;

            string fullPath = NormalizePath(rawFileName);

            lock (_monitoredFiles)
            {
                if (!_monitoredFiles.Contains(fullPath)) return;
                if (_deletedTargets.Contains(fullPath)) return;
            }

            var procInfo = ResolveProcessInfo(processId);

            if (HideKnownBenignProcesses && KnownBenignProcesses.Contains(procInfo.Name)) return;
            if (WhitelistService.IsProcessWhitelisted(procInfo.Name, procInfo.ExecutablePath)) return;

            FileAccessType effectiveType = rawType;
            if (rawType == FileAccessType.Opened &&
                procInfo.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase))
            {
                effectiveType = FileAccessType.Copied;
            }

            string actionText = effectiveType switch
            {
                FileAccessType.Modified => $"Modified / Saved by {procInfo.Name}",
                FileAccessType.Copied => $"Copied / Read by {procInfo.Name}",
                FileAccessType.Opened => $"Read / Opened by {procInfo.Name}",
                _ => $"Accessed by {procInfo.Name}"
            };

            DispatchDebounced(fullPath, processId, procInfo.Name, effectiveType, actionText);
        }

        private void OnFswCreated(object sender, FileSystemEventArgs e)
        {
            string path = NormalizePath(e.FullPath);

            lock (_monitoredFiles)
            {
                if (_monitoredFiles.Contains(path) && _deletedTargets.Contains(path))
                {
                    _deletedTargets.Remove(path);
                    DispatchDebounced(path, Environment.ProcessId, "explorer", FileAccessType.Created, "Restored / Recreated");
                    TargetRestored?.Invoke(path);
                }
            }
        }

        private void OnFswDeleted(object sender, FileSystemEventArgs e)
        {
            string path = NormalizePath(e.FullPath);

            lock (_monitoredFiles)
            {
                if (_monitoredFiles.Contains(path))
                {
                    _deletedTargets.Add(path);
                    DispatchDebounced(path, Environment.ProcessId, "explorer", FileAccessType.Deleted, "Permanently Deleted / Removed");
                    TargetDeleted?.Invoke(path);
                }
            }
        }

        private void OnFswRenamed(object sender, RenamedEventArgs e)
        {
            string oldPath = NormalizePath(e.OldFullPath);
            string newPath = NormalizePath(e.FullPath);

            lock (_monitoredFiles)
            {
                if (newPath.Contains("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) && _monitoredFiles.Contains(oldPath))
                {
                    _deletedTargets.Add(oldPath);
                    DispatchDebounced(oldPath, Environment.ProcessId, "explorer", FileAccessType.Deleted, "Sent to Recycle Bin");
                    TargetDeleted?.Invoke(oldPath);
                    return;
                }

                if (oldPath.Contains("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) && _monitoredFiles.Contains(newPath))
                {
                    _deletedTargets.Remove(newPath);
                    DispatchDebounced(newPath, Environment.ProcessId, "explorer", FileAccessType.Created, "Restored from Recycle Bin");
                    TargetRestored?.Invoke(newPath);
                    return;
                }

                if (_monitoredFiles.Contains(oldPath))
                {
                    _monitoredFiles.Remove(oldPath);
                    _monitoredFiles.Add(newPath);

                    DispatchDebounced(newPath, Environment.ProcessId, "explorer", FileAccessType.Renamed, $"Renamed {Path.GetFileName(oldPath)} to {Path.GetFileName(newPath)}");
                    TargetRenamed?.Invoke(oldPath, newPath);
                }
            }
        }

        private void DispatchDebounced(string path, int pid, string procName, FileAccessType type, string description)
        {
            string key = $"{pid}_{path}_{type}_{description}";
            DateTime now = DateTime.UtcNow;

            if (_eventDebounceCache.TryGetValue(key, out DateTime lastTime))
            {
                if (now - lastTime < DebounceThreshold) return;
            }

            if (_eventDebounceCache.Count > 500)
            {
                foreach (var kvp in _eventDebounceCache)
                {
                    if (now - kvp.Value >= DebounceThreshold)
                    {
                        _eventDebounceCache.TryRemove(kvp.Key, out _);
                    }
                }
            }

            _eventDebounceCache[key] = now;

            FileAccessDetected?.Invoke(new AuditEntry
            {
                Timestamp = DateTime.Now,
                AccessType = type,
                ActionDescription = description,
                ProcessId = pid,
                ProcessName = procName,
                TargetPath = path
            });
        }

        private CachedProcessInfo ResolveProcessInfo(int pid)
        {
            DateTime now = DateTime.UtcNow;
            if (pid <= 4) return new CachedProcessInfo("System", null, now);

            if (_processCache.TryGetValue(pid, out var cached) && (now - cached.CachedAtUtc) < ProcessCacheTtl)
            {
                return cached;
            }

            try
            {
                using var proc = Process.GetProcessById(pid);
                string name = proc.ProcessName;
                string? exePath = null;

                try
                {
                    exePath = proc.MainModule?.FileName;
                }
                catch
                {
                    // Protected/elevated process MainModule unavailable
                }

                var info = new CachedProcessInfo(name, exePath, now);
                if (_processCache.Count > 500) _processCache.Clear();
                _processCache[pid] = info;
                return info;
            }
            catch (ArgumentException)
            {
                return new CachedProcessInfo("Terminated Process", null, now);
            }
            catch (InvalidOperationException)
            {
                return new CachedProcessInfo("Unknown Process", null, now);
            }
            catch
            {
                return new CachedProcessInfo("Unknown App", null, now);
            }
        }

        public void StopMonitoring()
        {
            _cts?.Cancel();

            try
            {
                _kernelSession?.Stop(true);
                _kernelSession?.Dispose();
            }
            catch { }
            finally
            {
                _kernelSession = null;
            }

            foreach (var watcher in _directoryWatchers.Values)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            _directoryWatchers.Clear();

            _eventDebounceCache.Clear();
            _processCache.Clear();
            IsRunning = false;
        }

        public void Dispose()
        {
            StopMonitoring();
            _cts?.Dispose();
        }
    }
}