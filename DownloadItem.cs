using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace LocalShortsDownloader.UI
{
    public class DownloadItem : INotifyPropertyChanged
    {
        public string Url { get; set; }
        public string VideoId { get; set; }

        public bool WasSessionReset { get; set; } = false;

        private string _status = "В очереди";
        public string Status
        {
            get => _status;
            set
            {
                if (_status != value)
                {
                    _status = value;
                    OnPropertyChanged();
                }
            }
        }

        private double _progressValue = 0;
        public double ProgressValue
        {
            get => _progressValue;
            set
            {
                if (Math.Abs(_progressValue - value) > 0.01)
                {
                    _progressValue = value;
                    OnPropertyChanged();
                }
            }
        }

        private string _progress = "0%";
        public string Progress
        {
            get => _progress;
            set
            {
                if (_progress != value)
                {
                    _progress = value;
                    if (double.TryParse(value.TrimEnd('%'), NumberStyles.Any, CultureInfo.InvariantCulture, out double val))
                    {
                        ProgressValue = val;
                    }
                    OnPropertyChanged();
                }
            }
        }

        private string _strategy = "-";
        public string Strategy
        {
            get => _strategy;
            set
            {
                if (_strategy != value)
                {
                    _strategy = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
