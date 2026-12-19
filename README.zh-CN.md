# RitschyMirrorZHCN 1.3.2 中文离线修复版

面向双机直播 / 采集卡场景的 Windows 屏幕镜像工具：把指定显示器的画面以 `fit`、`stretch`、`top_strip` 或 `crop_region` 方式送到目标显示器，支持 HDR → SDR 色调映射、单窗口采集、鼠标锁定、控制台防息屏和隐藏任务栏图标。

`RitschyMirrorZHCN` 是官方 `ritschy-mirror-1.3.2` 的中文离线分支，修复中文 Windows 启动崩溃并完成汉化。**离线加固版彻底移除了联网更新、HTTP 控制服务、OBS 浏览器 Dock 和远程 API；应用运行时不发起网络连接，也不监听任何网络端口。**

## 中文版免责声明

> 下载、安装、使用或分发本分支前请阅读以下声明。本声明不改变原项目的 MIT 许可证；如本声明与 [LICENSE](LICENSE) 许可证原文有冲突，以许可证原文为准。

1. **由 DeepSeek 协助修复与重打包。** 本中文离线分支 `RitschyMirrorZHCN` 的故障修复、简体中文化、功能裁剪、重新编译及安装包重打包由 **DeepSeek（AI）** 协助完成。本分支是独立修改版，不是原作者 RitschyRigz 的官方版本，也未获得原作者的认可、授权或担保；DeepSeek 仅为辅助工具，不对软件的使用结果承担任何担保或法律责任。
2. **已移除全部联网功能。** 本软件为完全离线构建，已删除更新检查、GitHub API 访问、HTTP 控制服务、OBS/浏览器 Dock、远程 API 及相关配置项；应用不主动发起网络连接、不监听任何网络端口、不自动下载或上传任何数据。因此它不能自动更新，也无法使用远程控制或 OBS Dock；同时已移除独占全屏模式。若你自行修改源码、恢复网络功能或使用第三方修改版，相关风险由修改者、分发者或使用者自行承担。
3. **原作者与 MIT 许可证。** 原项目 RitschyMirror 由 **RitschyRigz** 创建，原作者 GitHub 仓库：<https://github.com/RitschyRigz/ritschy-mirror>；原项目采用 MIT License，原始版权声明与 [LICENSE](LICENSE) 文件均完整保留。本分支同样沿用 MIT 许可证，不改变原许可证赋予的任何权利或义务。
4. **开源软件“按现状”免责声明。** 本软件及源码按 **“现状（AS IS）”** 提供，不附带任何明示或暗示的担保，包括但不限于适销性、特定用途适用性、不侵犯第三方权利、无错误、不中断或能满足特定需求的担保。你是否下载、安装、使用或分发本软件由你自行决定并自行承担风险。在适用法律允许的最大范围内，原作者、分支维护者、贡献者及 DeepSeek 均不对因使用或无法使用本软件而产生的任何直接、间接、附带、特殊、惩罚性或后果性损失（包括但不限于显示设备、采集卡、电脑系统、数据、账号、直播、业务或收益损失）承担赔偿责任。完整的许可与责任限制以仓库的 [LICENSE](LICENSE)（MIT License）原文为准。

## 下载与安装

