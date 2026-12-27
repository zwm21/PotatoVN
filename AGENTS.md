# AGENTS.md

## 用途与操作边界
- 本文件是仓库唯一的 AI 规则事实源；只把跨任务仍有效的可复用事实补在这里，不要新建并行规则或进度日志。
- 编辑前运行 `git status --short`，保留所有既有用户改动；不得回退、重暂存、重格式化或覆盖无关工作。
- 工具访问不是授权：除非用户明确要求，不创建/切换分支、不提交、不推送、不发 PR、不改仓库设置、不消耗真实服务配额。
- 删除文件必须移入回收站；不得永久删除。临时脚本、图像等放入子目录，保持仓库卫生。
- 测试绝不使用或改动开发者真实配置、凭据、令牌、会话、provider 或项目设置；相关路径全部重定向到临时目录。
- 不新增 NuGet 包，不新增反射；确需跨越边界时先说明原因并验证裁剪、插件兼容与测试。
- 不触碰 `publish/` 或真实用户数据，除非用户明确要求；发布脚本的删除行为尤其要先核对目标路径。

## 仓库地图
- `GalgameManager/`：WinUI 3 客户端，目标 `net10.0-windows10.0.22621.0`，MVVM。
- `GalgameManager.Core/`：共享核心库；项目未显式启用 nullable，跨边界时格外注意 null 契约。
- `GalgameManager.WinApp.Base/`：插件 SDK 与二进制兼容面，属于解决方案项目。
- `GalgameManager.Test/`：NUnit 测试项目。
- `AuthServer/`：已废弃的独立 Flask 组件；`GalgameManager.Tool/`：独立 C++ 工具，均不在解决方案内。
- `.editorconfig` 是格式与命名权威；`.gitattributes` 规定文本文件使用 CRLF；`Directory.Build.props` 为客户端与测试项目提供 x64 平台默认值。

## 构建、测试与分发
- 还原：`dotnet restore GalgameManager.sln`；构建解决方案：`dotnet build GalgameManager.sln`；仅客户端：`dotnet build GalgameManager/GalgameManager.csproj`。
- `Directory.Build.props` 将 `GalgameManager` 与 `GalgameManager.Test` 的空/`AnyCPU` 默认平台映射为 `x64`；`GalgameManager.WinApp.Base` 保持 `AnyCPU`，解决方案构建无需 `-m:1`。
- 构建需要 Windows、.NET 10 SDK 以及 MSBuild/Windows SDK/WinUI/Windows App SDK 工具链；CI 显式安装 MSBuild，不要声称只装 .NET SDK 就足够。
- 主程序与测试已迁至 `net10.0`；`GalgameManager.Core` 与 `GalgameManager.WinApp.Base` 暂保持 `net8.0`（保护插件兼容面），便携裁剪 `_BclTrim` 对应 `10.0.*/net10.0`。
- 分发仅有自包含 portable 包，不再产 MSIX/Store 包，也没有 `UpdateService`；`Package.appxmanifest` 仍提供基础版本，`win10-<platform>.pubxml` 仍提供 SelfContained/RuntimeIdentifier 等发布设置，不得删除。
- 工程里的 MSIX 工具属性是便携构建的遗留配置，当前不参与分发；不要据其恢复 MSIX 发布流程。
- 本地发布：`pwsh -File GalgameManager/BuildScripts/Publish-Portable.ps1 [-Platform x64|x86|arm64]`；CI 等价流程在 `.github/workflows/build.yml`。
- `Publish-Portable.ps1` 会无条件递归删除 `publish/portable` 和同名版本目标目录；不得指向含用户数据的输出目录。
- 动态版本依赖完整 Git 历史；CI 必须 `fetch-depth: 0`，浅克隆会把提交数退化为 `1/0`。
- 便携包根目录受加载机制约束：托管/原生 DLL、`.pri`、exe、deps/runtimeconfig、appsettings 必须留在根目录；PDB 必须与程序集同目录，否则异常堆栈和崩溃诊断丢文件名/行号。
- 免安装 Bootstrap 必须使用生成的 `Microsoft.WindowsAppSDK.Release` / `Runtime.Version` 常量，不能硬编码运行时版本。
- 若重新启用 R2R，`PublishReadyToRunExclude` 的 Identity 必须带 `.dll`；当前发布配置已关闭 R2R。
- 清理 Windows App SDK AI 栈必须使用显式文件清单，不能用 `Microsoft.Windows.AI.*` 通配符；`Microsoft.Graphics.Imaging.Projection.dll` 等通用投影必须保留。
- 纯语言目录只含 WinUI `.mui`；应用三语文案在 `resources.pri`，整理时只删纯 `.mui` 目录并保留 `zh-CN`、`en-us`、`ja-JP`。
- `Assets/Data/vn_mapper.db` 是 `PhraseHelper` 的运行期依赖，不是死重，不得从发布布局删除。
- `dotnet test GalgameManager.Test/GalgameManager.Test.csproj` 默认排除 `Phraser`，但包含 `E2E`；离线单测使用 `--filter "TestCategory!=E2E&TestCategory!=Phraser"`。
- 升级 UI E2E 需要已构建的 x64 unpackaged exe、WinApp CLI 和交互式桌面；缺 CLI 应做能力跳过，不能静默通过。
- 迭代时运行最相关的最小范围测试；只有要求完整验证或声称 push-ready 时才运行完整验证。
- `dotnet build` 是主要 analyzer/lint 通道；不要全局抑制 `IL2026/IL2104`，不要手改 `obj/**/*.g.cs`。

