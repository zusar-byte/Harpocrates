using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Harpocrates
{
    public partial class SanitizerPage : Page
    {
        private readonly ImageMetadataService _metadataService;
        private readonly ObservableCollection<MetadataItem> _metadataEntries;
        private string? _loadedImagePath;

        public SanitizerPage()
        {
            InitializeComponent();
            _metadataService = new ImageMetadataService();
            _metadataEntries = new ObservableCollection<MetadataItem>();
            ExifMetadataGrid.ItemsSource = _metadataEntries;

            Loaded += SanitizerPage_Loaded;
            Unloaded += SanitizerPage_Unloaded;
        }

        private void SanitizerPage_Loaded(object sender, RoutedEventArgs e)
        {
            // Subscribe to global batch bus
            AppSessionState.BatchProgressUpdated += OnBatchProgressUpdated;
            AppSessionState.BatchCompleted += OnBatchCompleted;

            // Restore active batch UI if navigating back during an ongoing run
            if (AppSessionState.IsBatchProcessing)
            {
                BatchFolderButton.IsEnabled = false;
                DropZoneCard.IsEnabled = false;
                BatchOverlay.Visibility = Visibility.Visible;

                if (AppSessionState.CurrentBatchProgress != null)
                {
                    OnBatchProgressUpdated(AppSessionState.CurrentBatchProgress);
                }
            }
        }

        private void SanitizerPage_Unloaded(object sender, RoutedEventArgs e)
        {
            AppSessionState.BatchProgressUpdated -= OnBatchProgressUpdated;
            AppSessionState.BatchCompleted -= OnBatchCompleted;
        }

        private void OnBatchProgressUpdated(BatchProgressReport report)
        {
            Dispatcher.InvokeAsync(() =>
            {
                BatchProgressBar.Maximum = report.TotalFiles;
                BatchProgressBar.Value = report.ProcessedFiles;
                BatchCountText.Text = $"{report.ProcessedFiles} / {report.TotalFiles}";
                BatchCurrentFileText.Text = $"Sanitizing: {report.CurrentFileName}";
            });
        }

        private void OnBatchCompleted()
        {
            Dispatcher.InvokeAsync(() =>
            {
                BatchOverlay.Visibility = Visibility.Collapsed;
                BatchFolderButton.IsEnabled = true;
                DropZoneCard.IsEnabled = true;
            });
        }

        private async void BatchFolderButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (AppSessionState.IsBatchProcessing) return;

            var dialog = new OpenFolderDialog
            {
                Title = "Select Folder to Batch Sanitize",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                Multiselect = false
            };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            {
                await StartBatchSanitizationAsync(dialog.FolderName);
            }
        }

        private async Task StartBatchSanitizationAsync(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return;

            AppSessionState.IsBatchProcessing = true;
            AppSessionState.BatchCts = new CancellationTokenSource();

            AbortBatchButton.IsEnabled = true;
            BatchFolderButton.IsEnabled = false;
            DropZoneCard.IsEnabled = false;
            BatchOverlay.Visibility = Visibility.Visible;
            BatchProgressBar.Value = 0;
            BatchCountText.Text = "0 / 0";
            BatchCurrentFileText.Text = "Scanning folder...";

            var progress = new Progress<BatchProgressReport>(report =>
            {
                AppSessionState.ReportBatchProgress(report);
            });

            try
            {
                int count = await _metadataService.SanitizeFolderAsync(
                    folderPath,
                    BatchScrubProfile.FullPurge,
                    progress,
                    AppSessionState.BatchCts.Token);

                AppSessionState.FinishBatch();

                if (count > 0)
                {
                    AppSessionState.AddPhotosCleaned(count);
                    StatusPathText.Text = $"Batch complete: {count} images sanitized into '\\sanitized'.";
                    ModernDialog.Show(
                        "Success",
                        $"Successfully sanitized {count} image(s) and saved clean copies to the '\\sanitized' subfolder.",
                        DialogType.Success);
                }
                else
                {
                    StatusPathText.Text = "Batch finished: No images processed.";
                    ModernDialog.Show(
                        "No Images Found",
                        "No supported image files (.jpg, .png, .webp, .tif) were found in the selected folder.",
                        DialogType.Information);
                }
            }
            catch (OperationCanceledException)
            {
                AppSessionState.FinishBatch();
                StatusPathText.Text = "Batch operation aborted by user.";
                ModernDialog.Show(
                    "Operation Aborted",
                    "Batch sanitization was aborted by the user. Already processed images remain saved in '\\sanitized'.",
                    DialogType.Warning);
            }
            catch (Exception ex)
            {
                AppSessionState.FinishBatch();
                StatusPathText.Text = $"Batch error: {ex.Message}";
                ModernDialog.Show(
                    "Sanitization Error",
                    $"An error occurred during batch sanitization:\n{ex.Message}",
                    DialogType.Error);
            }
        }

        private void AbortBatchButton_Click(object sender, RoutedEventArgs e)
        {
            AppSessionState.BatchCts?.Cancel();
            BatchCurrentFileText.Text = "Aborting remaining images...";
            AbortBatchButton.IsEnabled = false;
        }

        // Single image handlers
        private void DropZoneCard_Click(object sender, RoutedEventArgs e)
        {
            PickImage();
        }

        private void PickImageButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            PickImage();
        }

        private void PickImage()
        {
            if (AppSessionState.IsBatchProcessing) return;

            var openFileDialog = new OpenFileDialog
            {
                Title = "Select Image to Inspect",
                Filter = "Image Files (*.jpg;*.jpeg;*.png;*.webp;*.tif;*.tiff)|*.jpg;*.jpeg;*.png;*.webp;*.tif;*.tiff|All Files (*.*)|*.*"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                LoadImageFile(openFileDialog.FileName);
            }
        }

        private void DropZone_DragEnter(object sender, DragEventArgs e)
        {
            if (!AppSessionState.IsBatchProcessing && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
        }

        private void DropZone_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = (!AppSessionState.IsBatchProcessing && e.Data.GetDataPresent(DataFormats.FileDrop))
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private async void DropZone_Drop(object sender, DragEventArgs e)
        {
            if (AppSessionState.IsBatchProcessing) return;

            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files.Length > 0)
                {
                    if (Directory.Exists(files[0]))
                    {
                        await StartBatchSanitizationAsync(files[0]);
                    }
                    else if (File.Exists(files[0]))
                    {
                        LoadImageFile(files[0]);
                    }
                }
            }
        }

        private void LoadImageFile(string filePath)
        {
            _loadedImagePath = filePath;
            _metadataEntries.Clear();

            string fileName = Path.GetFileName(filePath);
            PreviewFileNameText.Text = fileName;

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(filePath);
                bitmap.DecodePixelWidth = 800; // Constrains in-memory rendering without affecting the raw image file
                bitmap.EndInit();
                bitmap.Freeze();

                ImagePreviewControl.Source = bitmap;
                PlaceholderContainer.Visibility = Visibility.Collapsed;
                PreviewContainer.Visibility = Visibility.Visible;
            }
            catch
            {
                PlaceholderContainer.Visibility = Visibility.Visible;
                PreviewContainer.Visibility = Visibility.Collapsed;
            }

            StatusPathText.Text = $"Analyzing: {filePath}";
            var report = _metadataService.ExtractMetadata(filePath);

            foreach (var item in report)
            {
                item.PropertyChanged += (s, e) => UpdateSelectAllState();
                _metadataEntries.Add(item);
            }

            if (_metadataEntries.Count == 0)
            {
                StatusPathText.Text = $"Clean: Zero sensitive metadata tags detected in '{fileName}'.";
                PurgeButton.IsEnabled = false;
                SelectAllCheckBox.IsChecked = false;
            }
            else
            {
                StatusPathText.Text = $"Detected {_metadataEntries.Count} privacy-sensitive tag(s). Ready to purge.";
                PurgeButton.IsEnabled = true;
                SelectAllCheckBox.IsChecked = true;
            }
        }

        private void UpdateSelectAllState()
        {
            if (_metadataEntries.Count == 0)
            {
                SelectAllCheckBox.IsChecked = false;
                PurgeButton.IsEnabled = false;
                return;
            }

            int checkedCount = _metadataEntries.Count(x => x.IsMarkedForDeletion);

            if (checkedCount == _metadataEntries.Count)
            {
                SelectAllCheckBox.IsChecked = true;
                PurgeButton.IsEnabled = true;
            }
            else if (checkedCount == 0)
            {
                SelectAllCheckBox.IsChecked = false;
                PurgeButton.IsEnabled = false;
            }
            else
            {
                SelectAllCheckBox.IsChecked = null;
                PurgeButton.IsEnabled = true;
            }
        }

        private void SelectAllCheckBox_Click(object sender, RoutedEventArgs e)
        {
            bool selectAll = SelectAllCheckBox.IsChecked == true;
            foreach (var item in _metadataEntries)
            {
                item.IsMarkedForDeletion = selectAll;
            }
            PurgeButton.IsEnabled = selectAll;
        }

        private void RowCheckBox_Click(object sender, RoutedEventArgs e)
        {
            UpdateSelectAllState();
        }

        private void ExifMetadataGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var dep = (DependencyObject)e.OriginalSource;

            while (dep != null && !(dep is DataGridRow))
            {
                if (dep is CheckBox) return;
                dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
            }

            if (dep is DataGridRow row && row.Item is MetadataItem item)
            {
                item.IsMarkedForDeletion = !item.IsMarkedForDeletion;
                UpdateSelectAllState();
                e.Handled = true;
            }
        }

        private void PurgeButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_loadedImagePath) || !File.Exists(_loadedImagePath))
                return;

            var markedItems = _metadataEntries.Where(x => x.IsMarkedForDeletion).ToList();
            if (markedItems.Count == 0) return;

            string dir = Path.GetDirectoryName(_loadedImagePath) ?? string.Empty;
            string rawName = Path.GetFileNameWithoutExtension(_loadedImagePath);
            string ext = Path.GetExtension(_loadedImagePath);

            var saveFileDialog = new SaveFileDialog
            {
                Title = "Save Sanitized Image Copy",
                InitialDirectory = dir,
                FileName = $"{rawName}_sanitized{ext}",
                Filter = $"Same Format (*{ext})|*{ext}"
            };

            if (saveFileDialog.ShowDialog() == true)
            {
                bool success = _metadataService.StripSelectedMetadata(_loadedImagePath, saveFileDialog.FileName, markedItems);

                if (success)
                {
                    AppSessionState.AddPhotosCleaned(1);
                    StatusPathText.Text = $"Exported: {saveFileDialog.FileName}";
                    ModernDialog.Show(
                        "Success",
                        $"Stripped {markedItems.Count} metadata tag(s) and exported clean copy to:\n{Path.GetFileName(saveFileDialog.FileName)}",
                        DialogType.Success);
                }
                else
                {
                    StatusPathText.Text = "Sanitization failed.";
                    ModernDialog.Show(
                        "Sanitization Failed",
                        "Unable to strip metadata from the selected image. Ensure the file is not locked or corrupted.",
                        DialogType.Error);
                }
            }
        }
    }
}