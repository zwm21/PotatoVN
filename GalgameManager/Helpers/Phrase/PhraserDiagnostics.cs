using Refit;

namespace GalgameManager.Helpers.Phrase;

internal static class PhraserDiagnostics
{
    /// <summary>
    /// 生成不含认证头的异常诊断文本，用于日志记录。
    /// </summary>
    public static string Describe(Exception exception) => exception switch
    {
        ApiException api =>
            $"{exception.GetType().Name}(HTTP {(int)api.StatusCode} {api.StatusCode}): {api.Message}",
        TaskCanceledException or TimeoutException =>
            $"Timeout({exception.GetType().Name}): {exception.Message}",
        _ => $"{exception.GetType().Name}: {exception.Message}",
    };
}
