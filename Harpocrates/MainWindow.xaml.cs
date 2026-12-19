using System.Windows;
using System.Windows.Input;
using MessageBox = Harpocrates.ModernDialog;
using Application = System.Windows.Application;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Harpocrates
{
    public enum AuthMode
    {
        Startup,
        Verify
    }

    public partial class MainWindow : Window
    {
        private readonly MasterAuthService _authService;
        private bool _isFirstTimeSetup;
        private int _failedAttempts = 0;
        private const int MaxAttempts = 3;

        public AuthMode CurrentMode { get; private set; }
        public bool IsAuthenticated { get; private set; }

        public MainWindow(AuthMode mode = AuthMode.Startup)
        {
            InitializeComponent();
            _authService = new MasterAuthService();
            CurrentMode = mode;

            CheckSetupState();
        }

        private void CheckSetupState()
        {
            _isFirstTimeSetup = !_authService.IsMasterPasswordConfigured();

            if (_isFirstTimeSetup)
            {
                SubtitleText.Text = "Create your Master Password to get started";
                ConfirmPasswordPanel.Visibility = Visibility.Visible;
                ActionButton.Content = "Set Master Password & Open";
            }
            else if (CurrentMode == AuthMode.Verify)
            {
                SubtitleText.Text = "Enter Master Password to confirm security change";
                ConfirmPasswordPanel.Visibility = Visibility.Collapsed;
                ActionButton.Content = "Confirm Action";
            }
            else
            {
                SubtitleText.Text = "Enter Master Password to access your tools";
                ConfirmPasswordPanel.Visibility = Visibility.Collapsed;
                ActionButton.Content = "Unlock Dashboard";
            }

            MasterPasswordBox.Focus();
        }

        private void ActionButton_Click(object sender, RoutedEventArgs e)
        {
            ProcessAuth();
        }

        private void MasterPasswordBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ProcessAuth();
            }
        }

        private void ProcessAuth()
        {
            ErrorMessageText.Text = string.Empty;
            string password = MasterPasswordBox.Password;

            if (_isFirstTimeSetup)
            {
                string confirm = ConfirmPasswordBox.Password;

                if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
                {
                    ErrorMessageText.Text = "Password must be at least 8 characters long.";
                    return;
                }

                if (password != confirm)
                {
                    ErrorMessageText.Text = "Passwords do not match. Please try again.";
                    return;
                }

                _authService.RegisterMasterPassword(password);
                IsAuthenticated = true;

                if (CurrentMode == AuthMode.Startup && Owner == null)
                {
                    LaunchDashboard();
                }
                else
                {
                    DialogResult = true;
                    Close();
                }
            }
            else
            {
                if (_authService.ValidateMasterPassword(password))
                {
                    IsAuthenticated = true;

                    if (CurrentMode == AuthMode.Startup)
                    {
                        LaunchDashboard();
                    }
                    else
                    {
                        DialogResult = true;
                        Close();
                    }
                }
                else
                {
                    _failedAttempts++;
                    int remaining = MaxAttempts - _failedAttempts;

                    if (remaining <= 0)
                    {
                        if (CurrentMode == AuthMode.Verify)
                        {
                            MessageBox.Show(
                                "Maximum attempts exceeded. Action cancelled.",
                                "Security Lockout",
                                System.Windows.MessageBoxButton.OK,
                                System.Windows.MessageBoxImage.Stop);

                            IsAuthenticated = false;
                            DialogResult = false;
                            Close();
                        }
                        else
                        {
                            MessageBox.Show(
                                "Maximum attempts exceeded. Application closing for security.",
                                "Security Lockout",
                                System.Windows.MessageBoxButton.OK,
                                System.Windows.MessageBoxImage.Stop);

                            Application.Current.Shutdown();
                        }
                    }
                    else
                    {
                        ErrorMessageText.Text = $"Incorrect password. {remaining} attempt(s) remaining.";
                        MasterPasswordBox.Clear();
                        MasterPasswordBox.Focus();
                    }
                }
            }
        }

        private void LaunchDashboard()
        {
            var dashboard = new DashboardPage();
            dashboard.Show();
            Close();
        }
    }
}