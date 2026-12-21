# RitschyMirrorZHCN 1.3.4 中文离线修复版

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

| Release 附件 | 解压后怎么用 |
|---|---|
| `RitschyMirrorZHCN-Setup-1.3.4.7z` | 用 7-Zip 解压得到 `RitschyMirrorZHCN-Setup-1.3.4.exe`（中文安装包）；双击安装包即自动请求管理员权限（UAC），同意后安装，保留已有配置。 |
| `RitschyMirrorZHCN-1.3.4-portable.7z` | 用 7-Zip 解压到普通文件夹，双击其中的 `RitschyMirrorZHCN.exe`（无需安装，但会弹 UAC，须同意以管理员运行）。 |

附件的大小和 SHA-256 摘要可在 GitHub Release 页面核对；便携包内的 `SHA256SUMS.txt` 可校验解压后的各个文件。首次安装建议退出旧版 RitschyMirror 后再运行解压出的 Setup；启动后默认藏在系统托盘，右键托盘图标即可开始/停止镜像或打开中文设置。安装目录沿用 `%LOCALAPPDATA%\Programs\RitschyMirrorZHCN`，从 1.3.3 覆盖升级不会丢失配置。

## 1.3.4 本次修复

### 1. 开机登录自启动：改用任务计划并可靠开始镜像

1.3.3 的应用要求管理员权限，但登录启动仍只依赖 HKCU 的 Run 项；登录阶段无法静默提权，镜像因此不能正常开始。1.3.4 **不再用注册表 Run 或启动文件夹做自启动**，而是由安装包/设置界面注册 Windows 任务计划：

- 任务名 `RitschyMirrorZHCN`，位于任务计划程序根目录；仅当前用户登录时触发，**登录触发器不设置延迟**，主体为 `InteractiveToken`、`RunLevel=HighestAvailable`，即在该用户的桌面交互会话里以管理员令牌立即启动程序本体、不弹 UAC，能够访问显卡/DXGI。启动动作仍为 `--autostart`：此模式先创建托盘并保持镜像关闭，由应用内等待 3 秒后再走手动开始路径。
- **不再一启动就弹 `0xe0434352`：** 任务计划环境可能拒绝 `Application.EnableVisualStyles()` 在用户 `Temp` 写激活上下文清单（`UnauthorizedAccessException`）。该视觉样式调用是可选步骤，现已单独捕获此异常：正常手动启动仍使用视觉样式；登录启动被拒绝时跳过样式，继续进入托盘并自动开始镜像。它不影响 DirectX 采集、渲染或性能设置。
- 任务动作：`RitschyMirrorZHCN.exe --autostart`。可在“任务计划程序 → 任务计划程序库”看到它；在软件设置里取消“登录 Windows 时自动启动本应用”会删除该任务。
- 设置修改和安装器都调用同一套任务计划逻辑：安装时勾选“附加任务 → 登录时自动启动”则创建/刷新任务，取消勾选则移除任务；卸载时先移除任务。旧版 1.3.3 的 Run 值只会在新任务注册成功后删除（迁移）；关闭或卸载时也会清理。程序不再向注册表 Run 写入任何值。**升级时会同时清理旧版无参数重复任务 `RitschyMirrorZHCN-AutoStart`**：它与 `--autostart` 官方任务同时在登录时启动，会以第二实例身份触发原单实例逻辑，让第一个实例弹出设置窗口；清理后系统里只保留一个官方登录任务。
- 自动开始镜像仍由设置里的“应用启动时自动开始镜像”控制（`app_settings.json`：`autostart_mirror: true`）。没有勾选它时，登录任务只启动托盘并写入日志，不自动渲染。
- **登录就绪等待/重试**：`--autostart` 进程先等待 `explorer.exe` 的任务栏窗口 `Shell_TrayWnd` 就绪，再预检显示器及来源/目标配置；未就绪时每 2 秒重试，最长等待 180 秒。渲染线程若因驱动/采集尚未就绪提前退出，且不是用户手动停止，会重新预检并启动；连续稳定运行 8 秒后视为成功。用户在托盘或设置中手动开始/停止会取消登录自启动的后续重试。日志在程序目录 `mirror.log`，以“登录自启动：”开头可筛选。

### 2. 登录自启动与手动启动使用同一条完整全屏渲染路径

