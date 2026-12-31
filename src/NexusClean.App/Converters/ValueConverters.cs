using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Utilities;

namespace NexusClean.App.Converters;

public sealed class BytesToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value switch
        {
            long l => ByteFormatter.Format(l),
            int i => ByteFormatter.Format(i),
            double d => ByteFormatter.Format((long)d),
            _ => "0 B"
        };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (parameter is string s && s.Equals("invert", StringComparison.OrdinalIgnoreCase)) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility v && v == Visibility.Visible;
}

public sealed class InvertBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : false;
}

public sealed class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool empty = value == null || (value is string s && string.IsNullOrWhiteSpace(s)) || (value is int i && i == 0);
        if (parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase)) empty = !empty;
        return empty ? Visibility.Collapsed : Visibility.Visible;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class RiskToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        RiskLevel.Safe => new SolidColorBrush(Color.FromRgb(0x36, 0xD6, 0x9A)),
        RiskLevel.Caution => new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x4D)),
        RiskLevel.High => new SolidColorBrush(Color.FromRgb(0xFF, 0x52, 0x68)),
        _ => new SolidColorBrush(Color.FromRgb(0x36, 0xCF, 0xFF))
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class IntegrityToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        BackupIntegrityStatus.Verified => new SolidColorBrush(Color.FromRgb(0x36, 0xD6, 0x9A)),
        BackupIntegrityStatus.Corrupted => new SolidColorBrush(Color.FromRgb(0xFF, 0x52, 0x68)),
        BackupIntegrityStatus.Missing => new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x4D)),
        _ => new SolidColorBrush(Color.FromRgb(0x36, 0xCF, 0xFF))
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class SignatureToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        SignatureStatus.Valid => new SolidColorBrush(Color.FromRgb(0x36, 0xD6, 0x9A)),
        SignatureStatus.Invalid => new SolidColorBrush(Color.FromRgb(0xFF, 0x52, 0x68)),
        SignatureStatus.Unsigned => new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x4D)),
        _ => new SolidColorBrush(Color.FromRgb(0x94, 0xA6, 0xC2))
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class SeverityToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        NotificationSeverity.Success => new SolidColorBrush(Color.FromRgb(0x36, 0xD6, 0x9A)),
        NotificationSeverity.Warning => new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x4D)),
        NotificationSeverity.Error => new SolidColorBrush(Color.FromRgb(0xFF, 0x52, 0x68)),
        _ => new SolidColorBrush(Color.FromRgb(0x36, 0xCF, 0xFF))
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class LogLevelToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var lvl = value?.ToString() ?? "";
        return lvl switch
        {
            "Error" or "Critical" => new SolidColorBrush(Color.FromRgb(0xFF, 0x52, 0x68)),
            "Warning" => new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x4D)),
            _ => new SolidColorBrush(Color.FromRgb(0x36, 0xCF, 0xFF))
        };
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class DateTimeShortConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is DateTimeOffset dto) return dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        if (value is DateTime dt) return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        return "—";
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class SafeImageSourceConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 320;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
