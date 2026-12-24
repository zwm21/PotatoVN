namespace GalgameManager.Enums;

public enum EventType
{
    // 保留历史数值占位，避免事件编号漂移。
    PvnSyncEvent,
    PvnSyncEmptyEvent,
    PvnAccountEvent,
    BgmOAuthEvent, // Bgm账号相关的事件
    GalgameEvent,
    AppError,
    /// <summary>
    /// 不严重的意外错误，这类事件只会在打开开发者模式时通知
    /// </summary>
    NotCriticalUnexpectedError,
    
    /// <summary>
    /// 后台任务失败触发的事件
    /// </summary>
    BgTaskFailEvent,
    
    /// <summary>
    /// 后台任务成功触发的事件
    /// </summary>
    BgTaskSuccessEvent,
    
    PageError,
    UpgradeError,
    PluginError,
    PluginEvent,
}