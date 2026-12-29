# Agent Quota

**[Download Agent Quota v1.1.0 for Windows (.zip)](https://github.com/freedomsman/agent-quota/releases/download/v1.1.0/AgentQuota-v1.1.0-Windows.zip)** · [Release notes](https://github.com/freedomsman/agent-quota/releases/tag/v1.1.0)

Agent Quota is a Windows desktop dashboard for Codex and Google Antigravity subscription limits. It shows remaining quotas, reset countdowns, and a calendar of weekly resets. Open it from the system tray or pin the desktop window to the taskbar.

## Screenshots

Both screenshots show sample quota data.

### Windows tray window

![Agent Quota tray window showing two quota rings and reset countdowns](screenshot-tray.png)

### Local web dashboard

![Agent Quota web dashboard showing both providers, the reset calendar, and upcoming resets](screenshot-dashboard.png)

## Getting started

1. On Windows, install [Node.js 22 or a newer LTS version](https://nodejs.org/en/download). The desktop window requires .NET Framework 4.8 and has been tested on Windows 11.
2. Set up the CLI for each service you want to track:
   - **Codex:** Sign in to your ChatGPT account with `codex login`. Agent Quota can also locate an installed Codex desktop package on Windows. See the [Codex CLI documentation](https://learn.chatgpt.com/docs/cli).
   - **Antigravity:** Install Antigravity CLI 1.5.22 or later and run `agy login` with your Google account. Run `agy usage --json` to check whether your account reports quota. See the [Windows installation guide](https://antigravity.google/docs/getting-started/?tab=cli) and the [quota command documentation](https://antigravity.google/docs/cli/commands/usage/).
3. Extract the entire Windows ZIP and double-click `AgentQuotaTray.exe`. To use the browser dashboard on its own, run `Start.cmd`.

English is the default. Select **中文** in the desktop window or **简体中文** from the browser dashboard's **Language** menu. Both views share the setting, which is saved locally.

Drag the title bar to move the desktop window, or drag any edge or corner to resize it. The quota rings and their labels scale together, and the window remembers its size and position. On Windows 11, the frame uses system-composited rounded corners. Right-click the taskbar icon to pin the app. Closing the window returns it to the tray. Select **Open dashboard** to see the full reset calendar.

## Local data and configuration

The local service listens on the loopback interface. Its default address is `http://127.0.0.1:47865`. It queries the active user’s quota using Codex App Server’s `account/rateLimits/read` method and Antigravity’s `agy usage --json` command. Sign-in is managed by each CLI, and the data available depends on the account and the service response.

For a custom CLI installation, set `AGENT_QUOTA_CODEX` or `AGENT_QUOTA_AGY` to the executable’s absolute path before launching the app. Set `AGENT_QUOTA_PORT` to choose a preferred local port.

## Building from source

In the source checkout, run `BuildTray.cmd` on a Windows machine with the .NET Framework 4.8 compiler. This creates `AgentQuotaTray.exe` in the project root. The browser dashboard uses Node.js built-in modules and requires no npm installation.

- `tray/` contains the desktop window, tray menu, and icon.
- `server.mjs` and `providers.mjs` implement the local service and provider queries.
- `index.html`, `style.css`, and `dashboard.js` implement the browser dashboard.

## License

Agent Quota is available under the [MIT License](LICENSE).
