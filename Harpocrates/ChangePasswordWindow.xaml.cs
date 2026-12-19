using System.Windows;
using System.Windows.Media;
using MessageBox = Harpocrates.ModernDialog;

namespace Harpocrates
{
    public partial class ChangePasswordWindow : Window
    {
        private readonly MasterAuthService _authService;

        public ChangePasswordWindow()
        {
            InitializeComponent();
            _authService = new MasterAuthService();
            CurrentPasswordBox.Focus();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            StatusMessage.Foreground = new SolidColorBrush(Color.FromRgb(255, 82, 82));
            StatusMessage.Text = string.Empty;

            string currentPass = CurrentPasswordBox.Password;
            string newPass = NewPasswordBox.Password;
            string confirmPass = ConfirmNewPasswordBox.Password;

            if (string.IsNullOrWhiteSpace(currentPass))
            {
                StatusMessage.Text = "Please enter your current password.";
                return;
            }

            if (string.IsNullOrWhiteSpace(newPass) || newPass.Length < 8)
            {
                StatusMessage.Text = "New password must be at least 8 characters long.";
                return;
            }

            if (newPass == currentPass)
            {
                StatusMessage.Text = "New password cannot match the current password.";
                return;
            }

            if (newPass != confirmPass)
            {
                StatusMessage.Text = "New passwords do not match.";
                return;
            }

            // Verify current & update record securely
            bool success = _authService.ChangeMasterPassword(currentPass, newPass);

            if (success)
            {
                MessageBox.Show("Master Password updated successfully!", "Security", MessageBoxButton.OK, MessageBoxImage.Information);
                this.Close();
            }
            else
            {
                StatusMessage.Text = "Current password is incorrect.";
                CurrentPasswordBox.Clear();
                CurrentPasswordBox.Focus();
            }
        }
    }
}