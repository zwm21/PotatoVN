namespace GalgameManager.Helpers;

/// <summary>
/// 控制台页面专用的纯托管格式化辅助。<br/>
/// 刻意与 <see cref="PlayTimeSummaryHelper"/> 分开：那一个面向「累计游玩分钟数」，
/// 语义是整分钟 + <c>TimeAsHour</c> 用户偏好；这里是「墙钟计时」与「文件体积」，
/// 前者要求秒级跳动、后者要求小数精度，混在一起只会让两边的调用方互相踩。
/// 零 WinRT / 零 <c>App</c> 依赖，单测可在没有 WinAppSDK bootstrap 的进程里直接跑。
/// </summary>
public static class ConsoleFormatHelper
{
    /// <summary>
    /// 把墙钟时间格式成 <c>HH:mm:ss</c>，小时不折成天数。<br/>
    /// 负值（系统时钟被回拨、或 <c>DateTime.Now - StartTime</c>出现负差）钳到
    /// <see cref="TimeSpan.Zero"/>——显示 <c>-00:00:01</c> 只会让人以为软件坏了。<br/>
    /// 超过 24 小时继续往上累加（<c>25:10:05</c>）而不是折成 <c>1d 01:10:05</c>：
    /// 控制台是排障页，用户要的是「这个进程到底跑了多久」，折成天数反而要多算一步。<br/>
    /// 之所以不能复用 <see cref="PlayTimeSummaryHelper.FormatDuration"/>：那个按整分钟取整，
    /// 一条要每秒跳一次的计时条会被它钉死在同一分钟上，肉眼看不出在走。
    /// </summary>
    public static string FormatWallClock(TimeSpan wallClock)
    {
        TimeSpan clamped = wallClock < TimeSpan.Zero ? TimeSpan.Zero : wallClock;
        // TotalHours 取整后补零到两位：25 小时显示 25，1 小时显示 01
        return $"{(int)clamped.TotalHours:00}:{clamped.Minutes:00}:{clamped.Seconds:00}";
    }

    /// <summary>
    /// 把字节数格式成人类可读的体积。<br/>
    /// 阈值：<c>&lt; 1 KiB</c> 显示 <c>X B</c>；<c>&lt; 1 MiB</c> 显示一位小数 <c>X.X KB</c>；
    /// 其余显示两位小数 <c>X.XX MB</c>。<br/>
    /// 存在的理由是原来的实现用整数除法 <c>bytes / (1024 * 1024)</c>，
    /// 一个几百 KB 的数据库会被截成 <c>0 MB</c>，看起来像文件不存在。
    /// </summary>
    public static string FormatFileSize(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }
}
