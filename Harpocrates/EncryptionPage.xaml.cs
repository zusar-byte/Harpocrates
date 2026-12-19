using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Wpf.Ui.Controls;

using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBox = Harpocrates.ModernDialog;

namespace Harpocrates
{
    public partial class EncryptionPage : Page
    {
        private readonly CryptoEngine _cryptoEngine;
        private readonly MasterAuthService _authService;
        private string? _selectedTargetPath;
        private bool _isTargetDirectory;
        private CancellationTokenSource? _cryptoCts;

        public EncryptionPage()
        {
            InitializeComponent();
            _cryptoEngine = new CryptoEngine();
            _authService = new MasterAuthService();
        }

        #region Ingestion Handlers (Drop & Pickers)

        private void DropZoneCard_Click(object sender, RoutedEventArgs e)
        {
            PickFile();
        }

        private void PickFileButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            PickFile();
        }

        private void PickFolderButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            PickFolder();
        }

        private void PickFile()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select File to Encrypt or Decrypt",
                Filter = "All Files (*.*)|*.*|Harpocrates Containers (*.harp)|*.harp"
            };

            if (dialog.ShowDialog() == true)
            {
                SetTarget(dialog.FileName);
            }
        }

        private void PickFolder()
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Select Target Folder to Encrypt or Decrypt",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Multiselect = false
            };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            {
                SetTarget(dialog.FolderName);
            }
        }

        private void DropZone_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effects = DragDropEffects.Copy;
        }

        private void DropZone_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void DropZone_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var dropped = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (dropped.Length > 0 && (File.Exists(dropped[0]) || Directory.Exists(dropped[0])))
                {
                    SetTarget(dropped[0]);
                }
            }
        }

        #endregion

        #region Target Analysis & UI Updating

        private void SetTarget(string path)
        {
            _selectedTargetPath = path;
            _isTargetDirectory = Directory.Exists(path);

            TargetTitleText.Text = Path.GetFileName(path);
            TargetSubtitleText.Text = path;
            OpenLocationButton.IsEnabled = true;

            if (_isTargetDirectory)
            {
                DropIcon.Symbol = SymbolRegular.Folder24;
                TargetTypeLabel.Text = "Directory / Folder";

                var allFiles = GetUserFiles(path);
                int harpCount = allFiles.Count(f => f.EndsWith(".harp", StringComparison.OrdinalIgnoreCase));
                int plainCount = allFiles.Length - harpCount;

                ObjectCountLabel.Text = $"{allFiles.Length} files ({harpCount} .harp, {plainCount} plain)";

                if (harpCount > 0 && plainCount == 0)
                {
                    ActionRecommendationLabel.Text = "Decrypt Container Folder";
                    ActionRecommendationLabel.Foreground = System.Windows.Media.Brushes.DodgerBlue;
                    DecryptButton.IsEnabled = true;
                    EncryptButton.IsEnabled = false;
                }
                else
                {
                    ActionRecommendationLabel.Text = "Encrypt Contents";
                    ActionRecommendationLabel.Foreground = System.Windows.Media.Brushes.MediumSeaGreen;
                    EncryptButton.IsEnabled = true;
                    DecryptButton.IsEnabled = harpCount > 0;
                }
            }
            else
            {
                DropIcon.Symbol = SymbolRegular.DocumentLock24;
                TargetTypeLabel.Text = "Single File";
                ObjectCountLabel.Text = "1 file";

                if (path.EndsWith(".harp", StringComparison.OrdinalIgnoreCase))
                {
                    ActionRecommendationLabel.Text = "Encrypted Container -> Decrypt";
                    ActionRecommendationLabel.Foreground = System.Windows.Media.Brushes.DodgerBlue;
                    DecryptButton.IsEnabled = true;
                    EncryptButton.IsEnabled = false;
                }
                else
                {
                    ActionRecommendationLabel.Text = "Plain File -> Encrypt";
                    ActionRecommendationLabel.Foreground = System.Windows.Media.Brushes.MediumSeaGreen;
                    EncryptButton.IsEnabled = true;
                    DecryptButton.IsEnabled = false;
                }
            }

            StatusLabel.Text = $"Loaded '{Path.GetFileName(path)}'. Enter Master Password and choose action.";
            AuthPasswordBox.Focus();
        }

        private static string[] GetUserFiles(string folderPath)
        {
            return Directory.EnumerateFiles(folderPath, "*.*", SearchOption.AllDirectories)
                .Where(f =>
                {
                    var name = Path.GetFileName(f);
                    if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase))
                        return false;

                    try
                    {
                        return !File.GetAttributes(f).HasFlag(FileAttributes.System);
                    }
                    catch
                    {
                        return false;
                    }
                })
                .ToArray();
        }

        #endregion

        #region Execution & Master Password Check

        private void OpenLocationButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_selectedTargetPath)) return;

            try
            {
                if (Directory.Exists(_selectedTargetPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = _selectedTargetPath,
                        UseShellExecute = true
                    });
                }
                else if (File.Exists(_selectedTargetPath))
                {
                    var psi = new ProcessStartInfo("explorer.exe")
                    {
                        UseShellExecute = true
                    };
                    psi.ArgumentList.Add($"/select,{_selectedTargetPath}");
                    Process.Start(psi);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Unable to open target in Explorer:\n{ex.Message}",
                    "Explorer Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void AuthPasswordBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                if (EncryptButton.IsEnabled) EncryptButton_Click(sender, e);
                else if (DecryptButton.IsEnabled) DecryptButton_Click(sender, e);
            }
        }

        private async void EncryptButton_Click(object sender, RoutedEventArgs e)
        {
            await RunCryptoTaskAsync(isEncrypt: true);
        }

        private async void DecryptButton_Click(object sender, RoutedEventArgs e)
        {
            await RunCryptoTaskAsync(isEncrypt: false);
        }

        private void AbortCryptoButton_Click(object sender, RoutedEventArgs e)
        {
            _cryptoCts?.Cancel();
            CryptoCurrentFileText.Text = "Aborting operation...";
            AbortCryptoButton.IsEnabled = false;
        }

        private async Task RunCryptoTaskAsync(bool isEncrypt)
        {
            if (string.IsNullOrWhiteSpace(_selectedTargetPath))
                return;

            string password = AuthPasswordBox.Password;

            if (string.IsNullOrWhiteSpace(password))
            {
                MessageBox.Show(
                    "Please enter the Master Password to proceed.",
                    "Authentication Required",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                AuthPasswordBox.Focus();
                return;
            }

            if (!_authService.ValidateMasterPassword(password))
            {
                MessageBox.Show(
                    "Incorrect Master Password. Access denied.",
                    "Authentication Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                AuthPasswordBox.Clear();
                AuthPasswordBox.Focus();
                StatusLabel.Text = "Authentication failed: Invalid Master Password.";
                return;
            }

            string actionWord = isEncrypt ? "Encrypting" : "Decrypting";
            CryptoOverlayTitle.Text = $"{actionWord} in Progress";
            AbortCryptoButton.IsEnabled = true;

            string[] targetFiles;
            if (_isTargetDirectory)
            {
                var allFiles = GetUserFiles(_selectedTargetPath);
                targetFiles = isEncrypt
                    ? allFiles.Where(f => !f.EndsWith(".harp", StringComparison.OrdinalIgnoreCase)).ToArray()
                    : allFiles.Where(f => f.EndsWith(".harp", StringComparison.OrdinalIgnoreCase)).ToArray();
            }
            else
            {
                targetFiles = new[] { _selectedTargetPath };
            }

            if (targetFiles.Length == 0)
            {
                MessageBox.Show(
                    $"No eligible files found to {actionWord.ToLower()}.",
                    "Information",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            _cryptoCts = new CancellationTokenSource();
            var ct = _cryptoCts.Token;

            CryptoProgressBar.Maximum = targetFiles.Length;
            CryptoProgressBar.Value = 0;
            CryptoCountText.Text = $"0 / {targetFiles.Length}";
            CryptoCurrentFileText.Text = $"Preparing {targetFiles.Length} item(s)...";

            SetUiBusy(true);

            bool hasFailures = false;
            bool wasAborted = false;
            int processedCount = 0;
            const int MinHeaderSize = 5 + 16 + 16 + 32;

            await Task.Run(() =>
            {
                for (int i = 0; i < targetFiles.Length; i++)
                {
                    if (ct.IsCancellationRequested)
                    {
                        wasAborted = true;
                        break;
                    }

                    string file = targetFiles[i];
                    string fileName = Path.GetFileName(file);

                    Dispatcher.InvokeAsync(() =>
                    {
                        CryptoCurrentFileText.Text = $"{actionWord}: {fileName}";
                        CryptoProgressBar.Value = processedCount;
                        CryptoCountText.Text = $"{processedCount} / {targetFiles.Length}";
                    });

                    try
                    {
                        if (isEncrypt)
                        {
                            string outPath = file + ".harp";
                            _cryptoEngine.EncryptFile(file, outPath, password);

                            if (File.Exists(outPath) && new FileInfo(outPath).Length >= MinHeaderSize)
                            {
                                File.Delete(file);
                                processedCount++;
                            }
                            else
                            {
                                hasFailures = true;
                            }
                        }
                        else
                        {
                            if (file.EndsWith(".harp", StringComparison.OrdinalIgnoreCase))
                            {
                                string outPath = file[..^5];
                                bool success = _cryptoEngine.DecryptFile(file, outPath, password);
                                if (success && File.Exists(outPath))
                                {
                                    File.Delete(file);
                                    processedCount++;
                                }
                                else
                                {
                                    hasFailures = true;
                                }
                            }
                        }
                    }
                    catch
                    {
                        hasFailures = true;
                    }
                }
            });

            SetUiBusy(false);
            AuthPasswordBox.Clear();
            _cryptoCts?.Dispose();
            _cryptoCts = null;

            string targetDisplayName = Path.GetFileName(_selectedTargetPath);
            if (processedCount > 0)
            {
                if (isEncrypt)
                {
                    if (_isTargetDirectory)
                        AppSessionState.AddFilesEncrypted(processedCount, targetDisplayName);
                    else
                        AppSessionState.AddFileEncrypted(targetDisplayName);
                }
                else
                {
                    if (_isTargetDirectory)
                        AppSessionState.AddFilesDecrypted(processedCount, targetDisplayName);
                    else if (targetDisplayName.EndsWith(".harp", StringComparison.OrdinalIgnoreCase))
                        AppSessionState.AddFileDecrypted(targetDisplayName[..^5]);
                }
            }

            if (wasAborted)
            {
                StatusLabel.Text = $"Operation aborted by user. Processed {processedCount} of {targetFiles.Length} items.";
                MessageBox.Show(
                    $"Operation aborted. Completed {processedCount} of {targetFiles.Length} items safely.",
                    "Operation Aborted",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            else if (hasFailures)
            {
                StatusLabel.Text = "Operation finished with integrity or decryption errors on some files.";
                MessageBox.Show(
                    "Operation encountered integrity or decryption errors on one or more files. Original sources were preserved for failed items.",
                    "Integrity / Decryption Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            else
            {
                StatusLabel.Text = $"Successfully completed {actionWord.ToLower()} on {processedCount} item(s).";
                MessageBox.Show(
                    $"Successfully completed {actionWord.ToLower()} operation on {processedCount} item(s).",
                    "Success",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            if (!string.IsNullOrWhiteSpace(_selectedTargetPath))
            {
                string target = _isTargetDirectory
                    ? _selectedTargetPath
                    : (isEncrypt
                        ? _selectedTargetPath + ".harp"
                        : (_selectedTargetPath.EndsWith(".harp", StringComparison.OrdinalIgnoreCase)
                            ? _selectedTargetPath[..^5]
                            : _selectedTargetPath));

                if (File.Exists(target) || Directory.Exists(target))
                {
                    SetTarget(target);
                }
            }
        }

        private void SetUiBusy(bool isBusy)
        {
            CryptoOverlay.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
            DropZoneCard.IsEnabled = !isBusy;
            EncryptButton.IsEnabled = !isBusy;
            DecryptButton.IsEnabled = !isBusy;
            OpenLocationButton.IsEnabled = !isBusy && !string.IsNullOrWhiteSpace(_selectedTargetPath);
            AuthPasswordBox.IsEnabled = !isBusy;
        }

        #endregion
    }
}