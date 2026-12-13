[English](README.md) | [简体中文](README.zh-CN.md)

# Status Bar Theme

一个基于 **WinUI 3 / Fluent Design** 的**独立** Windows 任务栏主题工具：不需要安装或运行 TranslucentTB，自身包含多配置档、任务栏着色、动态模式、Windows 系统外观以及按时间/日出日落自动切换。

> Windows 11 22H2+ 的任务栏是 XAML 任务栏，微软没有公开的换色 API。Status Bar Theme 自己管理任务栏窗口，在 XAML 任务栏上通过 XAML Diagnostics 注入 TAP 组件，在经典任务栏上回退到 `SetWindowCompositionAttribute`。它不依赖 TranslucentTB 进程，也不读取它的运行时配置；配置档格式保持兼容，因此现有 TranslucentTB 配置可以导入。

## 技术栈

- **UI**：C# / .NET 10、WinUI 3、Windows App SDK 2.x、Fluent Design
- **系统集成**：Win32 P/Invoke、COM Interop、WinRT（`Windows.Devices.Geolocation`）
- **任务栏引擎**：XAML Diagnostics TAP 注入（`native\ExplorerTAP.dll`）与 `SetWindowCompositionAttribute` 回退
- **托盘**：`H.NotifyIcon.WinUI`
- **配置**：`System.Text.Json`，兼容 TranslucentTB `settings.json`
- **主题**：Mica / Acrylic 系统背景，浅色/深色自动跟随 Windows
- **部署**：unpackaged、x64、Windows App SDK self-contained

## 项目来源与致谢

本项目脱胎于下面两个开源项目，并在它们的基础上重新实现：

