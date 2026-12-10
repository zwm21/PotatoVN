using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace GalgameManager.Helpers.Converter;

/// <summary>
/// 根据发售日期是否包含有效年份返回控件可见性；传入 parameter=false 时反转结果。
/// </summary>
public class ReleaseDateToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, string language)
    {
        bool hasValidYear = value is DateTime dateTime && CategoryDerivationHelper.TryGetReleaseYear(dateTime).HasValue;
        if (parameter is false || (parameter is string paramStr && paramStr.Equals("false", StringComparison.OrdinalIgnoreCase)))
            hasValidYear = !hasValidYear;
        return hasValidYear ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, string language) =>
        throw new NotImplementedException();
}