## C#、MVVM 与设置
- 遵循 `.editorconfig` 和邻近代码风格；保留文件现有行尾，C# 新文件使用 CRLF。
- 客户端采用 MVVM；优先构造注入，ViewModel 只持有 UI 状态和编排，业务逻辑放服务/模型，code-behind 只做视图胶水。
- 使用既有 CommunityToolkit.Mvvm 模式（`ObservableObject`、`[ObservableProperty]`、`[RelayCommand]`、`partial`）。
- XAML 优先 `x:Bind`，模板在既有模式下使用 `x:DataType`；复用 `Setting`、`SettingToggleSwitch`、`ComboBoxWithI18N`、`Panel` 等控件。
- 本地化用 `x:Uid` / `GetLocalized()`；`.resw` 只能通过 `GalgameManager/Strings/resw_tool.py` 搜索、增删、改、校验，禁止手改。
- UI 边界异常交给 `IInfoService`；不要静默吞错，除非是明确的 best-effort 路径。
- 新增设置需同步 key、默认值、ViewModel、UI、本地化和 `LocalSettingsServiceTest.TryGetDefaultValue_*`；默认值 case 的 `(T?)(object?)value` 必须与调用方 `T` 的运行时类型一致。
- 仅针对 WinRT 投影集合禁用 LINQ/`foreach`：portable trimming 会剥掉 `IEnumerable`，应使用 `.Count` + 索引器；普通 `ObservableCollection<T>` 不受此限。
- `ReadSettingAsync<T>` 非 MSIX 小值分支必须在首个 `await` 前同步返回；大量调用方在 UI 线程使用 `.Result`，插入 `await` 会引入死锁。
- `SaveSettingAsync<T>` 的 DB 写段是同步的，但方法随后仍会 `await` 事件派发；不能把整个方法视为同步完成。
- `LockableProperty<T>` 的 XAML 绑定必须指向 `.Value`（如 `Name.Value`、`Developer.Value`），不要绑定包装对象。
- `AdvancedCollectionView` 的 Add/Remove/Insert/Clear 会改写 `Source`；刷新单项时先确认实例仍在 `Source`，Custom 排序用 `RefreshFilter()`，其他排序用 `Refresh()`。
- 只捕获 `this` 的 ACV `Filter` 委托按 Method+Target 相等，重新赋值会被 setter 短路；条件或条目状态变化必须显式 `RefreshFilter()`。
- 无 UI 的 ACV 单测必须先用空集合构造视图，再填充数据源；非空构造会触发 WinRT `CurrentChangingEventArgs`。
- Portable trimming 仅在 `PotatoVnPortable=true` 且 `Configuration=Release` 生效；必须保留 `BuiltInComInteropSupport=true`，否则 COM 文件选择器、快捷方式和静音任务会失效。
- `Views/GalgamePage.xaml` 的 `x:Class` 是 `HomeDetailPage`，映射到 `GalgameViewModel`，导航参数为 `GalgamePageParameter`。
- 仓库有两个同名 `PageEnum`：`GalgameManager.Enums` 与 `GalgameManager.WinApp.Base.Contracts.NavigationApi`，检索和引用时必须检查 using。
- `HotkeyInputBox` 与 `FlexibleHotkeyInputBox` 两套热键捕获都在使用；`HomeViewModel` 与 `LibraryViewModel` 也有重复游戏操作，修改一侧时检查另一侧。
- `SettingToggleSwitch` 文件位于 `Views/Control`，命名空间却是 `GalgameManager.Views`，依赖属性 owner 写成 `SettingExpander`；按目录、命名空间或 owner 检索都可能误判。

