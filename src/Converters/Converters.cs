using MyFileAssistant.Models;
using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace MyFileAssistant.Converters
{
    public class StatusToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is TransferStatus)
            {
                TransferStatus status = (TransferStatus)value;
                switch (status)
                {
                    case TransferStatus.Completed:
                        return new SolidColorBrush(Colors.Green);
                    case TransferStatus.Failed:
                        return new SolidColorBrush(Colors.Red);
                    case TransferStatus.Transferring:
                        return new SolidColorBrush(Colors.Orange);
                    default:
                        return new SolidColorBrush(Colors.Gray);
                }
            }
            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class StatusToTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is TransferStatus)
            {
                TransferStatus status = (TransferStatus)value;
                switch (status)
                {
                    case TransferStatus.Completed:
                        return "完成";
                    case TransferStatus.Failed:
                        return "失败";
                    case TransferStatus.Transferring:
                        return "传输中";
                    case TransferStatus.Pending:
                        return "等待中";
                    default:
                        return "未知";
                }
            }
            return "未知";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class BoolToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool)
            {
                bool isRunning = (bool)value;
                return isRunning ? new SolidColorBrush(Colors.LimeGreen) : new SolidColorBrush(Colors.Red);
            }
            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class DirectionToTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is TransferDirection)
            {
                TransferDirection direction = (TransferDirection)value;
                return direction == TransferDirection.Send ? "发送" : "接收";
            }
            return "未知";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class DirectionToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is TransferDirection)
            {
                TransferDirection direction = (TransferDirection)value;
                return direction == TransferDirection.Send
                    ? new SolidColorBrush(Color.FromRgb(0x19, 0x76, 0xD2))
                    : new SolidColorBrush(Color.FromRgb(0x45, 0x7B, 0x3B));
            }
            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class FileSizeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is long) && !(value is int))
                return "0B";

            double size = System.Convert.ToDouble(value);
            string[] units = { "B", "K", "M", "G", "T" };
            int unitIndex = 0;

            while (size >= 1024 && unitIndex < units.Length - 1)
            {
                size /= 1024;
                unitIndex++;
            }

            if (unitIndex == 0)
                return string.Format("{0:0}{1}", size, units[unitIndex]);

            return size >= 10
                ? string.Format("{0:0}{1}", size, units[unitIndex])
                : string.Format("{0:0.#}{1}", size, units[unitIndex]);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
