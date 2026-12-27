using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace LocalShortsDownloader.UI
{
    public enum AuthMode
    {
        Browser,
        CookiesFile,
        None
    }

    public enum DownloadFormatMode
    {
        VideoAndAudio,
        AudioOnlyMp3,
        AudioOnlyM4a,
        VideoOnly
    }

    public enum FileNameTemplateMode
    {
        ChannelAndId,       // Имя канала [ID видео] (текущий)
        VideoIdOnly,        // Только ID видео
        DateTime,           // Дата и время загрузки
        ChannelAndTitle,    // Имя канала - Название видео
        TitleOnly           // Только название видео
    }

    public class AppSettings
    {
        public AuthMode AuthType { get; set; } = AuthMode.Browser;
        public string BrowserName { get; set; } = "firefox";
        public string DownloadDirectory { get; set; }
        public DownloadFormatMode FormatMode { get; set; } = DownloadFormatMode.VideoAndAudio;
        public FileNameTemplateMode FileNameMode { get; set; } = FileNameTemplateMode.ChannelAndId;

        public bool NotifyOnAdded { get; set; } = true;
        public bool NotifyOnCompleted { get; set; } = true;
        public bool NotifyOnError { get; set; } = true;

        public bool UseStrategy1 { get; set; } = true;
        public bool UseStrategy2 { get; set; } = true;
        public bool UseStrategy3 { get; set; } = true;
        public bool UseStrategy4 { get; set; } = true;

        public bool AutoClipboard { get; set; } = true;
        public bool AutoSessionReset { get; set; } = true;

        public AppSettings()
        {
            DownloadDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        public static AppSettings Load(string baseDir)
        {
            var settings = new AppSettings();
            string settingsPath = Path.Combine(baseDir, "settings.txt");
            string cookiesPath = Path.Combine(baseDir, "cookies.txt");

            bool hasCookiesFile = File.Exists(cookiesPath) && new FileInfo(cookiesPath).Length > 0;

            if (!File.Exists(settingsPath))
            {
                if (hasCookiesFile)
                    settings.AuthType = AuthMode.CookiesFile;
                settings.Save(baseDir);
                return settings;
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawLine in File.ReadAllLines(settingsPath, Encoding.UTF8))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                int eqIndex = line.IndexOf('=');
                if (eqIndex > 0)
                {
                    string key = line.Substring(0, eqIndex).Trim();
                    string val = line.Substring(eqIndex + 1).Trim();
                    map[key] = val;
                }
            }

            if (map.TryGetValue("browser", out string browserVal))
            {
                if (browserVal.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    settings.AuthType = AuthMode.None;
                }
                else
                {
                    settings.BrowserName = browserVal;
                    settings.AuthType = AuthMode.Browser;
                }
            }

            if (map.TryGetValue("auth_mode", out string authModeVal) &&
                Enum.TryParse(authModeVal, true, out AuthMode parsedAuth))
            {
                settings.AuthType = parsedAuth;
            }
            else if (hasCookiesFile && !map.ContainsKey("auth_mode"))
            {
                settings.AuthType = AuthMode.CookiesFile;
            }

            if (map.TryGetValue("download_dir", out string dirVal) && !string.IsNullOrWhiteSpace(dirVal))
            {
                settings.DownloadDirectory = dirVal;
            }

            if (map.TryGetValue("format", out string fmtVal) &&
                Enum.TryParse(fmtVal, true, out DownloadFormatMode parsedFmt))
            {
                settings.FormatMode = parsedFmt;
            }

            if (map.TryGetValue("filename_mode", out string fnVal) &&
                Enum.TryParse(fnVal, true, out FileNameTemplateMode parsedFn))
            {
                settings.FileNameMode = parsedFn;
            }

            if (map.TryGetValue("strategies", out string stratVal))
            {
                var parts = stratVal.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(s => s.Trim())
                                    .ToHashSet();
                settings.UseStrategy1 = parts.Contains("1");
                settings.UseStrategy2 = parts.Contains("2");
                settings.UseStrategy3 = parts.Contains("3");
                settings.UseStrategy4 = parts.Contains("4");

                if (!settings.UseStrategy1 && !settings.UseStrategy2 && !settings.UseStrategy3 && !settings.UseStrategy4)
                    settings.UseStrategy1 = true;
            }

            if (map.TryGetValue("auto_clipboard", out string clipVal) && bool.TryParse(clipVal, out bool bClip))
                settings.AutoClipboard = bClip;

            if (map.TryGetValue("auto_reset", out string resetVal) && bool.TryParse(resetVal, out bool bReset))
                settings.AutoSessionReset = bReset;

            if (map.TryGetValue("notify_added", out string nAddVal) && bool.TryParse(nAddVal, out bool bNAdd))
                settings.NotifyOnAdded = bNAdd;

            if (map.TryGetValue("notify_completed", out string nCompVal) && bool.TryParse(nCompVal, out bool bNComp))
                settings.NotifyOnCompleted = bNComp;

            if (map.TryGetValue("notify_error", out string nErrVal) && bool.TryParse(nErrVal, out bool bNErr))
                settings.NotifyOnError = bNErr;

            return settings;
        }

        public void Save(string baseDir)
        {
            string settingsPath = Path.Combine(baseDir, "settings.txt");

            var enabledStrategies = new List<string>();
            if (UseStrategy1) enabledStrategies.Add("1");
            if (UseStrategy2) enabledStrategies.Add("2");
            if (UseStrategy3) enabledStrategies.Add("3");
            if (UseStrategy4) enabledStrategies.Add("4");
            if (enabledStrategies.Count == 0) enabledStrategies.Add("1");

            string browserLine = AuthType == AuthMode.None
                ? "none"
                : (string.IsNullOrWhiteSpace(BrowserName) ? "firefox" : BrowserName.Trim());

            var sb = new StringBuilder();
            sb.AppendLine("# Конфигурация LocalShortsDownloader");
            sb.AppendLine($"auth_mode={AuthType}");
            sb.AppendLine($"browser={browserLine}");
            sb.AppendLine($"download_dir={DownloadDirectory}");
            sb.AppendLine($"format={FormatMode}");
            sb.AppendLine($"strategies={string.Join(",", enabledStrategies)}");
            sb.AppendLine($"auto_clipboard={AutoClipboard}");
            sb.AppendLine($"auto_reset={AutoSessionReset}");
            sb.AppendLine($"filename_mode={FileNameMode}");

            sb.AppendLine($"notify_added={NotifyOnAdded}");
            sb.AppendLine($"notify_completed={NotifyOnCompleted}");
            sb.AppendLine($"notify_error={NotifyOnError}");

            File.WriteAllText(settingsPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
