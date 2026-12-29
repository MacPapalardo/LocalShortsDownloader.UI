using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static System.Net.Mime.MediaTypeNames;

namespace LocalShortsDownloader.UI
{
    public class DownloaderService
    {
        public static readonly Regex YoutubeRegex = new Regex(
            @"https?://(?:www\.|m\.)?(?:youtube\.com/(?:shorts/|watch\?(?:[^&\s]+&)*v=)|youtu\.be/)([a-zA-Z0-9_-]{11})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex ProgressRegex = new Regex(
            @"\[download\]\s+(\d+(?:\.\d+)?%)",
            RegexOptions.Compiled);

        private static readonly string YtDlpDownloadUrl = string.Join("/",
            "https:/", "github.com", "yt-dlp", "yt-dlp", "releases", "latest", "download", "yt-dlp.exe");

        private static readonly string DenoDownloadUrl = string.Join("/",
            "https:/", "github.com", "denoland", "deno", "releases", "latest", "download", "deno-x86_64-pc-windows-msvc.zip");

        private static readonly string FfmpegDownloadUrl = string.Join("/",
            "https:/", "github.com", "yt-dlp", "FFmpeg-Builds", "releases", "download", "latest", "ffmpeg-master-latest-win64-gpl.zip");


        public string BaseDir { get; }
        public string YtDlpPath => Path.Combine(BaseDir, "yt-dlp.exe");
        public AppSettings Settings { get; set; }
        public string DownloadDir => Settings?.DownloadDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        public event Action<string> OnLog;

        public DownloaderService()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
            BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            Settings = AppSettings.Load(BaseDir);
        }

        private void Log(string message)
        {
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {message}");
        }

        public async Task EnsureAndUpdateDependenciesAsync()
        {
            Log("Проверка и обновление зависимостей (yt-dlp, deno, ffmpeg)...");

            using (HttpClient client = new HttpClient())
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("LocalShortsDownloader/2.0");
                client.Timeout = TimeSpan.FromMinutes(10);

                // 1. yt-dlp.exe
                if (!File.Exists(YtDlpPath))
                {
                    Log("[yt-dlp]: Файл не найден. Скачивание с GitHub...");
                    await DownloadFileAsync(client, YtDlpDownloadUrl, YtDlpPath);
                }
                else
                {
                    Log("[yt-dlp]: Проверка обновлений...");
                    await Task.Run(() => RunProcess(YtDlpPath, "-U", null));
                }

                // 2. deno.exe
                string denoPath = Path.Combine(BaseDir, "deno.exe");
                if (!File.Exists(denoPath))
                {
                    Log("[deno]: Файл не найден. Скачивание и распаковка с GitHub...");
                    await DownloadAndExtractZipAsync(client, DenoDownloadUrl, BaseDir, new[] { "deno.exe" });
                }
                else
                {
                    Log("[deno]: Проверка обновлений...");
                    await Task.Run(() => RunProcess(denoPath, "upgrade", null));
                }

                // 3. ffmpeg.exe и ffprobe.exe
                string ffmpegPath = Path.Combine(BaseDir, "ffmpeg.exe");
                string ffprobePath = Path.Combine(BaseDir, "ffprobe.exe");
                string versionMarkerPath = Path.Combine(BaseDir, "ffmpeg.version");

                string remoteSignature = await GetRemoteFileSignatureAsync(client, FfmpegDownloadUrl);
                string localSignature = File.Exists(versionMarkerPath) ? File.ReadAllText(versionMarkerPath).Trim() : string.Empty;

                bool needFfmpeg = !File.Exists(ffmpegPath) || !File.Exists(ffprobePath) ||
                                  (!string.IsNullOrEmpty(remoteSignature) && remoteSignature != localSignature);

                if (needFfmpeg)
                {
                    Log("[ffmpeg/ffprobe]: Загрузка актуальной сборки (~100-190 МБ, подождите)...");
                    bool ok = await DownloadAndExtractZipAsync(client, FfmpegDownloadUrl, BaseDir, new[] { "ffmpeg.exe", "ffprobe.exe" });
                    if (ok && !string.IsNullOrEmpty(remoteSignature))
                    {
                        File.WriteAllText(versionMarkerPath, remoteSignature);
                    }
                }
                else
                {
                    Log("[ffmpeg/ffprobe]: Установлена актуальная версия.");
                }
            }

