# Agent 额度

Windows 桌面额度仪表，汇总 Codex 和 Google Antigravity 的剩余额度与重置倒计时。支持系统托盘、可拖动窗口、任务栏固定和网页版重置月历。

## 快速开始

1. 在 Windows 上安装 [Node.js 22 或更新的 LTS 版本](https://nodejs.org/en/download)。托盘窗口需要 .NET Framework 4.8，已在 Windows 11 上运行验证。
2. 安装并登录你自己的 Codex 和 Antigravity CLI。只使用其中一个时，可以先配置对应的 CLI。
   - **Codex** 使用 ChatGPT 账号登录。可运行 `codex login`。程序也会尝试查找 Windows 上现有的 Codex 桌面版。详见 [Codex CLI 文档](https://learn.chatgpt.com/docs/cli)。
   - **Antigravity** 需要 CLI 1.5.22 或更高版本。运行 `agy login` 后，可用 `agy usage --json` 检查账号是否提供额度数据。详见 [Windows 安装指南](https://antigravity.google/docs/getting-started/?tab=cli)和[额度命令](https://antigravity.google/docs/cli/commands/usage/)。
3. 解压 Windows 发布包到一个文件夹，双击 `AgentQuotaTray.exe`。网页模式可直接双击 `Start.cmd`。

窗口打开后，拖动标题栏可以移动，拖动任意边缘或角可以调整大小。右上角的「□」可最大化或还原。重新打开时会恢复上次的窗口大小和位置。

右键任务栏上的应用图标可选择「固定到任务栏」。「×」关窗后，仍可点击系统托盘的双色图标重新打开。如果图标收起了，可在任务栏右下角的「^」中找到。点「打开完整面板」进入网页版。

## 本地数据

服务只监听本机回环地址，默认使用 `127.0.0.1:47865`。程序通过 `codex app-server` 的 `account/rateLimits/read` 和 `agy usage --json` 查询当前使用者的额度。各平台的 CLI 管理各自的登录，显示的读数由账户类型和服务端返回值决定。

如果 CLI 安装在自定义位置，可为启动进程设置 `AGENT_QUOTA_CODEX` 或 `AGENT_QUOTA_AGY`，值为对应可执行文件的绝对路径。需要更改首选端口时，可设置 `AGENT_QUOTA_PORT`。

## 从源码构建

在带 .NET Framework 4.8 编译器的 Windows 电脑上运行 `BuildTray.cmd`，它会在项目根目录生成 `AgentQuotaTray.exe`。也可直接运行 `Start.cmd` 使用网页模式。Node.js 服务使用内置模块，无需执行 `npm install`。

- `tray/` 包含 Windows 托盘、桌面窗口和图标源码。
- `server.mjs` 和 `providers.mjs` 提供本地服务和额度查询。
- `index.html`、`style.css` 和 `dashboard.js` 实现网页版。