- **按“开机 → 软件启动、镜像关闭 → 等待 3 秒 → 先重启软件一次 → 新实例等待 3 秒 → 模拟手动开启镜像”执行。** 登录任务无延迟启动第一个实例；`--autostart` 进程此时只驻留托盘，渲染引擎保持关闭。应用内定时 3 秒且桌面/显示器/配置预检通过后，调用软件原有的 `RestartApplication` 重启助手，由助手等待旧实例完全退出并用额外内部参数 `--autostart --autostart-after-restart` 启动第二个实例。第二个实例同样保持镜像关闭、等待 3 秒，随后调用托盘“开始镜像”菜单项的 `PerformClick()`，执行与用户手动点击完全相同的 `ToggleMirror()` 处理程序（预检 → `MirrorEngine.Start()` → `RefreshUi()`）。重启标记只由本次自动重启传入，第二个实例不会再次重启，设置页普通“重启软件”不带标记仍按原逻辑。没有登录专用的窗口边界、渲染路径或鼠标锁算法。应用还会在任务启动时刷新旧版 1.3.4 任务定义（写临时 XML 到自身程序目录并立即删除），使旧任务触发延迟迁移为无延迟。
- `borderless` / `fullscreen_block` 按目标显示器整块屏幕创建置顶无边框镜像窗口（例如目标副屏 1920×1080 时窗口为 `(-1920,0) 1920×1080`，输出 1920×1080），覆盖目标副屏的原生任务栏；画面里只保留被镜像的源屏内容，不再出现“原生副屏任务栏 + 镜像画面任务栏”两条任务栏。`windowed` 仍为原来的 1280×720 窗口模式。
- 登录启动只改变自动触发时机；开启镜像后与手动开启软件走同一条 UI 处理链和完整全屏渲染路径；采集、着色、HDR、布局、鼠标锁定、性能档位均沿用原有逻辑。
- **静默启动：** 正常登录只由唯一的官方任务以 `--autostart` 拉起，应用进入托盘并自动开始镜像，不打开设置窗口。旧版无参数任务 `RitschyMirrorZHCN-AutoStart` 会被迁移清理（见上一节），避免它作为第二实例触发“打开设置”通知。不修改设置页面原有的文本与提示。

### 3. 安装结束时启动软件：不再产生权限报错，且在安装包彻底退出后启动

- 旧安装器 `[Run] postinstall` 默认以 `runasoriginaluser`（受限令牌）启动，但应用清单要求管理员，导致“安装结束后启动软件”报权限错误；手动双击快捷方式会经过 UAC，所以正常。旧方式还会在安装向导尚未结束时拉起软件。
- 1.3.4 的安装器本身以管理员令牌运行；结束页的启动项改为 `runascurrentuser` 并调用应用 EXE 的隐藏助手模式：`RitschyMirrorZHCN.exe --launch-after-install <Setup进程号>`。助手不创建窗口，只等待该安装包进程**完全退出**，再留 600 毫秒系统收尾时间，随后用继承的管理员令牌启动主程序（不再二次请求 UAC，也不继承受限令牌）。安装过程中不会弹出软件界面。
- 不勾选结束页的启动选项则不会启动；静默安装 `/VERYSILENT` 仍不会自动启动。助手等待/启动/错误信息记录在程序目录 `installer_launch.log`；如果安装包等待 5 分钟仍未退出，助手放弃启动并记录，不会在安装过程中抢先弹出软件。

### 4. 安装包 EXE 双击自动提权管理员

- 安装脚本从 `PrivilegesRequired=lowest` 改为 `PrivilegesRequired=admin`；另外 Inno Setup 7 默认外层 EXE 的资源清单仍是 `asInvoker`，不会出现小盾。因此构建脚本在编译后调用 `installer\Enable-AdminManifest.ps1`，把 Setup EXE 的 `RT_MANIFEST` 中 `requestedExecutionLevel` 等长替换为 `requireAdministrator`。现在 `RitschyMirrorZHCN-Setup-1.3.4.exe` 在资源管理器有 UAC 盾牌，双击即由 Windows 自动提权；主程序 `RitschyMirrorZHCN.exe` 的清单也仍为 `requireAdministrator`。
- 安装目录保持 `%LOCALAPPDATA%\Programs\RitschyMirrorZHCN` 不变，以沿用同一 `AppId`、同一路径覆盖 1.3.3、保留用户配置；安装器、应用的版本资源均为 `1.3.4` / `1.3.4.0`。

