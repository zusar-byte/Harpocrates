using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Harpocrates
{
    public partial class SettingsPage : Page
    {
        private const string ContactEmail = "harpocrates.app.rare159@passinbox.com";
        private readonly MasterAuthService _authService;
        private readonly ObservableCollection<WhitelistItem> _whitelistCollection = new();

        public SettingsPage()
        {
            InitializeComponent();
            _authService = new MasterAuthService();
            WhitelistItemsList.ItemsSource = _whitelistCollection;

            LoadSecurityState();
            RefreshWhitelistView();
        }

        private void LoadSecurityState()
        {
            bool hasPassword = _authService.IsMasterPasswordConfigured();
            bool isPromptEnabled = _authService.IsAuthPromptEnabled();

            MasterPasswordToggle.IsChecked = isPromptEnabled;
            ChangePasswordCard.Visibility = hasPassword ? Visibility.Visible : Visibility.Collapsed;

            // Broadcasts the updated auth state to OverviewPage immediately
            AppSessionState.NotifySecuritySettingsChanged();
        }

        private void RefreshWhitelistView()
        {
            _whitelistCollection.Clear();
            var items = WhitelistService.LoadWhitelist();
            foreach (var item in items)
            {
                _whitelistCollection.Add(item);
            }

            EmptyWhitelistText.Visibility = _whitelistCollection.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void AddWhitelistAppBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select Application Executable to Whitelist",
                Filter = "Executable Files (*.exe)|*.exe|All Files (*.*)|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
            };

            if (dialog.ShowDialog() == true)
            {
                WhitelistService.AddApplication(dialog.FileName);
                RefreshWhitelistView();
            }
        }

        private void RemoveWhitelistAppBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is string procName)
            {
                WhitelistService.RemoveApplication(procName);
                RefreshWhitelistView();
            }
        }

        private void MasterPasswordToggle_Click(object sender, RoutedEventArgs e)
        {
            bool isEnabling = MasterPasswordToggle.IsChecked == true;

            if (isEnabling)
            {
                if (!_authService.IsMasterPasswordConfigured())
                {
                    var setupDialog = new MainWindow(AuthMode.Startup)
                    {
                        Owner = Window.GetWindow(this)
                    };
                    setupDialog.ShowDialog();
                }
                else
                {
                    _authService.SetAuthPromptEnabled(true);
                }

                LoadSecurityState();
            }
            else
            {
                var verifyDialog = new MainWindow(AuthMode.Verify)
                {
                    Owner = Window.GetWindow(this)
                };

                bool? result = verifyDialog.ShowDialog();

                if (result == true && verifyDialog.IsAuthenticated)
                {
                    _authService.SetAuthPromptEnabled(false);
                    LoadSecurityState();
                }
                else
                {
                    MasterPasswordToggle.IsChecked = true;
                }
            }
        }

        private void ChangePasswordButton_Click(object sender, RoutedEventArgs e)
        {
            var changePassDialog = new ChangePasswordWindow
            {
                Owner = Window.GetWindow(this)
            };
            changePassDialog.ShowDialog();
            LoadSecurityState();
        }

        private async void OpenEmailProvider_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem item || item.Tag is not string provider)
                return;

            string encodedEmail = Uri.EscapeDataString(ContactEmail);
            string encodedSubject = Uri.EscapeDataString("Harpocrates v1.0.0 - Feedback");

            string url = provider switch
            {
                "gmail" => $"https://mail.google.com/mail/?view=cm&to={encodedEmail}&su={encodedSubject}",
                "outlook" => $"https://outlook.live.com/mail/0/deeplink/compose?to={encodedEmail}&subject={encodedSubject}",
                "proton" => "https://mail.proton.me",
                _ => $"mailto:{ContactEmail}?subject={encodedSubject}"
            };

            // Also copy to clipboard for Proton Web since encrypted webmail doesn't auto-fill 'To' from query params
            if (provider == "proton")
            {
                await FlashCopyFeedbackAsync();
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }

        private async void CopyContactEmailBtn_Click(object sender, RoutedEventArgs e)
        {
            await FlashCopyFeedbackAsync();
        }

        private async Task FlashCopyFeedbackAsync()
        {
            Clipboard.SetText(ContactEmail);

            CopyContactEmailBtn.IsEnabled = false;
            CopyContactEmailBtn.Content = "Copied!";
            await Task.Delay(1500);
            CopyContactEmailBtn.Content = "Copy";
            CopyContactEmailBtn.IsEnabled = true;
        }
    }
}