using System.Runtime.InteropServices;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.WinApp.Base.Models;
using GalgameManager.WinApp.Base.Models.Plugin;

namespace GalgameManager.Services;

public class SidebarService : ISidebarService
{
    private readonly ILocalSettingsService _localSettingsService;
    private readonly IInfoService _infoService;
    private readonly IPluginService _pluginService;
    private readonly object _lock = new();
    private readonly Dictionary<string, bool> _visibilityMap;

    /// <summary>
    /// 内置按钮定义。<br/>
    /// <see cref="SidebarButtonDefinition.AutoVisible"/> 显式写 <c>true</c> 是为了让
    /// 「无用户覆盖时的默认显隐」成为一眼可见的契约——插件页签是唯一偏离项（<c>false</c>），
    /// 不该让读者去猜字段默认值。<br/>
    /// <see cref="SidebarButtonDefinition.AllowOverride"/> 默认 <c>true</c>，只有插件页签
    /// 显式设为 <c>false</c>（由「有插件才显示」规则 + 设置页开关托管）。
    /// </summary>
    private readonly List<SidebarButtonDefinition> _builtInButtons =
    [
        new()
        {
            UniqueId = SidebarButtonIds.MultiStream,
            Title = "MultiStreamText".GetLocalized(),
            Placement = SidebarButtonPlacement.Menu,
            Order = 0,
            FallbackGlyph = "&#xE80F;",
            FluentGlyph = "&#xE80F;",
            AutoVisible = true,
        },
        new()
        {
            UniqueId = SidebarButtonIds.Home,
            Title = "Home_Text".GetLocalized(),
            Placement = SidebarButtonPlacement.Menu,
            Order = 1,
            FallbackGlyph = "&#xF0E2;",
            FluentGlyph = "&#xF0E2;",
            AutoVisible = true,
        },
        new()
        {
            UniqueId = SidebarButtonIds.Library,
            Title = "LibraryText".GetLocalized(),
            Placement = SidebarButtonPlacement.Menu,
            Order = 2,
            FallbackGlyph = "&#xE8B7;",
            FluentGlyph = "&#xE8B7;",
            AutoVisible = true,
        },
        new()
        {
            UniqueId = SidebarButtonIds.Category,
            Title = "CategoryText".GetLocalized(),
            Placement = SidebarButtonPlacement.Menu,
            Order = 3,
            FallbackGlyph = "&#xE7C1;",
            FluentGlyph = "&#xE7C1;",
            AutoVisible = true,
        },
        new()
        {
            UniqueId = SidebarButtonIds.AnnualReport,
            Title = "AnnualReportText".GetLocalized(),
            Placement = SidebarButtonPlacement.Footer,
            Order = 0,
            FallbackGlyph = "&#xE734;",
            FluentGlyph = "&#xE734;",
            AutoVisible = true,
        },
        new()
        {
            UniqueId = SidebarButtonIds.Info,
            Title = "InfoText".GetLocalized(),
            Placement = SidebarButtonPlacement.Footer,
            Order = 1,
            FallbackGlyph = "&#xE770;",
            FluentGlyph = "&#xE770;",
            AutoVisible = true,
        },
        new()
        {
            UniqueId = SidebarButtonIds.Account,
            Title = "AccountText".GetLocalized(),
            Placement = SidebarButtonPlacement.Footer,
            Order = 3,
            FallbackGlyph = "&#xE77B;",
            FluentGlyph = "&#xE77B;",
            AutoVisible = true,
        },
        new()
        {
            UniqueId = SidebarButtonIds.Plugin,
            Title = "Plugin".GetLocalized(),
            Placement = SidebarButtonPlacement.Footer,
            Order = 4,
            FallbackGlyph = "\uE710",
            FluentGlyph = "&#xE74C;",
            // 插件页签：无插件时隐藏，有插件时自动显示；覆盖位只认「强制显示」。
            // 历史遗留的 builtin:plugin = false 不压制 autoVisible（见
            // SidebarVisibilityResolver.ResolveVisible 的 allowOverride = false 分支），
            // 否则老用户升级后装了插件页签也永远出不来。
            AutoVisible = false,
            AllowOverride = false,
        },
        new()
        {
            UniqueId = SidebarButtonIds.Settings,
            Title = "SettingsText".GetLocalized(),
            Placement = SidebarButtonPlacement.Footer,
            Order = 100,
            FallbackGlyph = "&#xE713;",
            FluentGlyph = "&#xE713;",
            AutoVisible = true,
        },
    ];

