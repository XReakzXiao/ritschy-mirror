# 变更记录（RitschyMirrorZHCN）

## 1.3.3 — 性能优化、白闪修复与版本号升级

- **产品/文件版本统一为 1.3.3**：程序集、设置标题、安装器 `MyAppVersion`、Setup 文件名、默认附件名全部为 `1.3.3`；仍基于上游 1.3.2 代码，AppId 不变，覆盖安装保留配置。
- **撤回导致白闪的零拷贝与快速着色试验**：1.3.3 初版直接持有/采样 Desktop Duplication 源纹理，在真实游戏场景切换时出现屏幕发白闪烁、采集超时增多、平均帧率降至14.9 FPS。现已恢复“CopyResource 到自有FP16纹理→立即ReleaseFrame”的安全采集，撤回 `PSFastSdr` 和恒等分支改写，恢复原始完整着色器；白闪根因路径不再使用。
- **保留的新默认性能档**：`render_scale=75`、`max_fps=60`、`priority_mode=high`。High为进程High、渲染线程TimeCritical、GPU优先级7、GPU调度High并请求关闭EcoQoS；AboveNormal/Normal仍可选，停止恢复旧状态，进程不使用Realtime。若高优先级压低游戏帧率可改回“较高/正常”。
- **固定节拍输出与平滑优先遥测**：改为非阻塞取帧；有安全快照后即使来源暂时没有新帧也按60Hz节拍渲染，重复上一张直到新帧到达，避免稀疏/不规则来源直接造成输出停顿。遥测每5秒统计输出FPS、新画面/重复帧、≥48FPS时间占比、>33.3ms卡顿次数/分钟。1.3.3初版真实日志已证明原卡顿主要在取帧超时，而不是GPU渲染耗时。
- **FurMark Vulkan满载自适应40档**：新增 `adaptive_pacing`（默认true）。默认60目标下持续检测Present平滑耗时，超过约5.5ms连续8个采样压力计数即自动降到40FPS，本次会话锁存、重启恢复；手动≤40目标不再降。取消强制MaximumFrameLatency=1，改用DXGI默认队列。满载`nvidia-smi`99–100%的1920×1080 FurMark VK基准实测：60档输出约45–54FPS但抖动、Present约11–17ms；自动40档后稳定约38.6–39.4FPS、新画面约34–38帧/秒、Present多数0.2–5ms，目标≥30FPS达成。轻载仍保持60档约59FPS和自身GPU约0.6–0.7%。
- **非阻塞Present（DeltaForce实机Present阻塞1–3秒后新增）**：`nonblocking_present` 默认true，用DXGI_PRESENT_DO_NOT_WAIT；WasStillDrawing时跳过本次呈现、下节拍重试同一Backbuffer，不新绘/不复制、不计输出。日志统计跳过次数。轻载仍58.8–59FPS跳过0；饱和FurMark EWMA5.8ms自动40档后四窗口39.5/39.5/39.6/39.6FPS、Present均5–6.4ms最大13ms、跳过0。实际《三角洲行动》尚待用户用新版记录器复测。
- **GPU RealTime开关+独立看门狗（已验证发行版默认开启）**：`gpu_realtime_experiment` 仅High档可选；只提GPU调度类，不设CPU Realtime。外部看门狗心跳3s超时降GPU High、再1.5s无心跳只结束镜像；内部750ms停顿或20次跳过也自动降High。轻载/FurMark回归通过，FurMark满载保持60档约59FPS、Present0.1ms级；优先级抢占不是GPU配额；真实《三角洲行动》21:27实测平均58.97FPS、Present约0.1ms、仅1次>33.3ms停顿，发行版默认开启并保留关闭开关。
- **发行版设置/权限更新**：设置窗口现在是事务式草稿，所有设置（含CPU/GPU优先级、RealTime实验、自动40、非阻塞Present、启动选项等）不再实时热重载。底部按钮/关闭窗口时保存并询问是否立即重启整个软件；是则用重启助手等待旧进程与Mutex退出后启动新exe；否保存到下次启动、本次旧运行不变。`app.manifest`改用requireAdministrator：便携单文件exe双击即UAC请求管理员；自包含exe嵌入验证，Setup亦要求管理员。
- **回归保留**：中文免责声明、离线裁剪、隐藏任务栏、移除独占全屏和三输出模式、异常清理、休眠阻止、布局/裁剪/鼠标/HDR功能不变；最终测试与哈希以修复说明为准，不再把高负载合成压力当作真实游戏帧率证明。

## 1.3.2 — RitschyMirrorZHCN 中文离线分支

