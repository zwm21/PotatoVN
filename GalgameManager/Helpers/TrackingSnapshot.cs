namespace GalgameManager.Helpers;

/// <summary>
/// 控制台 <c>track</c> 命令与「用时追踪条」共用的只读快照。<br/>
/// 不可变 record：一次性把跨线程读到的多个字段打包，避免 UI 层分别读
/// <c>CurrentPlayTime</c> / <c>ProcessId</c> / <c>BreakReminderInterval</c> 时拿到
/// 不同时刻的组合（显示用途允许差一分钟，但不允许自相矛盾）。
/// </summary>
/// <param name="GameName">游戏名；无活跃任务时为空串</param>
/// <param name="ProcessId">当前追踪的进程 Id；未知（尚未取到或已退出）为 <c>null</c></param>
/// <param name="WallClock">自任务创建起的墙钟时间（含启动器转交的等待）</param>
/// <param name="RecordedMinutes">本次已计入的游玩分钟数</param>
/// <param name="MinutesToBreakReminder">距下次休息提醒的剩余分钟；提醒关闭或未开始时为 <c>null</c></param>
/// <param name="IsTracking">是否有活跃的追踪任务</param>
public sealed record TrackingSnapshot(
    string GameName,
    int? ProcessId,
    TimeSpan WallClock,
    int RecordedMinutes,
    int? MinutesToBreakReminder,
    bool IsTracking);