    private readonly Dictionary<string, SidebarButtonDefinition> _pluginButtons = [];

    public event Action? ButtonsChanged;

    public SidebarService(ILocalSettingsService localSettingsService, IInfoService infoService,
        IPluginService pluginService)
    {
        _localSettingsService = localSettingsService;
        _infoService = infoService;
        _pluginService = pluginService;
        _visibilityMap = _localSettingsService
            .ReadSettingAsync<Dictionary<string, bool>>(KeyValues.SidebarButtonVisibility).Result ?? [];
        _localSettingsService.OnSettingChanged += OnLocalSettingChanged;
        // 插件集合变化（安装 / 卸载）时重算插件页签的自动显隐。
        // PluginsChanged 可能在后台线程触发（LoadPluginTask），RaiseButtonsChanged 内部会切 UI 线程。
        _pluginService.PluginsChanged += OnPluginsChanged;
    }

    private void OnPluginsChanged() => RaiseButtonsChanged();

    public IReadOnlyList<SidebarButton> GetButtons()
    {
        lock (_lock)
        {
            return _builtInButtons.Concat(_pluginButtons.Values)
                .Select(ToButton)
                .OrderBy(b => b.Placement)
                .ThenBy(b => b.Order)
                .ThenBy(b => b.Title, StringComparer.CurrentCulture)
                .ToList();
        }
    }

    public async Task SaveVisibilityAsync(IReadOnlyDictionary<string, bool> visibility)
    {
        Dictionary<string, bool> map;
        lock (_lock)
        {
            // 只覆写可编辑项；AllowOverride == false 的按钮（插件页签、未来的控制台页签）
            // 在现有覆盖表里的键值对必须原样保留。少了这一步，在
            // SidebarButtonVisibilityDialog 点一次「确定」就会把设置页开关刚写进去的
            // builtin:plugin 覆盖位抹掉，变成「设置里开着、页签却不显示」的双头状态。
            map = SidebarVisibilityResolver.MergeUserVisibility(_visibilityMap, visibility, LockedButtonIds);
            _visibilityMap.Clear();
            foreach (KeyValuePair<string, bool> pair in map)
                _visibilityMap[pair.Key] = pair.Value;
        }

        await _localSettingsService.SaveSettingAsync(KeyValues.SidebarButtonVisibility, map);
        RaiseButtonsChanged();
    }

    /// <summary>
    /// 不允许被对话框改写的内置按钮 id 集合（<see cref="SidebarButtonDefinition.AllowOverride"/> 为 false）。
    /// 锁可重入，因此能在持有 <see cref="_lock"/> 的调用方里安全调用。
    /// </summary>
    private IReadOnlySet<string> LockedButtonIds
    {
        get
        {
            lock (_lock)
            {
                HashSet<string> ids = [];
                foreach (SidebarButtonDefinition button in _builtInButtons)
                    if (!button.AllowOverride) ids.Add(button.UniqueId);
                return ids;
            }
        }
    }

    public bool IsForceShown(string uniqueId)
    {
        if (string.IsNullOrEmpty(uniqueId)) return false;
        lock (_lock)
            return _visibilityMap.TryGetValue(uniqueId, out bool value) && value;
    }