- **[Auto Dark Mode for Windows](https://github.com/AutoDarkMode/Windows-Auto-Night-Mode)**  
  参考了自动切换、日出日落/时间计划、Windows 系统外观切换等产品思路。

- **[TranslucentTB](https://github.com/TranslucentTB/TranslucentTB)**  
  任务栏引擎、XAML Diagnostics TAP 注入方案和 `native\ExplorerTAP.dll` 来自该项目；配置档格式也保持与 TranslucentTB `settings.json` 兼容。该 DLL 使用 GPLv3，详见 `native\NOTICE.md`。

本项目使用 **OpenCode + DeepSeek** 进行开发与辅助开发。

## 多语言

当前支持**中文 / English** 双语界面：

- 默认跟随 Windows 显示语言；系统语言不是中文时回退到英文
- 在「设置 → 界面语言」中可以切换「跟随系统 / 中文 / English」
- 切换即时生效，不需要重启应用
- 配置档名称、JSON 字段属于用户内容，不会被自动翻译

实现方式：`LocalizationService` 使用运行时翻译表 + 视觉树本地化；XAML 中的静态文案、代码里的状态/错误/对话框文案和托盘菜单都接入同一套翻译。

## 界面结构

主窗口顶部有三个主标签页：

- **配置**：配置档列表 + 配置档编辑；编辑区内部再分「外观」和「JSON」，外观页同时包含 Windows 系统外观和 Windows 鼠标指针
- **计划**：自动切换、日出日落和定位
- **设置**：界面语言、开机自启、启动时应用、全局快捷键和切换通知

顶部右侧有配置档目录、数据目录和退出按钮；底部是全局状态栏：任务栏引擎状态、重新连接和恢复系统默认。

## 功能

- **中英双语**：界面、状态消息、错误提示和托盘菜单支持中文 / English；默认跟随 Windows 显示语言。
- **多配置档**：每份配置档是一个完整的任务栏配置 JSON，保存在 `%APPDATA%\StatusBarTheme\profiles`。
- **直接应用**：切换配置档后由本应用自己的任务栏引擎立即生效，不经过 TranslucentTB。
- **任务栏外观**：
  - 普通 / 不透明 / 透明 / 模糊 / 亚克力
  - 颜色 `#RRGGBBAA`、不透明度、模糊半径
  - 任务栏分隔线
  - Windows 10 桌面预览按钮（经典任务栏）
- **动态模式**：
  - 桌面
  - 有可见窗口
  - 窗口最大化
  - 开始菜单打开
  - 电池/节电模式
  - 搜索、任务视图字段保留在配置中，当前 demo 暂未接入（界面中已标注）。
- **Windows 系统外观**（可选，按配置档切换）：
  - 应用深色/浅色模式
  - 系统/任务栏深色/浅色模式
  - 系统主题色（自定义或跟随任务栏颜色）
  - 主题色着色（ColorPrevalence）
  - 自动关闭 Windows 的「从背景自动选取主题色」，避免主题色被壁纸覆盖
  - 部分效果需要重启 Explorer 才能完全生效，界面提供一键重启按钮
  - 「恢复系统默认」会恢复第一次运行前捕获的原始系统外观
- **Windows 鼠标指针**（可选，按配置档切换）：
  - 切换当前用户已安装的任意鼠标指针方案（包括 Windows 默认）
  - 指针大小 1–15（32–256 px）
  - 通过 `HKCU\Control Panel\Cursors` 立即生效，不需要管理员权限
  - 「恢复系统默认」也会恢复第一次修改前捕获的鼠标指针设置
- **开机自动启动**：
  - 登录 Windows 后自动启动并最小化到托盘
  - 启动参数为 `--startup`
  - 再次启动应用会直接唤出已运行的窗口，而不是报“已在运行”
- **按计划自动切换**：
  - **固定时间**：例如每天 07:00 切到白天配置档，19:00 切到夜间配置档
  - **日出日落**：根据经纬度和系统时区，用 NOAA 算法计算当地日出/日落
  - 支持日出/日落偏移分钟（例如日落前 30 分钟切换）
  - 支持 Windows 系统定位一键填入经纬度，也可以手动输入
  - 主界面显示当前时段、日出日落、下次切换时间
  - 手动切换配置档后，计划会在下一个切换点自动接管
- **窗口规则**：按窗口类名、窗口标题、进程名覆盖外观，支持 `inactive` 状态。
- **可视编辑 + JSON 全量编辑**。
- **托盘与快捷键**：
  - 托盘菜单切换配置档、启停计划、启停开机自启
  - `Ctrl+Alt+1…9` 应用第 N 个配置档
  - `Ctrl+Alt+Shift+R` 循环下一个
- **安全退出**：退出应用时恢复系统默认任务栏；TAP 组件会在进程死亡后恢复默认外观。
- 单实例运行、浅色/深色跟随 Windows、配置档导入/复制/删除。
- **切换通知开关**：窗口右下角可关闭/开启每次切换配置档时的右下角通知；手动、快捷键、托盘和计划切换都受此开关控制。

## 运行要求

- Windows 10 1809 / Windows 11（x64）
- .NET 10 Desktop Runtime（运行）或 .NET 10 SDK（构建）
- 发布目录已包含 Windows App SDK 运行时（`WindowsAppSDKSelfContained`），不需要额外安装 Windows App Runtime
- 不需要安装 TranslucentTB
- 日出日落/系统定位需要 Windows 定位服务可用；不授权定位时仍可手动输入经纬度

## 构建与运行

如果 PowerShell 阻止运行本地脚本，先为当前终端放行：

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
```

然后：

```powershell
# Debug 构建并运行
.\scripts\run.ps1

# Release 构建
.\scripts\build.ps1 -Configuration Release
.\src\StatusBarTheme\bin\Release\net10.0-windows10.0.19041.0\win-x64\StatusBarTheme.exe

# 发布（框架依赖 .NET 10 + 自包含 Windows App SDK，输出到 publish\）
.\scripts\publish.ps1
```

也可以直接使用 `dotnet`：

```powershell
dotnet build .\src\StatusBarTheme\StatusBarTheme.csproj -c Release
dotnet publish .\src\StatusBarTheme\StatusBarTheme.csproj -c Release -r win-x64 --self-contained false -o .\publish
```

> 当前目录下已经生成了 `publish\StatusBarTheme.exe`，可以直接运行。
>
> 项目目标为 x64：`native\ExplorerTAP.dll` 是 x64 原生的，应用也必须以 x64 运行。
>
> 如果本机没有全局 .NET 10 SDK，项目内的 `.dotnet\` 可以直接使用；脚本会优先选择它。
>
> WinUI 3 的 `dotnet publish` 在部分 Windows App SDK 版本会漏掉应用的 `.pri`。本项目保留 `EnableMsixTooling=true`，确保发布目录包含 `StatusBarTheme.pri`，否则发布版会在启动时 XAML 解析失败。
>
> 当前发布目录约 160 MB，因为 Windows App SDK 是自包含的。如果目标机器已经安装 Windows App Runtime，可以把 csproj 里的 `WindowsAppSDKSelfContained` 改为 `false` 来显著减小体积。

如果 `dotnet` 不在 PATH 中，可设置 `DOTNET_EXE` 指向 `dotnet.exe`，或者把 SDK 放到项目根目录的 `.dotnet\`：

```powershell
$env:DOTNET_EXE='C:\path\to\dotnet.exe'
.\scripts\build.ps1 -Configuration Release -Publish
```

### 安装器

生成单文件、当前用户安装的安装程序：

```powershell
# 需要 Inno Setup 6.3+（winget install JRSoftware.InnoSetup）
.\scripts\installer.ps1

# 复用已有的 artifacts\app 发布输出
.\scripts\installer.ps1 -SkipPublish
```

输出：

```text
dist\StatusBarTheme-Setup-<version>-x64.exe
dist\StatusBarTheme-Setup-<version>-x64.exe.sha256
```

- 先发布 **.NET 自包含** 的 x64 版本，目标电脑不需要安装 .NET 10 Desktop Runtime。
- 安装到 `%LOCALAPPDATA%\Programs\StatusBarTheme`，不需要管理员权限，不会弹 UAC。
- 仅支持 x64；ARM64 Windows 会被拒绝，因为 `native\ExplorerTAP.dll` 必须与 Explorer 的架构一致。
- 安装时通过卸载注册表项检测旧版本：先关闭正在运行的应用，再静默卸载旧版，然后安装新版。`%APPDATA%\StatusBarTheme`（配置档、设置、备份）**不会被删除**。
- 升级使用同一个安装包，不包含应用内自动更新；卸载时同样保留用户数据。
- 安装包未签名，Windows SmartScreen 可能会提示。
- 安装器简体中文翻译位于 `installer\languages\ChineseSimplified.isl`。

### 首次使用

1. **退出 TranslucentTB**（如果正在运行）。两个程序都会修改任务栏背景，同时运行会互相争抢；应用启动时也会检测并提示。
2. 启动 `StatusBarTheme.exe`；
3. 应用会在后台连接任务栏引擎，右上角显示 `已连接 · XAML / TAP`；
4. 左侧选择配置档，双击或点击「应用」；
5. 如果连接失败，点击底部「重新连接」；必要时重启 Explorer 后再试。

## 开机自动启动

在「设置」页勾选「登录 Windows 后自动启动（最小化到托盘）」，或右键托盘图标选择「开机自动启动」。

实现方式：

- 写入 HKCU `Software\Microsoft\Windows\CurrentVersion\Run`
- 值名为 `StatusBarTheme`，命令为 `"<exe路径>" --startup`
- 使用 `--startup` 启动时窗口不会弹出，只显示托盘图标
- 应用会检测可执行文件路径变化并自动更新注册表
- 再次手动启动应用会唤出已运行实例的主窗口

## 按计划自动切换

在「计划」页配置：

### 固定时间

- 选择「固定时间」
- 设置白天开始时间和夜间开始时间（`HH:mm`）
- 支持跨午夜，例如白天 22:00、夜间 06:00

### 日出日落

- 选择「日出日落（本地白天黑夜）」
- 点击「使用系统定位」自动填入经纬度，或手动输入
- 可设置日出/日落偏移分钟
- 使用 NOAA 太阳位置算法，根据系统时区和经纬度计算
- 极昼/极夜或定位无效时自动回退到固定时间

### 配置档选择

- 白天配置档：例如 `Catppuccin Latte`
- 夜间配置档：例如 `Catppuccin Macchiato`
- 下次切换时间和当前时段会显示在「计划」页底部
- 手动切换配置档后，计划不会立刻抢回，而是在下一个切换点接管

### 定位说明

「使用系统定位」使用 `Windows.Devices.Geolocation`，首次使用可能触发 Windows 定位权限提示。未授权或定位失败时，请手动输入经纬度。经纬度应填写你所在位置；应用使用系统本地时区。

## 数据目录

```text
%APPDATA%\StatusBarTheme\
├─ profiles\                 配置档（每份一个 JSON）
├─ appsettings.json          当前配置档、计划、开机自启等设置
├─ system-original.json      第一次运行前的 Windows 系统外观备份
├─ cursor-original.json      第一次修改前的鼠标指针备份
└─ statusbar-theme.log       运行日志（连接、应用、计划、恢复等）
```

项目自带的示例配置档位于仓库 `profiles\`，首次构建时复制到输出目录，首次运行时作为种子配置复制到用户数据目录。

## 配置档格式

配置档与 TranslucentTB 的 `settings.json` 格式兼容，因此现有 TranslucentTB 配置可以直接导入；本应用不添加私有字段（`system_appearance` 和 `cursor_appearance` 是扩展段）。

```json
{
  "$schema": "https://TranslucentTB.github.io/settings.schema.json",
  "desktop_appearance": {
    "accent": "acrylic",
    "color": "#24273AFF",
    "show_peek": false,
    "show_line": true,
    "blur_radius": 9.0
  },
  "visible_window_appearance": { "...": "..." },
  "maximized_window_appearance": { "...": "..." },
  "start_opened_appearance": { "...": "..." },
  "battery_saver_appearance": { "...": "..." },
  "system_appearance": {
    "enabled": true,
    "apps_theme": "dark",
    "system_theme": "dark",
    "accent_color": "#8AADF4",
    "color_prevalence": true
  },
  "cursor_appearance": {
    "enabled": true,
    "scheme": "Catppuccin-Mocha-Dark-Cursors",
    "size": 3
  }
}
```

`system_appearance` 字段说明：

| 字段 | 值 | 说明 |
| --- | --- | --- |
| `enabled` | `true` / `false` | 是否让该配置档修改 Windows 系统外观 |
| `apps_theme` | `dark` / `light` / `unchanged` | 应用深色/浅色模式 |
| `system_theme` | `dark` / `light` / `unchanged` | 系统/任务栏深色/浅色模式 |
| `accent_color` | `#RRGGBB` / `taskbar` / `unchanged` | 系统主题色；`taskbar` 表示跟随当前配置档的任务栏颜色 |
| `color_prevalence` | `true` / `false` / `null` | 是否在任务栏/开始菜单显示主题色；`null` 表示不修改 |

设置自定义主题色时，本应用会同时关闭 Windows 的「从背景自动选取主题色」（`AutoColorization=0`），并按 RGBA 顺序写入 `AccentPalette`，避免颜色被自动取色或 BGR 字节序覆盖。系统主题色/明暗切换使用非阻塞广播，配置档切换通常可以立即返回。

`cursor_appearance` 字段说明：

| 字段 | 值 | 说明 |
| --- | --- | --- |
| `enabled` | `true` / `false` | 是否让该配置档修改 Windows 鼠标指针 |
| `scheme` | 方案名称 / `system` / `""` | 已安装的指针方案；`system` 表示 Windows 默认；空字符串表示不修改方案 |
| `size` | `0`–`15` | 指针大小滑块：`0` 表示不修改，`1`–`15` 对应 32–256 px |

方案列表读取自 `HKCU\Control Panel\Cursors\Schemes`，只反映当前用户已安装的指针方案。如果配置档引用的方案在本机不存在，应用会保留当前指针而不是报错。大小调整使用与 Windows 设置相同的即时生效路径；在缺少该路径的旧系统上，新大小会在注销后生效。

## 实现架构

```
StatusBarTheme.exe (C# / WinUI 3, x64)
├─ MainWindow                 Fluent UI、配置档管理、计划、自启
├─ Styles/FluentTheme.xaml    Fluent 资源、状态色、通用样式
├─ TaskbarEngine              独立 DispatcherQueue 线程，负责注入和 COM 调用
│  ├─ XAML 任务栏             ExplorerTAP.dll → ITaskbarAppearanceService
│  └─ 经典任务栏              SetWindowCompositionAttribute
├─ TaskbarStateEvaluator      动态模式状态机
├─ ScheduleEvaluator          固定时间 / 日出日落状态机
├─ SolarCalculator            NOAA 日出日落算法
├─ SystemAppearanceService    Windows 明暗/主题色注册表
├─ CursorAppearanceService    Windows 鼠标指针方案和大小
├─ AutostartService           HKCU Run 开机自启
├─ TaskbarNative              Win32 / COM / 窗口枚举
├─ TrayIconService            H.NotifyIcon.WinUI 托盘与菜单
├─ HotkeyService              RegisterHotKey + 窗口子类化
└─ native\ExplorerTAP.dll     XAML Diagnostics TAP 组件
```

### WinUI 3 / Fluent 说明

- 主窗口使用 `MicaBackdrop`，Windows 10 回退到 `DesktopAcrylicBackdrop`。
- 浅色/深色跟随 Windows 系统设置；系统主题切换时，WinUI `ThemeResource` 会自动刷新。
- 顶部“配置 / 计划”和内部“外观 / JSON”使用 Fluent `TabView`。
- 配置档列表、编辑区、计划页使用 Fluent 卡片、输入框、开关和系统强调色。
- 托盘图标由 `H.NotifyIcon.WinUI` 提供；菜单使用 `MenuFlyout` + `ICommand`。
- 窗口关闭/最小化到托盘、单实例、全局快捷键和任务栏 TAP 注入保持原有行为。

### Windows 11 XAML 任务栏

Windows 11 22H2 之后，任务栏背景是一个 XAML 元素，旧的 `SetWindowCompositionAttribute` 不再影响它。Status Bar Theme 的处理方式：

1. 检测 Explorer 是否加载了 `Taskbar.dll`、任务栏是否包含 XAML island；
2. 把 `native\ExplorerTAP.dll` 复制到 `%TEMP%\StatusBarTheme`；
3. 通过 `InjectExplorerTAP` 注入 Explorer，初始化 XAML Diagnostics；
4. 通过 COM `ITaskbarAppearanceService` 替换任务栏背景 Brush、分隔线可见性；
5. 调用 `RestoreAllTaskbarsToDefaultWhenProcessDies`，保证本应用崩溃后任务栏能恢复。

### 经典 / 混合任务栏

如果没有检测到 XAML 任务栏，或 TAP 注入失败，会回退到 `SetWindowCompositionAttribute`（Windows 10 和经典任务栏），并同时处理 `WorkerW` 分隔线和 Aero Peek 按钮。

## 原生组件与许可证

`native\ExplorerTAP.dll` 来自开源项目 **TranslucentTB** 2026.4（GPLv3），用于在 Windows 11 XAML 任务栏中通过 XAML Diagnostics 替换背景 Brush。详细说明见 `native\NOTICE.md`。

本应用没有使用 TranslucentTB.exe、它的托盘进程、它的 `settings.json` 或它的配置切换逻辑。由于该 DLL 是 GPLv3，本项目整体按 GPLv3 发布，见根目录 `LICENSE.md`。

如果希望完全不用 TranslucentTB 的代码，下一步需要用自己的 C++/WinRT 工程重建这个 TAP 组件（或 fork 一份）；本项目的 `native` 目录是唯一需要替换的部分。

## 已知限制

- 当前 demo **未实现**搜索打开、任务视图两个动态模式；配置字段会保留，UI 中已标注。
- 动态模式目前是**全局状态**，所有显示器使用同一套外观；多显示器独立规则尚未实现。
- 窗口规则支持类名、标题、进程名和 `inactive`，但匹配优先级和 z-order 细节比 TranslucentTB 简化。
- 鼠标指针方案名称是本机相关的：配置档换到另一台电脑后仍会保留方案名，如果该方案未安装，应用会保持当前指针不变。
- Windows Insider 预览版可能改变任务栏 XAML 结构，导致 TAP 注入失败；此时请重启 Explorer 再点「重新连接」，或等待原生组件更新。
- 以管理员权限运行可能导致 XAML Diagnostics 连接失败；本应用默认 `asInvoker`，建议按普通权限运行。
- 任务栏隐藏/自动隐藏、全屏应用等系统状态会影响实际可见效果；引擎日志会记录连接和应用结果。
- **系统外观是持久的用户设置**：退出应用只恢复任务栏默认外观，不会自动回滚 Windows 明暗/主题色；需要回滚时点击「恢复系统默认」，它会使用 `system-original.json` 中的首次运行备份。
- Windows 11 的系统主题色涉及 `AccentPalette` 等注册表值，部分应用/任务栏可能仍需要重启 Explorer 或重新登录才能完全刷新；界面提供了「重启 Explorer」按钮。
- 日出日落使用系统本地时区；如果经纬度与系统时区不在同一地区，计算结果会偏差。请填写本地经纬度。
- 界面支持中文 / English；配置档名称、示例配置档文件名和 JSON 字段属于用户内容，会保持原文，不会被自动翻译。
- 当前为 **WinUI 3 unpackaged** 应用，没有 MSIX 包标识；开机自启仍使用 HKCU Run，配置目录仍是 `%APPDATA%\StatusBarTheme`。
- 浅色/深色跟随 Windows 系统设置，不再提供应用内强制主题切换；需要切换时请使用「Windows 系统外观」配置档或系统设置。
- 托盘图标由 `H.NotifyIcon.WinUI` 提供；如果 Windows 将它收进隐藏图标区，请在任务栏设置中把它设为常显。
- 旧的 WPF 版本保留在 `legacy/StatusBarTheme.Wpf` 作为参考，不参与构建；后续只需要维护 `src/StatusBarTheme` 的 WinUI 版本。

## 已验证

本次 WinUI 3 迁移后已验证：

- Windows 11 build 26300，`net10.0-windows10.0.19041.0` / WinUI 3 构建、启动成功
- 任务栏类型识别为 `XAML / TAP`，`TAP service connected successfully`
- 应用亚克力配置：`#24273ACC` / `#EFF1F5CD` 通过 TAP 生效
- 浅色/深色跟随系统：应用 `Catppuccin Latte` 后系统切到 Light，WinUI 界面同步变浅；恢复 `Catppuccin Macchiato` 后回到 Dark
- Mica / Acrylic 系统背景、Fluent 卡片、TabView、系统强调色正常显示
- 系统标题栏连同最小化/最大化/关闭按钮随浅色/深色同步，不再出现亮色标题栏配深色内容
- exe、标题栏、应用头和托盘使用新的圆形 Fluent 图标；月亮为矢量圆弧路径，无锯齿
- 125% DPI 下窗口尺寸与布局正常，DPI 变化时会重新计算窗口尺寸
- 单实例：再次启动会唤出已运行窗口
- 关闭窗口/最小化到托盘：窗口隐藏，托盘图标保留；再次启动可恢复窗口
- 全局快捷键：`Ctrl+Alt+1` 成功切换配置档
- 配置档列表、外观编辑、JSON 编辑、计划页、ContentDialog、ColorPicker 可正常打开
- 中英切换：设置页切换 English / 中文即时生效；配置、计划、设置三页、状态栏、对话框和托盘菜单同步切换
- 默认语言跟随系统；非中文系统回退英文
- 开机自启：HKCU Run 写入当前 exe 的 `--startup` 参数
- 日出日落算法：Wuhan / Beijing / London / New York / Sydney 计算结果与当地日期匹配（沿用原引擎逻辑）
- Release 构建、发布输出可独立启动；配置档 CRUD 逻辑沿用原引擎
- 安装器：静默升级测试（0.0.1 → 0.0.2）能检测并卸载旧版本，保留 `%APPDATA%\StatusBarTheme`，卸载干净

## 项目结构

```
StatusBarTheme/
├─ README.md / README.zh-CN.md          英文 / 中文 README
├─ src/StatusBarTheme/
│  ├─ App.xaml(.cs)                     WinUI 应用入口、单实例
│  ├─ MainWindow.xaml(.cs)              Fluent UI、配置档、计划、自启
│  ├─ Models/
│  │  ├─ Profile.cs                     配置档文件模型
│  │  ├─ ThemeSettings.cs               外观/规则/动态模式模型
│  │  └─ AppSettings.cs                 应用设置 + 计划设置
│  ├─ Services/
│  │  ├─ TaskbarEngine.cs               任务栏引擎（DispatcherQueue + COM + TAP）
│  │  ├─ TaskbarNative.cs               Win32 / COM / 窗口枚举
│  │  ├─ TaskbarStateEvaluator.cs       动态模式状态机
│  │  ├─ ScheduleEvaluator.cs           固定时间 / 日出日落状态机
│  │  ├─ SolarCalculator.cs             NOAA 日出日落
│  │  ├─ SystemAppearanceService.cs     Windows 明暗/主题色
│  │  ├─ CursorAppearanceService.cs     Windows 鼠标指针方案和大小
│  │  ├─ AutostartService.cs            HKCU Run 开机自启
│  │  ├─ ProfileStore.cs                配置档文件管理
│  │  ├─ ProfileDocument.cs             JSON 解析/模板/动态模式操作
│  │  ├─ TrayIconService.cs             H.NotifyIcon.WinUI 托盘和菜单
│  │  ├─ HotkeyService.cs               RegisterHotKey + 窗口子类化
│  │  ├─ LocalizationService.cs         中英运行时本地化
│  │  ├─ ColorUtil.cs                   #RRGGBBAA / Windows.UI.Color 转换
│  │  └─ AppPaths.cs / Log.cs
│  ├─ Converters/                       Bool→Visibility、Hex→Brush
│  ├─ Styles/FluentTheme.xaml           Fluent 资源、状态色、通用样式
│  └─ Assets/StatusBarTheme.ico / -256.png  应用图标与界面图标
├─ design/                              Fluent 图标预览与生成脚本
├─ legacy/StatusBarTheme.Wpf/           旧 WPF 版本（参考，不构建）
├─ native/
│  ├─ ExplorerTAP.dll                   XAML 任务栏 TAP 组件
│  └─ NOTICE.md                         第三方组件说明
├─ profiles/                            示例配置档
├─ schema/settings.schema.json          配置 schema
├─ installer/
│  ├─ StatusBarTheme.iss                Inno Setup 安装器脚本
│  └─ languages/ChineseSimplified.isl   安装器简体中文翻译
├─ scripts/                             构建/运行/发布/安装器脚本
├─ artifacts/                           自包含发布暂存目录（生成）
└─ dist/                                安装包输出目录（生成）
```

## 后续方向

- 接入搜索 / 任务视图的 `ShellViewCoordinator`；
- 多显示器按任务栏分别计算外观；
- 更完整的窗口规则 z-order 和忽略窗口处理；
- 计划支持更多时段（上午/下午/工作/游戏）和节假日例外；
- 配置档命名、描述、缩略图、拖拽排序；
- 用自有 C++/WinRT TAP 组件替换 `native\ExplorerTAP.dll`；
- 更细的启动项/更新/诊断界面。
