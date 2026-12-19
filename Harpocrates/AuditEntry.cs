using System;
using System.IO;

namespace Harpocrates
{
    public enum FileAccessType
    {
        Opened,
        Copied,
        Moved,
        Modified,
        Deleted,
        Renamed,
        Created
    }

    public class AuditEntry
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string FormattedTime => Timestamp.ToString("hh:mm:ss tt");
        public FileAccessType AccessType { get; set; }
        public string ActionDescription { get; set; } = string.Empty;
        public string ProcessName { get; set; } = "Unknown";
        public int ProcessId { get; set; }
        public string TargetPath { get; set; } = string.Empty;
        public string FileName => Path.GetFileName(TargetPath);

        public string AccessBadgeColor => AccessType switch
        {
            FileAccessType.Opened => "#00D2FF",    // Cyan Blue
            FileAccessType.Copied => "#38BDF8",    // Sky Blue
            FileAccessType.Moved => "#C084FC",     // Lavender Violet
            FileAccessType.Modified => "#FFB020",  // Amber
            FileAccessType.Deleted => "#F85149",   // Red
            FileAccessType.Renamed => "#A371F7",   // Purple
            FileAccessType.Created => "#3FB950",   // Emerald Green
            _ => "#8A8A8A"
        };
    }
}