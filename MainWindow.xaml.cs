using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace LocalShortsDownloader.UI
{
    public partial class MainWindow : Window
    {
        private readonly DownloaderService _service = new DownloaderService();
        private readonly ObservableCollection<DownloadItem> _queue = new ObservableCollection<DownloadItem>();
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly DispatcherTimer _clipboardTimer = new DispatcherTimer();
        private CancellationTokenSource _currentItemCts;

        private string _lastClipboardText = string.Empty;
        private bool _dependenciesReady = false;

        private string QueueFilePath => Path.Combine(_service.BaseDir, "queue.txt");

        public MainWindow()
        {
            InitializeComponent();
            QueueDataGrid.ItemsSource = _queue;

            _service.OnLog += message =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    LogTextBox.AppendText(message + Environment.NewLine);
                    LogTextBox.ScrollToEnd();
                }));
            };

            _clipboardTimer.Interval = TimeSpan.FromMilliseconds(600);
            _clipboardTimer.Tick += ClipboardTimer_Tick;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            LoadSavedQueue();

            try
            {
                if (Clipboard.ContainsText() && DownloaderService.YoutubeRegex.IsMatch(Clipboard.GetText()))
                {
                    Clipboard.Clear();
                }
            }
            catch { }

            _clipboardTimer.Start();

            HeaderStatusText.Text = "Проверка и обновление yt-dlp / deno / ffmpeg...";
            await _service.EnsureAndUpdateDependenciesAsync();

            _dependenciesReady = true;
            HeaderStatusText.Text = "Готово к работе";

            _ = Task.Run(() => ProcessQueueLoopAsync(_cts.Token));
        }

        private void ClipboardTimer_Tick(object sender, EventArgs e)
        {
            if (!_service.Settings.AutoClipboard) return;

            try
            {
                if (!Clipboard.ContainsText()) return;
                string text = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(text) || text == _lastClipboardText) return;

                _lastClipboardText = text;
                AddUrlsFromText(text, silent: true);
            }
            catch
            {
            }
        }

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            _service.Settings = AppSettings.Load(_service.BaseDir);

            var dlg = new SettingsWindow(_service.BaseDir, _service.Settings)
            {
                Owner = this
            };

            if (dlg.ShowDialog() == true)
            {
                _service.Settings = dlg.ResultSettings;
            }
        }



        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            int added = AddUrlsFromText(UrlInputBox.Text, silent: false);
            if (added > 0)
            {
                UrlInputBox.Clear();
            }
        }

        private int AddUrlsFromText(string rawText, bool silent)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return 0;

            MatchCollection matches = DownloaderService.YoutubeRegex.Matches(rawText);
            if (matches.Count == 0)
            {
                if (!silent)
                {
                    MessageBox.Show("В тексте не найдено ссылок на YouTube (shorts, watch?v= или youtu.be).", "Внимание", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return 0;
            }

            int addedCount = 0;
            string lastAddedId = string.Empty;

            foreach (Match match in matches)
            {
                string url = match.Value;
                string videoId = match.Groups[1].Value;

                bool exists = _queue.Any(x => x.VideoId.Equals(videoId, StringComparison.OrdinalIgnoreCase) && x.Status != "Ошибка");
                if (exists) continue;

                _queue.Add(new DownloadItem
                {
                    Url = url,
                    VideoId = videoId,
                    Status = "В очереди",
                    Progress = "0%"
                });

                addedCount++;
                lastAddedId = videoId;
            }

            if (addedCount > 0)
            {
                SavePendingQueue();
                UpdateTitleStats();

                if (silent && _service.Settings.NotifyOnAdded)
                {
                    string toastTitle = addedCount == 1
                        ? "Ролик добавлен в очередь"
                        : $"Добавлено роликов: {addedCount}";
                    string toastSub = addedCount == 1
                        ? $"Video ID: {lastAddedId}"
                        : $"Последний ID: {lastAddedId}";

                    new ToastWindow(toastTitle, toastSub, ToastType.Added).Show();
                }
            }

            return addedCount;
        }

        private async Task ProcessQueueLoopAsync(CancellationToken appToken)
        {
            while (!appToken.IsCancellationRequested)
            {
                if (!_dependenciesReady)
                {
                    await Task.Delay(500, appToken);
                    continue;
                }

                DownloadItem nextItem = null;
                await Dispatcher.InvokeAsync(() =>
                {
                    nextItem = _queue.FirstOrDefault(x => x.Status == "В очереди");
                    UpdateTitleStats();
                });

                if (nextItem == null)
                {
                    await Task.Delay(500, appToken);
                    continue;
                }

                _currentItemCts = new CancellationTokenSource();
                using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(appToken, _currentItemCts.Token))
                {
                    await Dispatcher.InvokeAsync(() => SkipCurrentButton.IsEnabled = true);

                    bool isFatalOrSkipped;
                    bool success = _service.DownloadItem(nextItem, linkedCts.Token, out isFatalOrSkipped);

                    await Dispatcher.InvokeAsync(() => SkipCurrentButton.IsEnabled = false);

                    // Автосброс срабатывает только при сетевом сбое, но НЕ при спонсорском видео или ручном пропуске
                    if (!success && !appToken.IsCancellationRequested && !isFatalOrSkipped &&
                        _service.Settings.AutoSessionReset && !nextItem.WasSessionReset)
                    {
                        nextItem.WasSessionReset = true;
                        await Dispatcher.InvokeAsync(() =>
                        {
                            HeaderStatusText.Text = $"Автосброс сессии для {nextItem.VideoId}...";
                            nextItem.Status = "Сброс сессии...";
                        });

                        await _service.ResetSessionAsync();

                        await Dispatcher.InvokeAsync(() =>
                        {
                            nextItem.Status = "В очереди";
                            nextItem.Progress = "0%";
                            nextItem.Strategy = "-";
                            SavePendingQueue();
                            UpdateTitleStats();
                        });
                        continue;
                    }

                    await Dispatcher.InvokeAsync(() =>
                    {
                        SavePendingQueue();
                        UpdateTitleStats();

                        if (!appToken.IsCancellationRequested)
                        {
                            if (success && _service.Settings.NotifyOnCompleted)
                            {
                                string foundFile = FindDownloadedFilePath(nextItem.VideoId);
                                string subtitle = !string.IsNullOrEmpty(foundFile)
                                    ? Path.GetFileName(foundFile)
                                    : $"Video ID: {nextItem.VideoId}";

                                new ToastWindow("Загрузка завершена", subtitle, ToastType.Completed).Show();
                            }
                            else if (!success && _service.Settings.NotifyOnError)
                            {
                                string errTitle = isFatalOrSkipped ? nextItem.Status : "Не удалось скачать видео";
                                new ToastWindow(errTitle, $"Video ID: {nextItem.VideoId}", ToastType.Error).Show();
                            }
                        }
                    });
                }

                _currentItemCts.Dispose();
                _currentItemCts = null;
            }
        }

        private void UpdateTitleStats()
        {
            int pending = _queue.Count(x => x.Status == "В очереди" || x.Status.StartsWith("Попытка") || x.Status == "Сброс сессии...");
            int done = _queue.Count(x => x.Status == "Готово");
            int skipped = _queue.Count(x => x.Status == "Пропущено");
            int errors = _queue.Count(x => x.Status != "В очереди" &&
                                           !x.Status.StartsWith("Попытка") &&
                                           x.Status != "Сброс сессии..." &&
                                           x.Status != "Готово" &&
                                           x.Status != "Пропущено");

            string titleText = $"Local Shorts Downloader — В очереди: {pending} | Готово: {done} | Пропущено: {skipped} | Ошибок: {errors}";
            Title = titleText;
            if (WindowTitleText != null) WindowTitleText.Text = titleText;

            if (_dependenciesReady)
            {
                HeaderStatusText.Text = pending > 0 ? $"Загрузка... Осталось: {pending}" : "Очередь пуста (ожидание ссылок)";
            }
        }

        private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void MaximizeWindow_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void CloseWindow_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private string FindDownloadedFilePath(string videoId)
        {
            try
            {
                if (!Directory.Exists(_service.DownloadDir)) return null;
                string marker = $"[{videoId}]";
                return Directory.GetFiles(_service.DownloadDir, $"*{videoId}*")
                    .FirstOrDefault(f => Path.GetFileName(f).Contains(marker) &&
                                         (f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
                                          f.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) ||
                                          f.EndsWith(".webm", StringComparison.OrdinalIgnoreCase) ||
                                          f.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) ||
                                          f.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)));
            }
            catch
            {
                return null;
            }
        }

        // --- Контекстное меню и двойной клик по строке ---

        private void QueueDataGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (!(QueueDataGrid.SelectedItem is DownloadItem item))
            {
                e.Handled = true;
                return;
            }

            string filePath = FindDownloadedFilePath(item.VideoId);
            bool fileExists = !string.IsNullOrEmpty(filePath) && File.Exists(filePath);
            bool isDownloading = item.Status.StartsWith("Попытка") || item.Status == "Сброс сессии...";

            MenuPlayFile.IsEnabled = fileExists;
            MenuShowInFolder.IsEnabled = fileExists;
            MenuRetryItem.IsEnabled = !isDownloading;
            MenuRemoveItem.IsEnabled = !isDownloading;
        }

        private void QueueDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (QueueDataGrid.SelectedItem is DownloadItem item)
            {
                string filePath = FindDownloadedFilePath(item.VideoId);
                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
                }
            }
        }

        private void MenuPlayFile_Click(object sender, RoutedEventArgs e)
        {
            if (QueueDataGrid.SelectedItem is DownloadItem item)
            {
                string filePath = FindDownloadedFilePath(item.VideoId);
                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
                }
            }
        }

        private void MenuShowInFolder_Click(object sender, RoutedEventArgs e)
        {
            if (QueueDataGrid.SelectedItem is DownloadItem item)
            {
                string filePath = FindDownloadedFilePath(item.VideoId);
                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    Process.Start("explorer.exe", $"/select,\"{ filePath}\"");
                }
            }
        }

        private void MenuRetryItem_Click(object sender, RoutedEventArgs e)
        {
            if (QueueDataGrid.SelectedItem is DownloadItem item)
            {
                item.Status = "В очереди";
                item.Progress = "0%";
                item.Strategy = "-";
                item.WasSessionReset = false;
                SavePendingQueue();
                UpdateTitleStats();
            }
        }

        private void MenuCopyUrl_Click(object sender, RoutedEventArgs e)
        {
            if (QueueDataGrid.SelectedItem is DownloadItem item && !string.IsNullOrEmpty(item.Url))
            {
                try
                {
                    _lastClipboardText = item.Url; // Чтобы автоперехват не сработал повторно на свою же копию
                    Clipboard.SetText(item.Url);
                }
                catch { }
            }
        }

        private void MenuOpenBrowser_Click(object sender, RoutedEventArgs e)
        {
            if (QueueDataGrid.SelectedItem is DownloadItem item && !string.IsNullOrEmpty(item.Url))
            {
                Process.Start(new ProcessStartInfo(item.Url) { UseShellExecute = true });
            }
        }

        private void MenuRemoveItem_Click(object sender, RoutedEventArgs e)
        {
            if (QueueDataGrid.SelectedItem is DownloadItem item)
            {
                _queue.Remove(item);
                SavePendingQueue();
                UpdateTitleStats();
            }
        }

        // --- Нижние кнопки управления ---

        private void RetryFailed_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _queue.Where(x => x.Status == "Ошибка" || x.Status == "Остановлено"))
            {
                item.Status = "В очереди";
                item.Progress = "0%";
                item.Strategy = "-";
                item.WasSessionReset = false;
            }
            SavePendingQueue();
            UpdateTitleStats();
        }

        private void ClearCompleted_Click(object sender, RoutedEventArgs e)
        {
            var toRemove = _queue.Where(x => x.Status == "Готово").ToList();
            foreach (var item in toRemove)
            {
                _queue.Remove(item);
            }
            SavePendingQueue();
            UpdateTitleStats();
        }

        private void OpenDownloads_Click(object sender, RoutedEventArgs e)
        {
            if (Directory.Exists(_service.DownloadDir))
            {
                Process.Start("explorer.exe", _service.DownloadDir);
            }
        }

        private async void ResetSession_Click(object sender, RoutedEventArgs e)
        {
            ResetSessionButton.IsEnabled = false;
            HeaderStatusText.Text = "Ручной сброс сессии...";

            _currentItemCts?.Cancel();
            _cts.Cancel();
            await _service.ResetSessionAsync();

            foreach (var item in _queue)
            {
                if (item.Status.StartsWith("Попытка") || item.Status == "Сброс сессии..." || item.Status == "Остановлено")
                {
                    item.Status = "В очереди";
                    item.Progress = "0%";
                    item.Strategy = "-";
                }
                item.WasSessionReset = false;
            }

            _cts = new CancellationTokenSource();
            ResetSessionButton.IsEnabled = true;
            UpdateTitleStats();

            _ = Task.Run(() => ProcessQueueLoopAsync(_cts.Token));
        }

        private void SavePendingQueue()
        {
            try
            {
                var pendingUrls = _queue
                    .Where(x => x.Status != "Готово")
                    .Select(x => x.Url)
                    .ToList();

                if (pendingUrls.Count > 0)
                    File.WriteAllLines(QueueFilePath, pendingUrls, Encoding.UTF8);
                else if (File.Exists(QueueFilePath))
                    File.Delete(QueueFilePath);
            }
            catch { }
        }

        private void LoadSavedQueue()
        {
            try
            {
                if (!File.Exists(QueueFilePath)) return;
                string content = File.ReadAllText(QueueFilePath, Encoding.UTF8);
                AddUrlsFromText(content, silent: true);
            }
            catch { }
        }

        private void SkipCurrent_Click(object sender, RoutedEventArgs e)
        {
            if (_currentItemCts != null && !_currentItemCts.IsCancellationRequested)
            {
                SkipCurrentButton.IsEnabled = false;
                HeaderStatusText.Text = "Остановка текущей загрузки...";
                _currentItemCts.Cancel();
                _service.KillStaleProcesses();
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SavePendingQueue();
            _cts.Cancel();
            _currentItemCts?.Cancel();
            _service.KillStaleProcesses();
        }
    }
}
