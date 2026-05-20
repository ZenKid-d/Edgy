using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Edgy.Converters;

public class BoolToPlayIconConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        (bool)value ? "❚❚" : "▶";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is bool b && b ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        !string.IsNullOrEmpty(value?.ToString()) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        (bool)value ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class StringToColorConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        try { return ColorConverter.ConvertFromString(value?.ToString() ?? "#FFFFFF") ?? Colors.White; }
        catch { return Colors.White; }
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class StringToBrushConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        try { return new SolidColorBrush((Color)(ColorConverter.ConvertFromString(value?.ToString() ?? "#FFFFFF") ?? Colors.White)); }
        catch { return Brushes.White; }
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class NavViewToBoolConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value?.ToString() == p?.ToString();
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class NavViewToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value?.ToString() == p?.ToString() ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class ProgressToSecondsConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type t, object p, CultureInfo c)
    {
        if (values[0] is double progress && values[1] is double duration)
            return progress * duration;
        return 0.0;
    }
    public object[] ConvertBack(object value, Type[] t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

// 0..1 waveform value → pixel bar height.
public class WaveHeightConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        var v = value is double d ? d : 0.3;
        return 6.0 + v * 78.0;
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

// [progress 0..1, totalWidth] → width of the played (accent) portion.
public class FractionToWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type t, object p, CultureInfo c)
    {
        if (values.Length >= 2 && values[0] is double frac && values[1] is double w)
            return Math.Max(0, Math.Min(1, frac)) * w;
        return 0.0;
    }
    public object[] ConvertBack(object value, Type[] t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}

public class ColorToBrushConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is Color col ? new SolidColorBrush(col) : Brushes.Transparent;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotImplementedException();
}
