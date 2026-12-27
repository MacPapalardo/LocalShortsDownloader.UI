using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LocalShortsDownloader.UI
{
    public enum ToastType
    {
        Added,
        Completed,
        Error
    }

    public partial class ToastWindow : Window
    {
        private readonly DispatcherTimer _closeTimer = new DispatcherTimer();

        public ToastWindow(string title, string subtitle, ToastType type = ToastType.Added)
        {
            InitializeComponent();
            TitleText.Text = title;
            SubtitleText.Text = subtitle;

            ApplyVisualStyle(type);

            _closeTimer.Interval = TimeSpan.FromSeconds(type == ToastType.Error ? 3.5 : 2.5);
            _closeTimer.Tick += CloseTimer_Tick;
        }

        private void ApplyVisualStyle(ToastType type)
        {
            switch (type)
            {
                case ToastType.Completed:
                    // Зелёная галочка
                    IconPath.Data = Geometry.Parse("M 3.5,8.5 L 6.8,11.8 L 13,4.5");
                    var greenBrush = (SolidColorBrush)new BrushConverter().ConvertFromString("#81C995");
                    IconPath.Stroke = greenBrush;
                    SubtitleText.Foreground = greenBrush;
                    break;

                case ToastType.Error:
                    // Красный крестик
                    IconPath.Data = Geometry.Parse("M 4,4 L 12,12 M 12,4 L 4,12");
                    var redBrush = (SolidColorBrush)new BrushConverter().ConvertFromString("#F28B82");
                    IconPath.Stroke = redBrush;
                    SubtitleText.Foreground = redBrush;
                    break;

                case ToastType.Added:
                default:
                    // Голубая стрелка добавления
                    IconPath.Data = Geometry.Parse("M 8,3.5 L 8,11.5 M 4.5,8.5 L 8,12 L 11.5,8.5 M 3.5,14 L 12.5,14");
                    var blueBrush = (SolidColorBrush)new BrushConverter().ConvertFromString("#A8C7FA");
                    IconPath.Stroke = blueBrush;
                    SubtitleText.Foreground = blueBrush;
                    break;
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Right - ActualWidth - 18;
            Top = workArea.Bottom - ActualHeight - 18;

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));
            BeginAnimation(OpacityProperty, fadeIn);

            _closeTimer.Start();
        }

        private void CloseTimer_Tick(object sender, EventArgs e)
        {
            _closeTimer.Stop();

            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250));
            fadeOut.Completed += (s, _) => Close();
            BeginAnimation(OpacityProperty, fadeOut);
        }
    }
}
