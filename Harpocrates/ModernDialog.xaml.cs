using System.Linq;
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace Harpocrates
{
    public enum DialogType
    {
        Information,
        Success,
        Warning,
        Error,
        Confirmation
    }

    public partial class ModernDialog : Window
    {
        public bool ResultConfirmed { get; private set; }

        public ModernDialog(string title, string message, DialogType type = DialogType.Information)
        {
            InitializeComponent();

            var activeWindow = Application.Current?.Windows
                .OfType<Window>()
                .FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

            if (activeWindow != null && activeWindow != this && activeWindow.IsVisible)
            {
                Owner = activeWindow;
                Topmost = activeWindow.Topmost;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                Topmost = true;
            }

            TitleText.Text = title;
            MessageText.Text = message;

            ConfigureType(type);
        }

        private void ConfigureType(DialogType type)
        {
            switch (type)
            {
                case DialogType.Success:
                    DialogIcon.Symbol = SymbolRegular.CheckmarkCircle24;
                    DialogIcon.Foreground = new SolidColorBrush(Color.FromRgb(52, 199, 89)); // Emerald Green
                    break;
                case DialogType.Warning:
                    DialogIcon.Symbol = SymbolRegular.Warning24;
                    DialogIcon.Foreground = new SolidColorBrush(Color.FromRgb(255, 179, 0)); // Amber
                    break;
                case DialogType.Error:
                    DialogIcon.Symbol = SymbolRegular.DismissCircle24;
                    DialogIcon.Foreground = new SolidColorBrush(Color.FromRgb(248, 81, 73)); // Red
                    break;
                case DialogType.Confirmation:
                    DialogIcon.Symbol = SymbolRegular.QuestionCircle24;
                    DialogIcon.Foreground = new SolidColorBrush(Color.FromRgb(0, 210, 255)); // Cyan
                    CancelBtn.Visibility = Visibility.Visible;
                    OkBtn.Content = "Confirm";
                    break;
                default:
                    DialogIcon.Symbol = SymbolRegular.Info24;
                    DialogIcon.Foreground = new SolidColorBrush(Color.FromRgb(0, 210, 255));
                    break;
            }
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            ResultConfirmed = true;
            DialogResult = true;
            Close();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            ResultConfirmed = false;
            DialogResult = false;
            Close();
        }

        public static bool Show(string title, string message, DialogType type = DialogType.Information)
        {
            var dialog = new ModernDialog(title, message, type);
            dialog.ShowDialog();
            return dialog.ResultConfirmed;
        }

        public static System.Windows.MessageBoxResult Show(
            string messageBoxText,
            string caption = "Harpocrates",
            System.Windows.MessageBoxButton button = System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage icon = System.Windows.MessageBoxImage.None)
        {
            DialogType type = icon switch
            {
                System.Windows.MessageBoxImage.Error or System.Windows.MessageBoxImage.Stop or System.Windows.MessageBoxImage.Hand => DialogType.Error,
                System.Windows.MessageBoxImage.Warning or System.Windows.MessageBoxImage.Exclamation => DialogType.Warning,
                System.Windows.MessageBoxImage.Information or System.Windows.MessageBoxImage.Asterisk => DialogType.Information,
                _ => DialogType.Information
            };

            var dialog = new ModernDialog(caption, messageBoxText, type);

            if (button == System.Windows.MessageBoxButton.YesNo || button == System.Windows.MessageBoxButton.OKCancel)
            {
                dialog.ConfigureType(DialogType.Confirmation);
                if (button == System.Windows.MessageBoxButton.YesNo)
                {
                    dialog.CancelBtn.Content = "No";
                    dialog.OkBtn.Content = "Yes";
                }
            }

            dialog.ShowDialog();

            if (button == System.Windows.MessageBoxButton.YesNo)
            {
                return dialog.ResultConfirmed ? System.Windows.MessageBoxResult.Yes : System.Windows.MessageBoxResult.No;
            }

            return dialog.ResultConfirmed ? System.Windows.MessageBoxResult.OK : System.Windows.MessageBoxResult.Cancel;
        }

        public static System.Windows.MessageBoxResult Show(string messageBoxText)
        {
            return Show(messageBoxText, "Harpocrates", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.None);
        }
    }
}