## 既有修复与功能（1.3.4 保留）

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
- 设置窗口有“隐藏任务栏图标（托盘仍可使用）”选项。镜像窗口在保存设置并按提示重启软件、或下一次开始镜像后应用；设置窗口自身在关闭并重新打开后应用。取消勾选即可恢复旧版“任务栏有程序图标”的行为。
- 如设置窗口曾被最小化或在后台，双击/右键托盘图标选择“设置…”会恢复并激活它。

### 5. 完全离线的功能裁剪

- **删除更新检查。** `UpdateCheck.cs` 与设置窗口“检查更新”按钮、启动时后台检查、更新气泡均移除；应用不会访问 GitHub API，也不会自动打开浏览器。
- **删除所有网络服务。** `ControlAgent.cs`、`web/dock.html` 及其嵌入资源已移除；不再启动 `HttpListener`，不监听 8788 端口，不再提供 `/health`、`/status`、`/config`、`/start`、`/stop`、`/restart`、`/displays`、`/windows`，也没有 OBS Dock 页面或跨机远程控制。
- **安装脚本不碰网络。** `install.ps1` 不再申请 URL-ACL 或添加 Windows 防火墙规则；设置窗口中的 Agent 地址/端口/启用选项全部移除。
- **旧配置兼容。** 旧 `app_settings.json` 中遗留的 `agent_bind`、`agent_port`、`agent_enabled` 会被忽略，绝不会据此开启服务；`mirror_config.json` 的原有镜像配置继续有效。
- **单实例更稳。** 离线版使用独立单实例命名空间，并能接管前一次异常退出遗留的锁；不会因为旧版残留进程而启动即退出。
- **实测零端点。** 使用 `agent_enabled=true` 的旧配置启动最终自包含包后，进程仍正常完成双屏镜像；该进程的 TCP 端点=0、UDP 端点=0，8788 未监听，日志无任何 HTTP/更新/监听记录。

### 6. 性能优化（1.3.3 起保留安全路径、白闪修复版，1.3.4 沿用）

1.3.3 最初试验过“直接采样 Desktop Duplication 源纹理（零拷贝）”和“精简 SDR 着色器”。在真实游戏场景中，零拷贝持有 DXGI 纹理的方式引发了**场景切换时屏幕发白闪烁及大量 AcquireNextFrame 超时**（实测平均帧率反而降到14.9 FPS）。该试验已完整撤回，最终1.3.3使用经过验证的安全路径：