请在[本仓库的 Releases（发行版）](https://github.com/XReakzXiao/ritschy-mirror/releases/latest)下载成品；源码仓库本身不存放大体积 exe。自动生成的 “Source code (zip/tar.gz)” 只是源码，不含成品。

为了减小下载体积，Release 附件使用 **7-Zip 的 `.7z` 高压缩格式**。Windows 资源管理器不能直接打开 `.7z`，请先安装免费的 [7-Zip](https://www.7-zip.org/)（或使用 WinRAR、Bandizip 等能解压 7z 的软件）。

| Release 附件 | 大小 | 压缩包 SHA-256 | 解压后怎么用 |
|---|---:|---|---|
| `RitschyMirrorZHCN-Setup-1.3.2.7z` | 38,061,960 字节（约 36.3 MiB） | `a6c6f30e900dde85581c539b6b7886677039b8e1b1c02e1a6c07d047b7842737` | 用 7-Zip 解压得到 `RitschyMirrorZHCN-Setup-1.3.2.exe`（中文安装包），双击它按当前用户安装，保留已有配置。 |
| `RitschyMirrorZHCN-1.3.2-portable.7z` | 35,830,872 字节（约 34.2 MiB） | `9bd49a15ebaeb4b415363f0df240d4a10e9ccf64cfe10ce5b244c2e5892471cb` | 用 7-Zip 解压到普通文件夹，运行其中的 `RitschyMirrorZHCN.exe`，无需安装。 |

以上 SHA-256 是 Release 中 `.7z` 压缩包的校验值，不是解压后 exe 的哈希。首次安装建议退出旧版 RitschyMirror 后再运行解压出的 Setup；启动后默认藏在系统托盘，右键托盘图标即可开始/停止镜像或打开中文设置。

## 本次修复

### 1. 启动时 `PSCursor` 着色器编译失败

原日志：

```text
FEHLER (Render-Session): System.Exception: PSCursor-Compile: error X3501: 'PSCursor': entrypoint not found
```

`Shaders.Hlsl` 里明明有 `PSCursor`。根因是 Vortice 3.6.2 的 `Compiler.Compile(string, …)` 重载：它用 `StringToHGlobalAnsi` 按系统 ANSI 代码页分配源缓冲，却把 .NET 的 **UTF-16 字符数** 当作 ANSI **字节数** 传给 `D3DCompile`。在中文 Windows（ACP=936）下，着色器源码注释里的 `→`、`─`、`—`、`·` 会占两个 ANSI 字节，整个源码由 4547 个字符变成 4633 个字节；传给编译器的长度少了 86 字节，末尾的 `PSCursor` 入口恰好被截掉。`VSMain`、`PSMain` 位于截断点之前，所以只有光标着色器报 X3501。

修复方式：`Renderer.CompileShader` 改为先把 HLSL 编成 UTF-8 `byte[]`，调用 Vortice 的字节跨度重载，传递真实字节数。着色器算法、入口名、像素格式、HDR 数学均未改动。

### 2. 后续重试全部 `E_INVALIDARG`，镜像窗口出现后崩溃 / 停止

原日志的第二次及以后尝试：

```text
SharpGen.Runtime.SharpGenException: HRESULT: [0x80070057] E_INVALIDARG
   at Vortice.DXGI.IDXGIOutput5.DuplicateOutput1(...)
   at RitschyMirror.DuplicationCapture..ctor(...)
```

根因是异常路径没有释放资源：`RunSession` 先创建 `DuplicationCapture`，再创建 `Renderer`；Renderer 在编译 `PSCursor` 时抛异常，`capture` 从未 `Dispose`。该对象仍占住桌面的复制会话，监督循环随后重建整套渲染链时，新的 `DuplicateOutput1` 就返回 `E_INVALIDARG`。于是一次着色器编译错误被放大成 8 次连续失败，窗口闪现或只剩托盘。

修复方式：

- `MirrorEngine.RunSession` 用 `try/finally` 保证 `capture`、`renderer`、`window`、`context`、`device`、DXGI outputs/adapters/factory 按正确顺序释放，任一步初始化失败都不会遗留桌面复制对象。
- `Renderer` 构造函数失败时释放已经创建的 swap chain、RTV、shader、sampler、blend、constant buffer。
- `WindowCapture` 构造函数失败时停止已启动的 WGC session / frame pool，并释放 WinRT 设备包装；避免窗口采集模式出现同类资源泄漏。
- 重试逻辑、退避时间、健康会话阈值、完整重建恢复功能保持原样，仍会在真正需要时自动恢复。

### 3. 简体中文汉化

- 设置窗口全部字段、下拉选项、说明、按钮与消息框。
- 托盘菜单、状态文字、气泡提示。
- 运行日志、错误 / 恢复 / 睡眠阻止提示。
- 下拉选项显示中文，同时**写回配置的仍是原来的 `monitor`、`window`、`fit`、`top_strip`、`fullscreen_block` 等英文标识**，不会破坏已有 `mirror_config.json`、`app_settings.json` 或外部脚本。

### 4. 隐藏任务栏图标（默认开启）

- 镜像窗口仍然正常创建并显示完整画面，但不再占用任务栏按钮：窗口使用 `WS_EX_TOOLWINDOW` 并挂在隐藏的属主窗口上，同时也不会出现在 Alt+Tab 任务切换列表中。Windows 的这条规则正是游戏“有窗口、任务栏无图标”效果的常用实现方式。
- 设置窗口同样不占任务栏，并禁用最小化，避免隐藏后找不回来；托盘图标始终保留，可继续开始/停止镜像、打开设置、打开日志或退出。
- 配置键 `hide_taskbar_icon`，默认 `true`。旧配置里没有这个键时也按 `true` 处理，不需要手工改 JSON。
- 设置窗口有“隐藏任务栏图标（托盘仍可使用）”选项。镜像窗口在点击“重启（结构设置）”或下一次开始镜像后应用；设置窗口自身在关闭并重新打开后应用。取消勾选即可恢复旧版“任务栏有程序图标”的行为。
- 如设置窗口曾被最小化或在后台，双击/右键托盘图标选择“设置…”会恢复并激活它。

### 5. 完全离线的功能裁剪

- **删除更新检查。** `UpdateCheck.cs` 与设置窗口“检查更新”按钮、启动时后台检查、更新气泡均移除；应用不会访问 GitHub API，也不会自动打开浏览器。
- **删除所有网络服务。** `ControlAgent.cs`、`web/dock.html` 及其嵌入资源已移除；不再启动 `HttpListener`，不监听 8788 端口，不再提供 `/health`、`/status`、`/config`、`/start`、`/stop`、`/restart`、`/displays`、`/windows`，也没有 OBS Dock 页面或跨机远程控制。
- **安装脚本不碰网络。** `install.ps1` 不再申请 URL-ACL 或添加 Windows 防火墙规则；设置窗口中的 Agent 地址/端口/启用选项全部移除。
- **旧配置兼容。** 旧 `app_settings.json` 中遗留的 `agent_bind`、`agent_port`、`agent_enabled` 会被忽略，绝不会据此开启服务；`mirror_config.json` 的原有镜像配置继续有效。
- **单实例更稳。** 离线版使用独立单实例命名空间，并能接管前一次异常退出遗留的锁；不会因为旧版残留进程而启动即退出。
- **实测零端点。** 使用 `agent_enabled=true` 的旧配置启动最终自包含包后，进程仍正常完成双屏镜像；该进程的 TCP 端点=0、UDP 端点=0，8788 未监听，日志无任何 HTTP/更新/监听记录。

## 保留的功能与兼容性

- 原有镜像配置键与默认值保持兼容；新增 `hide_taskbar_icon` 布尔配置，缺失时默认 `true`。旧的网络控制配置不再使用。
- 两种采集模式（整屏 Desktop Duplication / 单窗口 WGC）不变。
- 四种布局、**三种输出模式**（窗口 `windowed`、无边框全屏 `borderless`、全屏并锁定鼠标 `fullscreen_block`）、8/10 位输出、HDR 检测、色调映射算子、裁剪、鼠标锁定、防止睡眠、开机启动、托盘控制全部保留。
- 版本号仍为 `1.3.2`，原地覆盖安装 / 启动时不需要改动旧配置。

> 这是有意裁剪：更新检查、HTTP 远程控制、OBS Dock 属于联网功能，在离线版中不可用；其余镜像能力不依赖网络。

> **独占全屏 `exclusive` 已移除。** 该模式在本分支实机测试中存在显示异常，且已确定不再保留；界面和后台分支均已删除，不再调用 DXGI Exclusive-Fullscreen API。旧配置若仍写着 `output_mode: "exclusive"`，读取时会自动迁移为 `fullscreen_block`（无边框全屏 + 鼠标锁定），不会崩溃或回退到错误窗口。

## 构建

要求 .NET 9 SDK。仓库根目录的 `global.json` 固定使用 9.0.x，避免较新 SDK 的编译器管道差异。

```powershell
dotnet restore MirrorTool.csproj
dotnet publish -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish
```

测试脚本：

```powershell
# 异常路径回归：在创建 DuplicationCapture 后强制抛错，验证再次尝试不会出现 E_INVALIDARG 级联
powershell -ExecutionPolicy Bypass -File tests\fault_injection_check.ps1
```

上面脚本会构建一个临时故障注入版本，默认配置下自动运行，只读取日志并清理临时目录，不触碰正式安装目录。

### 生成安装包

需要 .NET 9 SDK 与 Inno Setup 7（或 6）。脚本会自动寻找 `C:\Program Files\Inno Setup 7\ISCC.exe`，发布自包含 `RitschyMirrorZHCN.exe` 并生成中文安装向导：

```powershell
powershell -ExecutionPolicy Bypass -File installer\build_installer.ps1
```

输出：`installer\out\RitschyMirrorZHCN-Setup-1.3.2.exe`。安装程序按当前用户安装到 `%LOCALAPPDATA%\Programs\RitschyMirrorZHCN`，不覆盖已有 `mirror_config.json`，并包含离线说明、MIT 许可证与中文界面。

## 从原版迁移

- 退出正在运行的旧版 RitschyMirror / 旧构建（含托盘图标）。
- 运行 `RitschyMirrorZHCN-Setup-1.3.2.exe`，安装到新的 `%LOCALAPPDATA%\Programs\RitschyMirrorZHCN`；若手动迁移，可把原 `mirror_config.json` 复制到新目录，旧 `agent_*` 配置会被忽略。
- 启动 `RitschyMirrorZHCN`，在设置里点击“开始 / 停止”即可测试双屏镜像。
- 原版英文说明保留在仓库的 [README.upstream.md](README.upstream.md)，仅供追溯上游功能；本分支的当前功能、离线裁剪和三种输出模式以上面的中文说明为准。

## 许可

原项目 MIT License © RitschyRigz；`RitschyMirrorZHCN` 中文离线分支保留原许可、版权声明与作者署名。
