using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ImageMagick;
using MetadataExtractor;

namespace Harpocrates
{
    public enum BatchScrubProfile
    {
        FullPurge,          // Strips everything (EXIF, IPTC, XMP, thumbnails)
        GpsOnly,            // Strips only Geolocation tags
        HardwareAndIdentity // Strips Device Serial, Make, Model, Author
    }

    public class BatchProgressReport
    {
        public int TotalFiles { get; set; }
        public int ProcessedFiles { get; set; }
        public string CurrentFileName { get; set; } = string.Empty;
    }

    public class MetadataItem : INotifyPropertyChanged
    {
        private bool _isMarkedForDeletion = true;

        public string Category { get; set; } = string.Empty;
        public string PropertyName { get; set; } = string.Empty;
        public string CurrentValue { get; set; } = string.Empty;
        public int TagType { get; set; }
        public string DirectoryName { get; set; } = string.Empty;

        public bool IsMarkedForDeletion
        {
            get => _isMarkedForDeletion;
            set
            {
                if (_isMarkedForDeletion != value)
                {
                    _isMarkedForDeletion = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class ImageMetadataService
    {
        private static readonly string[] SensitiveKeywords = new[]
        {
            "GPS", "Latitude", "Longitude", "Altitude", "Position", "Dest Bearing", "Location",
            "Make", "Model", "Unique Camera ID", "Body Serial Number", "Camera Serial Number",
            "Lens Serial Number", "Lens Model", "Owner Name", "Artist", "Copyright", "Author",
            "Creator", "By-line", "Credit", "Source", "Date/Time", "Create Date", "Modify Date",
            "Software", "Host Computer", "Image Unique ID", "Document ID"
        };

        private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp", ".tif", ".tiff"
        };

        public List<MetadataItem> ExtractMetadata(string imagePath)
        {
            var items = new List<MetadataItem>();

            try
            {
                IEnumerable<MetadataExtractor.Directory> directories = ImageMetadataReader.ReadMetadata(imagePath);

                foreach (var directory in directories)
                {
                    foreach (var tag in directory.Tags)
                    {
                        string tagName = tag.Name;
                        string dirName = directory.Name;

                        bool isPrivacyRisk = dirName.Contains("GPS", StringComparison.OrdinalIgnoreCase) ||
                                             SensitiveKeywords.Any(k => tagName.Contains(k, StringComparison.OrdinalIgnoreCase));

                        if (!isPrivacyRisk) continue;

                        string categoryLabel = dirName switch
                        {
                            var d when d.Contains("GPS", StringComparison.OrdinalIgnoreCase) => "Geolocation",
                            var d when d.Contains("IPTC", StringComparison.OrdinalIgnoreCase) => "Author / Identity",
                            var d when d.Contains("XMP", StringComparison.OrdinalIgnoreCase) => "Embedded History",
                            _ => tagName.Contains("Date", StringComparison.OrdinalIgnoreCase) || tagName.Contains("Time", StringComparison.OrdinalIgnoreCase)
                                 ? "Timestamp"
                                 : "Device / Hardware"
                        };

                        items.Add(new MetadataItem
                        {
                            Category = categoryLabel,
                            PropertyName = tag.Name,
                            CurrentValue = tag.Description ?? "N/A",
                            TagType = tag.Type,
                            DirectoryName = dirName,
                            IsMarkedForDeletion = true
                        });
                    }
                }
            }
            catch { }

            return items;
        }

        public bool StripSelectedMetadata(string sourcePath, string destinationPath, List<MetadataItem> itemsToStrip)
        {
            try
            {
                using var image = new MagickImage(sourcePath);
                image.AutoOrient();

                var allDetectedItems = ExtractMetadata(sourcePath);
                bool purgeAll = allDetectedItems.Count > 0 &&
                                allDetectedItems.All(d => itemsToStrip.Any(s => s.PropertyName == d.PropertyName && s.DirectoryName == d.DirectoryName));

                if (purgeAll)
                {
                    image.Strip();
                }
                else
                {
                    if (itemsToStrip.Any(i => i.DirectoryName.Contains("IPTC", StringComparison.OrdinalIgnoreCase)))
                    {
                        image.RemoveProfile("iptc");
                    }

                    if (itemsToStrip.Any(i => i.DirectoryName.Contains("XMP", StringComparison.OrdinalIgnoreCase)))
                    {
                        image.RemoveProfile("xmp");
                    }

                    var exifProfile = image.GetExifProfile();
                    if (exifProfile != null)
                    {
                        var markedTagIds = new HashSet<int>(itemsToStrip.Select(i => i.TagType));

                        var valuesToRemove = exifProfile.Values
                            .Where(val => markedTagIds.Contains((int)val.Tag) ||
                                          itemsToStrip.Any(item => val.Tag.ToString().Contains(item.PropertyName, StringComparison.OrdinalIgnoreCase) ||
                                                                   item.PropertyName.Contains(val.Tag.ToString(), StringComparison.OrdinalIgnoreCase)))
                            .ToList();

                        foreach (var val in valuesToRemove)
                        {
                            exifProfile.RemoveValue(val.Tag);
                        }

                        image.SetProfile(exifProfile);
                    }
                }

                image.Write(destinationPath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public async Task<int> SanitizeFolderAsync(
            string folderPath,
            BatchScrubProfile profile,
            IProgress<BatchProgressReport>? progress = null,
            CancellationToken ct = default)
        {
            if (!System.IO.Directory.Exists(folderPath)) return 0;

            var imageFiles = System.IO.Directory.EnumerateFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly)
                                      .Where(f => SupportedExtensions.Contains(Path.GetExtension(f)))
                                      .ToList();

            if (imageFiles.Count == 0) return 0;

            string outputDir = Path.Combine(folderPath, "sanitized");
            if (!System.IO.Directory.Exists(outputDir))
            {
                System.IO.Directory.CreateDirectory(outputDir);
            }

            int completed = 0;

            for (int i = 0; i < imageFiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();

                string filePath = imageFiles[i];
                string fileName = Path.GetFileName(filePath);
                string destPath = Path.Combine(outputDir, fileName);

                try
                {
                    await Task.Run(() =>
                    {
                        using var image = new MagickImage(filePath);
                        image.AutoOrient();

                        switch (profile)
                        {
                            case BatchScrubProfile.FullPurge:
                                image.Strip();
                                break;

                            case BatchScrubProfile.GpsOnly:
                                var exif = image.GetExifProfile();
                                if (exif != null)
                                {
                                    var gpsTags = exif.Values.Where(v => v.Tag.ToString().Contains("GPS", StringComparison.OrdinalIgnoreCase)).ToList();
                                    foreach (var tag in gpsTags)
                                    {
                                        exif.RemoveValue(tag.Tag);
                                    }
                                    image.SetProfile(exif);
                                }
                                break;

                            case BatchScrubProfile.HardwareAndIdentity:
                                image.RemoveProfile("iptc");
                                var devExif = image.GetExifProfile();
                                if (devExif != null)
                                {
                                    var targetNames = new[] { "Make", "Model", "SerialNumber", "Artist", "Copyright", "OwnerName" };
                                    var devTags = devExif.Values.Where(v => targetNames.Any(n => v.Tag.ToString().Contains(n, StringComparison.OrdinalIgnoreCase))).ToList();
                                    foreach (var tag in devTags)
                                    {
                                        devExif.RemoveValue(tag.Tag);
                                    }
                                    devExif.RemoveValue(ExifTag.Software);
                                    image.SetProfile(devExif);
                                }
                                break;
                        }

                        image.Write(destPath);
                    }, ct);

                    completed++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Resilient skipping of damaged or locked images
                }

                progress?.Report(new BatchProgressReport
                {
                    TotalFiles = imageFiles.Count,
                    ProcessedFiles = completed,
                    CurrentFileName = fileName
                });

                // Yield CPU slices to normalize thermal/power consumption
                await Task.Delay(10, ct);
            }

            return completed;
        }
    }
}