- **性能优化：CPU/GPU 竞争下降低镜像卡顿。** 新增性能设置：`render_scale` 默认 85%、`max_fps` 默认 60（高精度可等待定时器，实测 58.8/29.7 FPS）、`priority_mode` 默认 `above_normal`（Above Normal 进程 + Highest 渲染线程 + GPU 线程优先级 4 + GPU 调度 AboveNormal；`high` 为 High/7/High，绝不使用 Realtime）；全屏覆盖时跳过重复整屏 Clear。实测动画源下原 100% 不限帧 140.8 FPS，新默认降低约 58% 渲染帧数；50% + 30 FPS 实测 29.7 FPS。
- **更名与安装包。** 对外产品名、exe、安装目录、快捷方式、注册表自启动值、托盘/窗口标题统一为 `RitschyMirrorZHCN`；新增 Inno Setup 中文离线安装向导 `RitschyMirrorZHCN-Setup-1.3.2.exe`，按用户安装且保留已有配置。
- **移除独占全屏 `exclusive`。** 删除设置中的“独占全屏”选项、`MirrorEngine` 独占全屏切换/回退/退出分支以及 Renderer 的 `TrySetExclusiveFullscreen` / `ExitFullscreen` 调用；旧配置 `exclusive` 自动迁移为 `fullscreen_block`。剩余三种输出模式：`windowed`、`borderless`、`fullscreen_block`。

- **修复启动时 `PSCursor` 着色器编译失败（error X3501）。** Vortice 3.6.2 的字符串重载用 ANSI 字节数分配源码、却用 UTF-16 字符数作为传给 `D3DCompile` 的长度；中文代码页下注释中的多字节符号使实际字节数大于字符数，源码尾部被截断。改为 UTF-8 字节数组重载后，三个着色器入口均正确编译。
- **修复异常后的 `E_INVALIDARG` 级联。** 首次失败时已创建的 `DuplicationCapture` 未被释放，重试创建新复制会话时失败。现在 `RunSession` 用 `try/finally` 释放完整渲染链，`Renderer` 和 `WindowCapture` 的构造函数失败时也会清理半成品资源。
- **保留原版核心镜像功能。** 颜色数学、色调映射、布局/裁剪、HDR/SDR 自动检测、8/10 位输出、窗口/无边框/全屏锁鼠标三种输出、整屏/窗口采集、鼠标锁定、睡眠阻止、热重载与自动恢复逻辑保留（网络功能与独占全屏按下述要求移除）。
- **全面简体中文化。** 设置窗口、托盘菜单和气泡、警告对话框、运行日志、错误提示均为中文；镜像配置值保持英文原样。
- **新增“隐藏任务栏图标”（默认开启）。** 镜像窗口使用 `WS_EX_TOOLWINDOW` + 隐藏属主，窗口及镜像画面保持可见、任务栏不再出现 RitschyMirror 按钮；设置窗口同步隐藏并禁用最小化，托盘入口保留。设置窗口与 `hide_taskbar_icon` 配置均可切换，关闭后恢复旧行为。
- **离线加固：移除所有联网功能。** 删除 `UpdateCheck.cs`、`ControlAgent.cs`、`web/dock.html`、设置窗口“检查更新”按钮与 Agent 绑定/端口/启用选项；不访问 GitHub API、不启动 HttpListener、不监听 8788、不提供远程 API 或 OBS Dock，安装脚本也不添加防火墙/URL-ACL 规则。旧 `agent_*` 配置被忽略，旧 `app_settings.json` 兼容。
- **单实例启动加固。** 离线版使用独立命名空间，`WaitOne(0)` 可接管异常退出遗留的互斥锁，避免残留锁导致启动即退出。
- **新增验证。** 着色器三入口编译探针、81 个设置控件的排版审计、真实双屏镜像抓帧、性能档位/帧率实测、任务栏隐藏/恢复对比、零 TCP/UDP 端点实测、单实例/异常退出恢复，以及故障注入回归证明 9 次尝试都不再出现桌面复制 `E_INVALIDARG`。

## 1.3.2 — 原版更新（保留）

- 修复 SDR 来源二次伽马导致画面过暗；色调映射范围按真实来源推导；运行中重新检测 HDR 开关。

## 1.3.1 — 原版更新（保留）

- 修复窗口过程委托被 GC 回收造成的罕见硬崩溃。

## 1.3.0 — 原版更新（保留）

- 新增单窗口 / 全屏应用采集（Windows.Graphics.Capture）。

## 1.2.2 — 原版更新（保留）

- 桌面复制丢失后的快速恢复与完整渲染链重建。