    public async Task ClearOverrideAsync(string uniqueId)
    {
        if (string.IsNullOrEmpty(uniqueId)) return;
        if (uniqueId == SidebarButtonIds.Settings) return;
        if (_builtInButtons.All(button => button.UniqueId != uniqueId) && !_pluginButtons.ContainsKey(uniqueId))
            throw new PvnException($"No button with uniqueId '{uniqueId}' exists.");

        Dictionary<string, bool> map;
        lock (_lock)
        {
            _visibilityMap.Remove(uniqueId);
            map = new Dictionary<string, bool>(_visibilityMap);
        }

        await _localSettingsService.SaveSettingAsync(KeyValues.SidebarButtonVisibility, map);
        RaiseButtonsChanged();
    }

    public async Task SetVisibilityAsync(string uniqueId, bool isVisible)
    {
        if (uniqueId == SidebarButtonIds.Settings) return;
        if (_builtInButtons.All(button => button.UniqueId != uniqueId) && !_pluginButtons.ContainsKey(uniqueId))
            throw new PvnException($"No button with uniqueId '{uniqueId}' exists.");
        // 只提交这一项：SaveVisibilityAsync 会以现有覆盖表为基底做合并，
        // 所以不必（也不应该）把整张表再塞回去当更新集——那样 existingMap 与
        // updatedEditableMap 会是同一个引用，合并逻辑就失去意义了。
        await SaveVisibilityAsync(new Dictionary<string, bool> { [uniqueId] = isVisible });
    }

    public void RegisterPluginButton(Guid pluginId, string pluginName, SidebarButtonInfo button, Func<Task> onClick)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(button.Id);
        ArgumentNullException.ThrowIfNull(button);
        ArgumentNullException.ThrowIfNull(onClick);

        SidebarButtonDefinition definition = new()
        {
            UniqueId = SidebarButtonIds.CreatePluginButtonId(pluginId, button.Id),
            Title = button.Text,
            Description = pluginName,
            Placement = button.Placement,
            Order = GetNextPluginOrder(button.Placement),
            FallbackGlyph = button.FallbackGlyph,
            FluentGlyph = button.FluentGlyph,
            IsPlugin = true,
            Callback = onClick,
            PluginId = pluginId,
            PluginInfo = new PluginInfo
            {
                Id = pluginId,
                Name = pluginName,
                Description = pluginName,
            },
        };

        lock (_lock)
        {
            if (_pluginButtons.TryGetValue(definition.UniqueId, out SidebarButtonDefinition? existing))
                if (existing.Placement == definition.Placement)
                    definition.Order = existing.Order;
            _pluginButtons[definition.UniqueId] = definition;
        }

