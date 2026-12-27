using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace LocalShortsDownloader.UI
{
    public partial class SettingsWindow : Window
    {
        private readonly string _baseDir;
        public AppSettings ResultSettings { get; private set; }

        public SettingsWindow(string baseDir, AppSettings currentSettings)
        {
            InitializeComponent();
            _baseDir = baseDir;
            ResultSettings = currentSettings;

            LoadIntoControls(currentSettings);
            UpdateCookiesStatus();
        }

        private void LoadIntoControls(AppSettings s)
        {
            DownloadDirBox.Text = s.DownloadDirectory;

            switch (s.AuthType)
            {
                case AuthMode.Browser:
                    AuthBrowserRadio.IsChecked = true;
                    break;
                case AuthMode.CookiesFile:
                    AuthCookiesFileRadio.IsChecked = true;
                    break;
                case AuthMode.None:
                    AuthNoneRadio.IsChecked = true;
                    break;
            }

            BrowserNameBox.Text = s.BrowserName;

            switch (s.FormatMode)
            {
                case DownloadFormatMode.VideoAndAudio:
                    FmtVideoAudioRadio.IsChecked = true;
                    break;
                case DownloadFormatMode.AudioOnlyMp3:
                    FmtAudioMp3Radio.IsChecked = true;
                    break;
                case DownloadFormatMode.AudioOnlyM4a:
                    FmtAudioM4aRadio.IsChecked = true;
                    break;
                case DownloadFormatMode.VideoOnly:
                    FmtVideoOnlyRadio.IsChecked = true;
                    break;
            }

            switch (s.FileNameMode)
            {
                case FileNameTemplateMode.VideoIdOnly:
                    NameVideoIdRadio.IsChecked = true;
                    break;
                case FileNameTemplateMode.DateTime:
                    NameDateTimeRadio.IsChecked = true;
                    break;
                case FileNameTemplateMode.ChannelAndTitle:
                    NameChannelTitleRadio.IsChecked = true;
                    break;
                case FileNameTemplateMode.TitleOnly:
                    NameTitleOnlyRadio.IsChecked = true;
                    break;
                case FileNameTemplateMode.ChannelAndId:
                default:
                    NameChannelIdRadio.IsChecked = true;
                    break;
            }

            NotifyAddedCheck.IsChecked = s.NotifyOnAdded;
            NotifyCompletedCheck.IsChecked = s.NotifyOnCompleted;
            NotifyErrorCheck.IsChecked = s.NotifyOnError;

            Strat1Check.IsChecked = s.UseStrategy1;
            Strat2Check.IsChecked = s.UseStrategy2;
            Strat3Check.IsChecked = s.UseStrategy3;
            Strat4Check.IsChecked = s.UseStrategy4;

            AutoClipboardCheck.IsChecked = s.AutoClipboard;
            AutoResetCheck.IsChecked = s.AutoSessionReset;

            UpdateAuthControlsState();
        }

        private void UpdateAuthControlsState()
        {
            if (BrowserNameBox == null || ImportCookiesButton == null) return;
            BrowserNameBox.IsEnabled = AuthBrowserRadio.IsChecked == true;
            ImportCookiesButton.IsEnabled = AuthCookiesFileRadio.IsChecked == true;
        }

        private void UpdateCookiesStatus()
        {
            string cookiesPath = Path.Combine(_baseDir, "cookies.txt");
            if (File.Exists(cookiesPath) && new FileInfo(cookiesPath).Length > 0)
            {
                long kb = Math.Max(1, new FileInfo(cookiesPath).Length / 1024);
                CookiesStatusText.Text = $"Файл найден ({kb} КБ)";
                CookiesStatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "AccentBrush");
            }
            else
            {
                CookiesStatusText.Text = "Файл cookies.txt отсутствует";
                CookiesStatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextMutedBrush");
            }
        }

        private void AuthMode_Changed(object sender, RoutedEventArgs e)
        {
            UpdateAuthControlsState();
        }

        private void BrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Выберите папку сохранения (нажмите «Открыть» внутри нужной папки)",
                CheckFileExists = false,
                CheckPathExists = true,
                ValidateNames = false,
                FileName = "Выбор папки"
            };

            if (Directory.Exists(DownloadDirBox.Text))
            {
                dialog.InitialDirectory = DownloadDirBox.Text;
            }

            if (dialog.ShowDialog(this) == true)
            {
                string selectedDir = Path.GetDirectoryName(dialog.FileName);
                if (!string.IsNullOrEmpty(selectedDir))
                {
                    DownloadDirBox.Text = selectedDir;
                }
            }
        }

        private void ImportCookies_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Выберите экспортированный файл cookies.txt",
                Filter = "Файлы cookies (*.txt)|*.txt|Все файлы (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true)
            {
                try
                {
                    string destPath = Path.Combine(_baseDir, "cookies.txt");
                    File.Copy(dialog.FileName, destPath, overwrite: true);
                    UpdateCookiesStatus();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Не удалось скопировать cookies.txt: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void OpenSettingsTxt_Click(object sender, RoutedEventArgs e)
        {
            string settingsPath = Path.Combine(_baseDir, "settings.txt");
            if (!File.Exists(settingsPath))
            {
                ResultSettings.Save(_baseDir);
            }
            Process.Start(new ProcessStartInfo(settingsPath) { UseShellExecute = true });
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (Strat1Check.IsChecked != true &&
                Strat2Check.IsChecked != true &&
                Strat3Check.IsChecked != true &&
                Strat4Check.IsChecked != true)
            {
                MessageBox.Show("Выберите хотя бы одну стратегию скачивания.", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string targetDir = DownloadDirBox.Text.Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show("Укажите папку для сохранения файлов.", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                if (!Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Не удалось создать папку сохранения: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var updated = new AppSettings
            {
                DownloadDirectory = targetDir,
                BrowserName = string.IsNullOrWhiteSpace(BrowserNameBox.Text) ? "firefox" : BrowserNameBox.Text.Trim(),
                UseStrategy1 = Strat1Check.IsChecked == true,
                UseStrategy2 = Strat2Check.IsChecked == true,
                UseStrategy3 = Strat3Check.IsChecked == true,
                UseStrategy4 = Strat4Check.IsChecked == true,
                NotifyOnAdded = NotifyAddedCheck.IsChecked == true,
                NotifyOnCompleted = NotifyCompletedCheck.IsChecked == true,
                NotifyOnError = NotifyErrorCheck.IsChecked == true,
                AutoClipboard = AutoClipboardCheck.IsChecked == true,
                AutoSessionReset = AutoResetCheck.IsChecked == true
            };

            if (AuthCookiesFileRadio.IsChecked == true)
                updated.AuthType = AuthMode.CookiesFile;
            else if (AuthNoneRadio.IsChecked == true)
                updated.AuthType = AuthMode.None;
            else
                updated.AuthType = AuthMode.Browser;

            if (FmtAudioMp3Radio.IsChecked == true)
                updated.FormatMode = DownloadFormatMode.AudioOnlyMp3;
            else if (FmtAudioM4aRadio.IsChecked == true)
                updated.FormatMode = DownloadFormatMode.AudioOnlyM4a;
            else if (FmtVideoOnlyRadio.IsChecked == true)
                updated.FormatMode = DownloadFormatMode.VideoOnly;
            else
                updated.FormatMode = DownloadFormatMode.VideoAndAudio;

            if (NameVideoIdRadio.IsChecked == true)
                updated.FileNameMode = FileNameTemplateMode.VideoIdOnly;
            else if (NameDateTimeRadio.IsChecked == true)
                updated.FileNameMode = FileNameTemplateMode.DateTime;
            else if (NameChannelTitleRadio.IsChecked == true)
                updated.FileNameMode = FileNameTemplateMode.ChannelAndTitle;
            else if (NameTitleOnlyRadio.IsChecked == true)
                updated.FileNameMode = FileNameTemplateMode.TitleOnly;
            else
                updated.FileNameMode = FileNameTemplateMode.ChannelAndId;

            updated.Save(_baseDir);
            ResultSettings = updated;
            DialogResult = true;
        }

        private void ResetDefaults_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                "Сбросить все настройки приложения к значениям по умолчанию?",
                "Сброс настроек",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                var defaults = new AppSettings();
                LoadIntoControls(defaults);
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
