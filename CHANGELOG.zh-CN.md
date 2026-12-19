# 变更记录（RitschyMirrorZHCN）

## 1.3.2 — RitschyMirrorZHCN 中文离线分支

- **更名与安装包。** 对外产品名、exe、安装目录、快捷方式、注册表自启动值、托盘/窗口标题统一为 `RitschyMirrorZHCN`；新增 Inno Setup 中文离线安装向导 `RitschyMirrorZHCN-Setup-1.3.2.exe`，按用户安装且保留已有配置。
- **移除独占全屏 `exclusive`。** 删除设置中的“独占全屏”选项、`MirrorEngine` 独占全屏切换/回退/退出分支以及 Renderer 的 `TrySetExclusiveFullscreen` / `ExitFullscreen` 调用；旧配置 `exclusive` 自动迁移为 `fullscreen_block`。剩余三种输出模式：`windowed`、`borderless`、`fullscreen_block`。

- **修复启动时 `PSCursor` 着色器编译失败（error X3501）。** Vortice 3.6.2 的字符串重载用 ANSI 字节数分配源码、却用 UTF-16 字符数作为传给 `D3DCompile` 的长度；中文代码页下注释中的多字节符号使实际字节数大于字符数，源码尾部被截断。改为 UTF-8 字节数组重载后，三个着色器入口均正确编译。
- **修复异常后的 `E_INVALIDARG` 级联。** 首次失败时已创建的 `DuplicationCapture` 未被释放，重试创建新复制会话时失败。现在 `RunSession` 用 `try/finally` 释放完整渲染链，`Renderer` 和 `WindowCapture` 的构造函数失败时也会清理半成品资源。
- **保留原版核心镜像功能。** 颜色数学、色调映射、布局/裁剪、HDR/SDR 自动检测、8/10 位输出、窗口/无边框/全屏锁鼠标三种输出、整屏/窗口采集、鼠标锁定、睡眠阻止、热重载与自动恢复逻辑保留（网络功能与独占全屏按下述要求移除）。
- **全面简体中文化。** 设置窗口、托盘菜单和气泡、警告对话框、运行日志、错误提示均为中文；镜像配置值保持英文原样。
- **新增“隐藏任务栏图标”（默认开启）。** 镜像窗口使用 `WS_EX_TOOLWINDOW` + 隐藏属主，窗口及镜像画面保持可见、任务栏不再出现 RitschyMirror 按钮；设置窗口同步隐藏并禁用最小化，托盘入口保留。设置窗口与 `hide_taskbar_icon` 配置均可切换，关闭后恢复旧行为。
- **离线加固：移除所有联网功能。** 删除 `UpdateCheck.cs`、`ControlAgent.cs`、`web/dock.html`、设置窗口“检查更新”按钮与 Agent 绑定/端口/启用选项；不访问 GitHub API、不启动 HttpListener、不监听 8788、不提供远程 API 或 OBS Dock，安装脚本也不添加防火墙/URL-ACL 规则。旧 `agent_*` 配置被忽略，旧 `app_settings.json` 兼容。
- **单实例启动加固。** 离线版使用独立命名空间，`WaitOne(0)` 可接管异常退出遗留的互斥锁，避免残留锁导致启动即退出。
- **新增验证。** 着色器三入口编译探针、71 个设置控件的排版审计、真实双屏镜像抓帧、任务栏隐藏/恢复对比、零 TCP/UDP 端点实测、单实例/异常退出恢复，以及故障注入回归证明 9 次尝试都不再出现桌面复制 `E_INVALIDARG`。

## 1.3.2 — 原版更新（保留）

- 修复 SDR 来源二次伽马导致画面过暗；色调映射范围按真实来源推导；运行中重新检测 HDR 开关。

## 1.3.1 — 原版更新（保留）

- 修复窗口过程委托被 GC 回收造成的罕见硬崩溃。

## 1.3.0 — 原版更新（保留）

- 新增单窗口 / 全屏应用采集（Windows.Graphics.Capture）。

## 1.2.2 — 原版更新（保留）

- 桌面复制丢失后的快速恢复与完整渲染链重建。