- **采集恢复为独立快照拷贝**：`AcquireNextFrame → CopyResource 到自己的 FP16 纹理 → 立即 ReleaseFrame`，后续渲染只读自有纹理，不再直接持有/采样系统源纹理。这是避免白闪、撕裂与采集超时的关键修复。WGC同样恢复自有拷贝。
- **着色器恢复完整标准路径**：撤回 `PSFastSdr` 与恒等分支改写，恢复原始 `PSMain` 的曝光、色调映射、饱和度、对比度、Gamma 与 LinearToSrgb 运算，避免任何画面颜色/场景切换异常。HDR/SDR行为与已验证1.3.2一致。
- **保留并默认更积极的性能档**：`render_scale=75`（1080p输出渲染1440×810再缩放）、`max_fps=60`、`priority_mode=high`。High档为进程 High、渲染线程 TimeCritical、DXGI GPU线程优先级7、Windows GPU调度High，并在系统支持时请求关闭EcoQoS；`above_normal`为AboveNormal/Highest/GPU4/AboveNormal，`normal`恢复普通。默认档不把CPU进程设为Realtime；GPU RealTime由下方独立开关控制（本已验证发行版默认开启，仅GPU）。如果游戏帧率被压低，可改回“较高/正常”并关闭GPU RealTime开关，保存后需重启整个软件。
- **固定节拍输出（帧生成平滑的关键）**：每轮用 `AcquireNextFrame(0)` 非阻塞取最新源帧；一旦已有第一张安全快照，即使游戏/DWM这一刻没有新帧，仍按目标节拍（默认60 Hz）输出——有新帧就更新快照，没有就重复上一张。这样不再让来源的稀疏/不规则帧直接变成输出画面的停顿，输出帧间隔保持规律；帧重复只会让画面暂时“保持”，不会发白或读半帧。默认只重复显示，不做网络或写盘，来源恢复后自动更新。来源长期无更新时显示会停在同一张，这是忠实镜像而非丢帧卡死；延迟为一个输出周期（约17ms），远小于2s约束。
- **FurMark Vulkan 等满载竞争下的自动40 FPS平滑档**：默认目标仍是60 FPS（轻载实测约59 FPS、自身GPU占用约0.6–0.7%）。镜像持续统计 Present 的指数平滑耗时；若默认60档连续多帧超过约5.5ms（实测FurMark VK启动后约1秒内触发，当时EWMA约12.7ms），会自动把本次渲染会话的输出目标降到 **40 FPS**，日志写明“自动把输出目标从60降到40 FPS以保持平滑”。DXGI默认呈现队列（不再强制压到1帧）配合高精度定时器，在 `nvidia-smi` 确认 FurMark VK 的GPU利用率持续99–100%时，40档实测输出窗口约38.6–39.4FPS、新画面约34–38帧/秒，均高于30FPS目标；稳定40档的窗口平均Present多数为约0.25–5.1ms，单窗口最高11.7ms，显著低于60档约11–17ms；4个稳定窗口中2个0卡顿、2个各1次。该降档按会话锁存，**重启镜像/重新开始镜像后恢复配置的60 FPS**；不想自动降档可取消勾选 `adaptive_pacing` 或把最大帧率直接设为40/30。手动40/30等≤40的目标不会再次自动降档，手动45/60/90/120在持续压力下会回退到40。
- **非阻塞 Present（针对《三角洲行动》实测 Present 阻塞1–3秒）**：新增 `nonblocking_present` 默认 `true`。`Renderer.Present` 使用 `IDXGISwapChain.Present(SyncInterval, DXGI_PRESENT_DO_NOT_WAIT)`；如果返回 `DXGI_ERROR_WAS_STILL_DRAWING`，不等待、不重绘、不覆盖上一个待呈现的 Backbuffer，只在下一定时节拍再次 Present 同一帧。等待期间不会 Card-copy/Render 新帧，也不会把暂未被接收的 Present 算成输出帧；日志新增“非阻塞Present暂未接收而跳过N次”。它不能单独解决真实游戏的驱动等待；21:19实测RealTime未启用时仍阻塞到1000ms级。需配合GPU RealTime实验。
- **GPU调度RealTime（1.3.3已验证发行版默认开启；不设CPU Realtime）**：`gpu_realtime_experiment` 本发行版默认 `true`，仅 `priority_mode=high` 生效，需在设置勾选“实验：GPU调度RealTime（仅GPU；独立看门狗，异常自动回退）”并重启整个软件后生效。它只把本进程的 D3DKMT GPU调度类由High升为Realtime；CPU进程仍High、渲染线程仍沿用原先TimeCritical(15)，**不会把进程或任何线程设为CPU Realtime**。同exe启动隐藏的独立看门狗子进程（BelowNormal、只等待事件不参与渲染）；心跳来自渲染循环。超时3000ms→外部把本进程GPU类降回High；再1500ms无心跳→只结束挂起的镜像进程释放其GPU工作，绝不结束游戏/FurMark/系统。内部对RealTime实验中单次输出停顿>750ms或单窗口Present跳过≥20次也会立即降回High，镜像继续运行且本会话不再启用。会话结束Dispose恢复原GPU类，进程被强制结束时OS释放其设置。实测轻载58.7FPS、看门狗正常stop；模拟挂起3.7s见外部降回High NTSTATUS0、恢复心跳后父进程继续；挂起5.4s见看门狗只终止测试镜像且子进程退出；模拟1.3s停顿见内部降High。短时FurMark VK满载GPU约96–97%、功耗约199W时保持目标60，四个完整窗口约58.8–59.0FPS、Present平均0.11–0.12ms、最大1.4ms，无降档/无跳过/仅首窗口1次卡顿；但这是优先级抢占不是硬预留0–20%，21:27真实《三角洲行动》实测48窗平均58.97FPS、Present窗口均0.11–0.17ms、≥30时间平均约100%、仅1次>33.3ms停顿且无回退。仍应保留开关以便个别游戏掉帧时关闭。
- **低延迟与CPU减负**：不再强制 `IDXGIDevice1.SetMaximumFrameLatency(1)`，使用DXGI默认呈现队列以允许GPU竞争时平滑排队（延迟余量远小于你允许的2秒）；高精度可等待定时器保证30/40/45/60 FPS节拍；全屏覆盖时跳过重复Clear。WGC轮询不再占用整个CPU核。
- **为“平滑优先”定义的可量化遥测**：每5秒日志记录输出帧数/FPS、新画面帧/重复帧数、**≥48FPS时间占比**（目标≥95%）、**相邻输出间隔>33.3ms的卡顿次数及折算每分钟次数**（目标<1/分钟）、最大间隔、平均获取/渲染提交/Present耗时。会话结束再输出整段汇总。若仍不达标，请把日志发给维护者；日志只在内存计数，不联网。
- **设置事务化：全部改动都要重启整个软件**：设置窗口编辑的是草稿，不再每改一个控件就写入并热重载镜像。点击底部按钮或关闭窗口时若有改动，先保存配置，再弹出“需要重启软件 / 是否立即重启？”；选“是”由独立重启助手等待旧进程完全退出后重新启动同一exe；选“否”则保存给下次启动，**当前运行旧设置不变，本次不应用**。`MirrorEngine`的运行中配置热重载已禁用。CPU/GPU优先级下拉、RealTime实验、自适应、非阻塞Present、最大帧率、分辨率、图像参数、启动选项全部遵守同一规则；“重启软件（应用设置）”也弹确认。
- **管理员启动**：`app.manifest` 的 `requestedExecutionLevel=requireAdministrator` 编译进自包含exe；双击便携exe会弹UAC，同意后即以管理员令牌运行。安装版Setup本身也由Inno要求管理员。内部重启/看门狗助手继承已提升的令牌，不再重复弹UAC。
- **可调参数**：`render_scale` 100/85/75/50（整数25–100）；`max_fps` 跟随VSync/120/90/60/45/30（0或15–240）；`priority_mode` normal/above_normal/high；实验 `gpu_realtime_experiment`。所有修改保存后重启整个软件生效。旧配置缺键采用新默认75/60/high；已保存自定义值沿用。

