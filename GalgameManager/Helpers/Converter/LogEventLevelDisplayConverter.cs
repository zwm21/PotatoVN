using Microsoft.UI.Xaml.Data;
using Serilog.Events;

namespace GalgameManager.Helpers.Converter;

/// <summary>
/// 把 <see cref="LogEventLevel"/>（含 <c>null</c> = 不限级别）显示成控制台级别下拉的文案。<br/>
/// 本地化 key 走 <c>GetLocalized</c> 而不是 resw 的 x:Uid：这个下拉的项是代码里构造的
/// <c>LogEventLevel?</c> 值，没有可挂 x:Uid 的具名元素。
/// </summary>
public class LogEventLevelDisplayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not LogEventLevel level) return "ConsolePage_MinLevel_All".GetLocalized();
        return level switch
        {
            LogEventLevel.Verbose => "ConsolePage_MinLevel_Verbose".GetLocalized(),
            LogEventLevel.Debug => "ConsolePage_MinLevel_Debug".GetLocalized(),
            LogEventLevel.Information => "ConsolePage_MinLevel_Information".GetLocalized(),
            LogEventLevel.Warning => "ConsolePage_MinLevel_Warning".GetLocalized(),
            LogEventLevel.Error => "ConsolePage_MinLevel_Error".GetLocalized(),
            LogEventLevel.Fatal => "ConsolePage_MinLevel_Fatal".GetLocalized(),
            _ => level.ToString(),
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => LogEventLevel.Information;
}