            Log("Проверка зависимостей завершена.");
        }

        private async Task<string> GetRemoteFileSignatureAsync(HttpClient client, string url)
        {
            try
            {
                using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Head, url))
                using (HttpResponseMessage response = await client.SendAsync(request))
                {
                    if (!response.IsSuccessStatusCode) return string.Empty;

                    string etag = response.Headers.ETag != null ? response.Headers.ETag.Tag : "";
                    string lastMod = response.Content.Headers.LastModified.HasValue
                        ? response.Content.Headers.LastModified.Value.ToUnixTimeSeconds().ToString()
                        : "";
                    long length = response.Content.Headers.ContentLength ?? 0;

                    return $"{etag}_{lastMod}_{length}";
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        private async Task<bool> DownloadFileAsync(HttpClient client, string url, string destinationPath)
        {
            string tempFile = destinationPath + ".tmp";
            try
            {
                using (HttpResponseMessage response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
                {
                    response.EnsureSuccessStatusCode();
                    long? totalBytes = response.Content.Headers.ContentLength;

                    using (Stream contentStream = await response.Content.ReadAsStreamAsync())
                    using (FileStream fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        byte[] buffer = new byte[81920];
                        long totalRead = 0;
                        int bytesRead;
                        int lastPercent = -1;

                        while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                        {
                            await fileStream.WriteAsync(buffer, 0, bytesRead);
                            totalRead += bytesRead;

                            if (totalBytes.HasValue && totalBytes.Value > 0)
                            {
                                int percent = (int)((totalRead * 100L) / totalBytes.Value);
                                if (percent != lastPercent && percent % 20 == 0)
                                {
                                    Log($"  Загружено: {percent}% ({totalRead / 1024 / 1024} МБ)");
                                    lastPercent = percent;
                                }
                            }
                        }
                    }
                }

                if (File.Exists(destinationPath)) File.Delete(destinationPath);
                File.Move(tempFile, destinationPath);
                return true;
            }
            catch (Exception ex)
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
                Log($"[Ошибка загрузки]: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> DownloadAndExtractZipAsync(HttpClient client, string zipUrl, string targetDir, string[] exeNamesToExtract)
        {
            string tempZip = Path.Combine(targetDir, $"temp_{Guid.NewGuid():N}.zip");
            try
            {
                bool downloaded = await DownloadFileAsync(client, zipUrl, tempZip);
                if (!downloaded) return false;

                Log("  Распаковка архива...");
                await Task.Run(() =>
                {
                    using (ZipArchive archive = ZipFile.OpenRead(tempZip))
                    {
                        foreach (string exeName in exeNamesToExtract)
                        {
                            foreach (ZipArchiveEntry entry in archive.Entries)
                            {
                                if (entry.Name.Equals(exeName, StringComparison.OrdinalIgnoreCase))
                                {
                                    string destFile = Path.Combine(targetDir, exeName);
                                    string tempExe = destFile + ".new";
                                    entry.ExtractToFile(tempExe, overwrite: true);
                                    if (File.Exists(destFile)) File.Delete(destFile);
                                    File.Move(tempExe, destFile);
                                    Log($"  [Готово]: {exeName}");
                                    break;
                                }
                            }
                        }
                    }
                });
                return true;
            }
            catch (Exception ex)
            {
                Log($"[Ошибка распаковки]: {ex.Message}");
                return false;
            }
            finally
            {
                if (File.Exists(tempZip))
                {
                    try { File.Delete(tempZip); } catch { }
                }
            }
        }

        public string ResolveAuthArgument()
        {
            if (Settings == null) Settings = AppSettings.Load(BaseDir);

            switch (Settings.AuthType)
            {
                case AuthMode.CookiesFile:
                    string cookiesTxtPath = Path.Combine(BaseDir, "cookies.txt");
                    if (File.Exists(cookiesTxtPath) && new FileInfo(cookiesTxtPath).Length > 0)
                    {
                        return $"--cookies \"{cookiesTxtPath}\"";
                    }
                    Log("[Внимание]: Выбран режим cookies.txt, но файл не найден или пуст.");
                    return string.Empty;

                case AuthMode.Browser:
                    string browser = string.IsNullOrWhiteSpace(Settings.BrowserName) ? "firefox" : Settings.BrowserName.Trim();
                    return $"--cookies-from-browser {browser}";

                case AuthMode.None:
                default:
                    return string.Empty;
            }
        }

        private string BuildFormatRule()
        {
            switch (Settings.FormatMode)
            {
                case DownloadFormatMode.AudioOnlyMp3:
                    return $"-f \"ba/b\" -x --audio-format mp3 --audio-quality 0 --ffmpeg-location \"{BaseDir}\"";

                case DownloadFormatMode.AudioOnlyM4a:
                    return $"-f \"ba[ext=m4a]/ba\" --ffmpeg-location \"{BaseDir}\"";

                case DownloadFormatMode.VideoOnly:
                    return $"-f \"bv*[ext=mp4]/bv*\" --remux-video mp4 --ffmpeg-location \"{BaseDir}\"";

                case DownloadFormatMode.VideoAndAudio:
                default:
                    return $"-f \"bv*[ext=mp4]+ba[ext=m4a]/bv*+ba\" --merge-output-format mp4 --ffmpeg-location \"{BaseDir}\"";
            }
        }

        private string CheckFatalError(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;

            if (line.IndexOf("members-only", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("Join this channel", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Только для спонсоров";

            if (line.IndexOf("Private video", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Приватное видео";

            if (line.IndexOf("Video unavailable", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("This video is no longer available", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("account associated with this video has been terminated", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Видео недоступно / удалено";

            if (line.IndexOf("Sign in to confirm your age", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Возрастное ограничение (нужны cookies)";

            return null;
        }

        public bool DownloadItem(DownloadItem item, CancellationToken token, out bool isFatalOrSkipped)
        {
            isFatalOrSkipped = false;

            if (!File.Exists(YtDlpPath))
            {
                item.Status = "Ошибка (нет yt-dlp)";
                isFatalOrSkipped = true;
                return false;
            }
            if (Settings == null) Settings = AppSettings.Load(BaseDir);
            string targetDir = DownloadDir;
            if (!Directory.Exists(targetDir))
            {
                try { Directory.CreateDirectory(targetDir); } catch { }
            }

            string authArg = ResolveAuthArgument();
            string outputTemplate = BuildOutputTemplate(targetDir);
            string formatRule = BuildFormatRule() + " --windows-filenames";
            string networkRule = "--no-playlist --no-continue --socket-timeout 30 --retries 8 --fragment-retries 8 --extractor-retries 5";

            var strategies = new List<(string ShortName, string Args)>();

            if (Settings.UseStrategy1)
                strategies.Add(("1. Авто + Cookies + IPv4", $"{authArg} -4 {formatRule} {networkRule}"));

            if (Settings.UseStrategy2)
                strategies.Add(("2. TV / Downgraded + Cookies + IPv4", $"{authArg} -4 --extractor-args \"youtube:player_client=tv,tv_downgraded\" {formatRule} {networkRule}"));

            if (Settings.UseStrategy3)
                strategies.Add(("3. Android VR / Web Creator (без Cookies)", $"--no-cache-dir -4 --extractor-args \"youtube:player_client=android_vr,web_creator\" {formatRule} {networkRule}"));

            if (Settings.UseStrategy4)
                strategies.Add(("4. Полный сброс (IPv4+IPv6) + Cookies", $"--no-cache-dir {authArg} {formatRule} {networkRule}"));

            if (strategies.Count == 0)
                strategies.Add(("1. Авто + Cookies + IPv4", $"{authArg} -4 {formatRule} {networkRule}"));

            for (int i = 0; i < strategies.Count; i++)
            {
                if (token.IsCancellationRequested)
                {
                    item.Status = "Пропущено";
                    isFatalOrSkipped = true;
                    return false;
                }

                var strategy = strategies[i];
                item.Status = $"Попытка {i + 1}/{strategies.Count}";
                item.Strategy = strategy.ShortName;
                item.Progress = "0%";

                Log($"[{item.VideoId}] {strategy.ShortName}");

                KillStaleProcesses();
                CleanupBrokenFiles(targetDir, item.VideoId);

                string fatalReason = null;
                string fullArguments = $"{strategy.Args} -o \"{outputTemplate}\" \"{item.Url}\"";
                int exitCode = RunProcess(YtDlpPath, fullArguments, p => item.Progress = p, token, reason => fatalReason = reason);

                if (token.IsCancellationRequested)
                {
                    KillStaleProcesses();
                    CleanupBrokenFiles(targetDir, item.VideoId);
                    item.Status = "Пропущено";
                    isFatalOrSkipped = true;
                    return false;
                }

                if (fatalReason != null)
                {
                    KillStaleProcesses();
                    CleanupBrokenFiles(targetDir, item.VideoId);
                    item.Status = fatalReason; // Например: "Только для спонсоров"
                    isFatalOrSkipped = true;
                    Log($"[{item.VideoId}] Остановлено: {fatalReason}");
                    return false;
                }

                if (exitCode == 0 && VerifyDownloadedFile(targetDir, item.VideoId))
                {
                    item.Status = "Готово";
                    item.Progress = "100%";
                    Log($"[{item.VideoId}] Успешно сохранено!");
                    return true;
                }

                Log($"[{item.VideoId}] Попытка {i + 1} не удалась.");
                KillStaleProcesses();
                CleanupBrokenFiles(targetDir, item.VideoId);

                if (i < strategies.Count - 1 && !token.IsCancellationRequested)
                {
                    // Ожидание с поддержкой мгновенной отмены
                    token.WaitHandle.WaitOne(3000);
                }
            }

            item.Status = "Ошибка";
            return false;
        }

        public void KillStaleProcesses()
        {
            string[] processNames = { "yt-dlp", "ffmpeg", "ffprobe", "deno" };
            foreach (string name in processNames)
            {
                try
                {
                    foreach (Process proc in Process.GetProcessesByName(name))
                    {
                        proc.Kill();
                        proc.WaitForExit(1000);
                    }
                }
                catch { }
            }
        }
        private void CleanupBrokenFiles(string directory, string videoId)
        {
            try
            {
                if (!Directory.Exists(directory)) return;
                string marker = $"[{videoId}]";
                string[] files = Directory.GetFiles(directory, $"*{videoId}*");
                foreach (string file in files)
                {
                    if (!Path.GetFileName(file).Contains(marker)) continue;

                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext == ".part" || ext == ".ytdl" || ext == ".temp" ||
                        Regex.IsMatch(file, @"\.f\d+\.(mp4|webm|m4a|mp3)$", RegexOptions.IgnoreCase))
                    {
                        File.Delete(file);
                    }
                }
            }
            catch { }
        }

        private string BuildOutputTemplate(string targetDir)
        {
            string filePattern;
            switch (Settings.FileNameMode)
            {
                case FileNameTemplateMode.VideoIdOnly:
                    filePattern = "%(id)s.%(ext)s";
                    break;

                case FileNameTemplateMode.DateTime:
                    // Формат: ГГГГ-ММ-ДД_ЧЧ-ММ-СС_[ID] (добавляем ID на случай скачивания 2 роликов в одну секунду)
                    string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                    filePattern = $"{timestamp}_[%(id)s].%(ext)s";
                    break;

                case FileNameTemplateMode.ChannelAndTitle:
                    filePattern = "%(uploader,channel|Unknown)s - %(title).80s [%(id)s].%(ext)s";
                    break;

                case FileNameTemplateMode.TitleOnly:
                    filePattern = "%(title).100s [%(id)s].%(ext)s";
                    break;

                case FileNameTemplateMode.ChannelAndId:
                default:
                    filePattern = "%(uploader,channel,title).60s_[%(id)s].%(ext)s";
                    break;
            }

            // --windows-filenames гарантирует очистку запрещенных символов (/, \, :, *, ?, ", <, >, |) в названиях
            return Path.Combine(targetDir, filePattern);
        }


        private bool VerifyDownloadedFile(string directory, string videoId)
        {
            try
            {
                if (!Directory.Exists(directory)) return false;
                string marker = $"[{videoId}]";
                string[] files = Directory.GetFiles(directory, $"*{videoId}*");
                foreach (string file in files)
                {
                    if (!Path.GetFileName(file).Contains(marker)) continue;

                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext == ".mp4" || ext == ".mkv" || ext == ".webm" || ext == ".m4a" || ext == ".mp3")
                    {
                        FileInfo info = new FileInfo(file);
                        if (info.Exists && info.Length > 20 * 1024)
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public async Task ResetSessionAsync()
        {
            Log("Выполняется сброс сетевой сессии и кэша yt-dlp...");

            // 1. Завершаем все дочерние процессы
            KillStaleProcesses();

            // 2. Очищаем кэш yt-dlp (удаляет застрявшие токены и кэш плееров)
            if (File.Exists(YtDlpPath))
            {
                await Task.Run(() => RunProcess(YtDlpPath, "--rm-cache-dir", null));
            }

            // 3. Сбрасываем кэш DNS и настройки ServicePoint в .NET
            ServicePointManager.DnsRefreshTimeout = 0;

            // 4. Пауза для закрытия сетевых сокетов ОС
            await Task.Delay(3000);

            Log("Сессия успешно сброшена.");
        }


        private int RunProcess(string fileName, string arguments, Action<string> onProgress, CancellationToken token = default, Action<string> onFatalError = null)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            startInfo.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

            using (Process process = new Process { StartInfo = startInfo })
            {
                process.OutputDataReceived += (sender, e) =>
                {
                    if (string.IsNullOrWhiteSpace(e.Data)) return;

                    if (onProgress != null)
                    {
                        Match m = ProgressRegex.Match(e.Data);
                        if (m.Success)
                        {
                            onProgress(m.Groups[1].Value);
                            return;
                        }
                    }

                    Log($"  {e.Data}");
                };

                process.ErrorDataReceived += (sender, e) =>
                {
                    if (string.IsNullOrWhiteSpace(e.Data)) return;

                    string clean = Regex.Replace(e.Data, @"\x1B\[[0-9;]*[mK]", string.Empty);
                    Log($"  [Log]: {clean}");

                    string fatal = CheckFatalError(clean);
                    if (fatal != null)
                    {
                        onFatalError?.Invoke(fatal);
                        try { if (!process.HasExited) process.Kill(); } catch { }
                    }
                };

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                while (!process.WaitForExit(200))
                {
                    if (token.IsCancellationRequested)
                    {
                        try { if (!process.HasExited) process.Kill(); } catch { }
                        return -1;
                    }
                }

                return process.ExitCode;
            }
        }
    }
}