## 保留的功能与兼容性

- 原有镜像配置键保持兼容；`hide_taskbar_icon` 默认 `true`。性能键 `render_scale`、`max_fps`、`priority_mode` 缺失时，1.3.4（沿用 1.3.3 默认）分别为 **75 / 60 / high**；如果你已在旧版保存过自己的性能值，则继续沿用，不会被升级覆盖。
- 两种采集模式（整屏 Desktop Duplication / 单窗口 WGC）不变。
- 四种布局、**三种输出模式**（窗口 `windowed`、无边框全屏 `borderless`、全屏并锁定鼠标 `fullscreen_block`）、8/10 位输出、HDR 检测、色调映射算子、裁剪、鼠标锁定、防止睡眠、开机启动、托盘控制全部保留。
- 本分支版本号为 **1.3.4**（基于上游 1.3.2 源码继续修复）；安装器沿用同一 AppId 覆盖升级，保留配置。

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

输出：`installer\out\RitschyMirrorZHCN-Setup-1.3.4.exe`。脚本编译完成后会运行 `installer\Enable-AdminManifest.ps1`，给 Setup EXE 写入 `requireAdministrator` 清单（省去该步会得到没有小盾的 `asInvoker` 外壳）。安装程序双击即由 Windows 提权，安装目录仍为 `%LOCALAPPDATA%\Programs\RitschyMirrorZHCN`，不覆盖已有 `mirror_config.json`，并包含离线说明、MIT 许可证与中文界面。登录自启动通过任务计划程序而非注册表 Run 注册；结束页启动在安装包退出后由已提权的主程序完成。

编译和运行要求：Windows 10 2004+ x64；构建需要 .NET 9 SDK 与 Inno Setup 7。可执行文件清单要求管理员，因此从非管理员终端直接启动自包含 EXE 会触发 UAC 或返回 740；自动化验证可在测试副本中临时改用 `asInvoker` 清单运行核心逻辑，但发行包必须保留 `requireAdministrator`。

## 从原版迁移

- 退出正在运行的旧版 RitschyMirror / 旧构建（含托盘图标）。
- 运行 `RitschyMirrorZHCN-Setup-1.3.4.exe`，同意管理员 UAC，覆盖安装到 `%LOCALAPPDATA%\Programs\RitschyMirrorZHCN`；已有的 `mirror_config.json` 与 `app_settings.json` 会保留。若从 1.3.3 升级且旧版使用过登录自启动，新安装器或应用启动时会在任务计划注册成功后删除旧 Run 值；旧 `agent_*` 配置会被忽略。
- 启动 `RitschyMirrorZHCN`，在设置里点击“开始 / 停止”即可测试双屏镜像。
- 原版英文说明保留在仓库的 [README.upstream.md](README.upstream.md)，仅供追溯上游功能；本分支的当前功能、离线裁剪和三种输出模式以上面的中文说明为准。

## 许可

原项目 MIT License © RitschyRigz；`RitschyMirrorZHCN` 中文离线分支保留原许可、版权声明与作者署名。