## 启动、崩溃与插件
- 免安装第二实例必须先 `RedirectToMainInstanceAsync()` 再解析服务；`LocalSettingsService` 构造会独占打开设置库，顺序颠倒会抛 `IOException`。
- 完整备份/恢复必须先于 DI；`FullBackupWindow` 要留到主窗口创建后再关闭，否则最后一个窗口关闭会直接结束进程。
- 运行中的 LiteDB 文件被实例独占；不要在运行时直接打包或替换 `UserData`/`Settings`，完整备份/恢复走 `FullBackupService`。
- `App_UnhandledException` 内异常绝不能逃逸，否则 WinUI 会递归回调并栈溢出；安全模式启动不足 60 秒再次崩溃时，清 `LastError`、用 Win32 弹窗后终止。
- 插件程序集必须先注册 `IXamlMetadataProvider` 再初始化；插件 Page 必须经 `PluginHostPage` + `PluginXamlHost.EnterScope` 创建。
- 插件热重载暂存目录必须位于 `AppStoragePaths.LocalDataPath`，不得写 `AppContext.BaseDirectory`；MSIX 安装目录只读，运行期文件也不要写程序目录。
- `GalgameManager.WinApp.Base` 是二进制兼容面：不得删除或修改既有公共签名，新增参数应保留旧重载；迁入 SDK 的类型必须保留 `TypeForwardedTo`。
- `Lib.Harmony` 不在插件 ALC 共享程序集清单中；需要它的插件必须随包自带。

## 数据、文件与后台任务
- `Galgame` 是逻辑游戏，`GalgameAndPath`/`EntryId` 才是稳定安装条目；启动、文件、存档、移动、删除必须显式传条目，`LocalPath`/`ExePath` 只是兼容视图。
- `GalgameSourceCollectionService` 拥有来源条目关系和移动操作；`GalgameCollectionService` 拥有逻辑游戏身份、元数据和整体生命周期。
- 移出库默认只解除关联；物理 `MoveOutAsync` 仅在 `deleteFiles=true` 时执行。`GalgameMoved` 在 `MoveAsync` 结束后统一发一次（含失败），不得从 `MoveInNoOperate`/`MoveOutNoOperate` 原语发送。
- `GalgameCollectionService` 用实例级 tombstone + 引用相等阻止已删除游戏的后台任务回写，并防止旧任务覆盖同 UUID 新游戏；不能用 UUID 相等替代实例所有权检查。
- 递归删除游戏目录使用 `FolderOperations.Delete`：它处理只读文件且不跟随符号链接目标。
- SharpCompress 写 ZIP 必须显式 `ArchiveEncoding.Default = Encoding.UTF8`；进度用同步 `IProgress`，因为 `BytesTransferred` 每条目归零且 `System.Progress` 会乱序。
- SharpCompress 按路径打开必须 `LeaveStreamOpen=false`，否则自持 FileStream 会锁定压缩包。
- `AddBgTask` 返回的 Task 只表示任务结束，不表示成功；需要成功结果时读任务状态或 `IsFaulted`。
- `BgTaskBase.RunInternal` 必须声明 `async` 并 await 内部工作，前置异常才能进入 `Task`；诊断/日志路径单独 try/catch，避免把成功任务变成失败。
- 进程路径使用 `QueryFullProcessImageName`，不要用 `Process.MainModule`，后者在 32/64 位交叉时失败。
- 角色图片文件名必须包含 `game.Uuid + character.Name + Large/Preview`，否则跨游戏同名角色图片会互相覆盖。
- `BackgroundStretchMode` 的数值是持久化契约：`UniformToFill=0`、`Fill=1`、`Uniform=2`、`None=3`，不得重排。

## UI 控件不变量
- `ScrollViewer` 内不虚拟化的小 Wrap 列表使用 `ItemsControl + WrapPanel`，不要用 `ItemsRepeater + WrapLayout`；后者滚出屏幕后更新会重叠。
- 把模板从 `ItemsRepeater` 改为 `ItemsControl` 时必须删除模板根的 `DataContext="{x:Bind}"`，否则会递归设置 DataContext 并栈溢出。

## 注释纪律（Comment Discipline）
- 代码优先自解释；禁止复述代码 “what” 的注释。
- 禁止“曾经漏了/原来实现……”的日记体、过期注释和被注释掉的死代码。
- 仅在平台、线程、裁剪、持久化、二进制兼容等非显而易见不变量处保留 1–2 行 “why” 注释。

## 验收与交接
- 完成前检查 `git diff --check`、`git diff`、`git status --short`，确认 diff 不越过批准范围。
- 只有用户明确要求才提交；只有用户明确要求才推送。一个独立任务使用一个语义化 commit。
- 汇报中区分 passed、failed、skipped、blocked、not run；贴出可复现命令和关键证据，不把既有失败伪装成通过。