        RaiseButtonsChanged();
    }

    public void UnregisterPluginButton(Guid pluginId, string buttonId)
    {
        var uniqueId = SidebarButtonIds.CreatePluginButtonId(pluginId, buttonId);
        bool changed;
        lock (_lock) changed = _pluginButtons.Remove(uniqueId);
        if (changed) RaiseButtonsChanged();
    }

    public void UnregisterAllPluginButtons(Guid pluginId)
    {
        var changed = false;
        lock (_lock)
        {
            List<string> keys = _pluginButtons
                .Where(pair => pair.Value.PluginId == pluginId)
                .Select(pair => pair.Key)
                .ToList();
            foreach (var key in keys) changed |= _pluginButtons.Remove(key);
        }
        if (changed) RaiseButtonsChanged();
    }

    public bool IsPluginButton(string uniqueId)
    {
        lock (_lock) return _pluginButtons.ContainsKey(uniqueId);
    }

    public async Task InvokeButtonAsync(string uniqueId)
    {
        SidebarButtonDefinition? definition;
        lock (_lock) definition = _pluginButtons.GetValueOrDefault(uniqueId);
        if (definition?.Callback is null) return;
        if (definition.PluginInfo is not null)
            await PluginInvokeHelper.InvokeAsync(definition.PluginInfo, definition.Callback, _infoService);
        else
            await definition.Callback();
    }

    private SidebarButton ToButton(SidebarButtonDefinition definition)
    {
        // 插件页签的自动规则依赖运行时插件数，其余按钮用定义里的静态 AutoVisible
        bool autoVisible = definition.UniqueId == SidebarButtonIds.Plugin
            ? SidebarVisibilityResolver.ShouldShowPluginTab(_pluginService.PluginCount)
            : definition.AutoVisible;
        return new SidebarButton
        {
            UniqueId = definition.UniqueId,
            Title = definition.Title,
            Description = definition.Description,
            Placement = definition.Placement,
            // Settings 恒显是硬约束，排在解析之前；其余走三态判定。
            // _visibilityMap 的读取已在 GetButtons() 的 lock 内（ToButton 只在那里被调用）。
            IsVisible = definition.UniqueId == SidebarButtonIds.Settings ||
                        SidebarVisibilityResolver.ResolveVisible(
                            SidebarVisibilityResolver.ToMode(_visibilityMap, definition.UniqueId),
                            autoVisible, definition.AllowOverride),
            AllowOverride = definition.AllowOverride,
            IsPlugin = definition.IsPlugin,
            FallbackGlyph = definition.FallbackGlyph,
            FluentGlyph = definition.FluentGlyph,
            Order = definition.Order,
        };
    }

    private int GetNextPluginOrder(SidebarButtonPlacement placement)
    {
        lock (_lock)
        {
            int builtInMax = _builtInButtons
                .Where(button => button.Placement == placement)
                .Where(button => placement != SidebarButtonPlacement.Footer || button.UniqueId != SidebarButtonIds.Settings)
                .Select(button => button.Order)
                .DefaultIfEmpty(-1)
                .Max();
            int pluginMax = _pluginButtons.Values
                .Where(button => button.Placement == placement)
                .Select(button => button.Order)
                .DefaultIfEmpty(builtInMax)
                .Max();
            return Math.Max(builtInMax, pluginMax) + 1;
        }
    }

    private void OnLocalSettingChanged(string key, object? value)
    {
        if (key != KeyValues.SidebarButtonVisibility)
            return;

        lock (_lock)
        {
            _visibilityMap.Clear();
            if (value is Dictionary<string, bool> visibility)
            {
                foreach (KeyValuePair<string, bool> pair in visibility)
                    _visibilityMap[pair.Key] = pair.Value;
            }
        }

        RaiseButtonsChanged();
    }

    private void RaiseButtonsChanged()
    {
        try
        {
            UiThreadInvokeHelper.Invoke(() => ButtonsChanged?.Invoke());
        }
        catch (Exception ex) when (ex is COMException or TypeInitializationException)
        {
            ButtonsChanged?.Invoke();
        }
    }

    private sealed class SidebarButtonDefinition
    {
        public required string UniqueId { get; init; }
        public required string Title { get; init; }
        public string? Description { get; init; }
        public SidebarButtonPlacement Placement { get; init; }
        public int Order { get; set; }
        public string? FallbackGlyph { get; init; }
        public string? FluentGlyph { get; init; }
        public bool IsPlugin { get; init; }
        public Func<Task>? Callback { get; init; }
        public Guid? PluginId { get; init; }

        /// <summary>
        /// 无用户覆盖时的默认显隐。插件页签是唯一的内置偏离项（<c>false</c>，
        /// 由 <see cref="SidebarVisibilityResolver.ShouldShowPluginTab"/> 在运行时覆写）。
        /// </summary>
        public bool AutoVisible { get; init; } = true;

        /// <summary>
        /// 是否允许用户在 <c>SidebarButtonVisibilityDialog</c> 里改写它的覆盖位。
        /// <c>false</c> 表示由专门规则或设置页开关托管。
        /// </summary>
        public bool AllowOverride { get; init; } = true;
        public PluginInfo? PluginInfo { get; init; }
    }
}
