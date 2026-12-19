# Antigravity Cannot Turn Off Inline Completions

### Inline completion says this

To disable auto complete tigravity go project settings, then click "Antigravity" in the sidebar, scroll down to the "AI Completion" section, and toggle "Enable IDE Features" to off.

Confirmed: that this does not exist in 

```
Antigravity IDE Version: 2.10.0
VSCode OSS Version: 1.107.0 (user setup)
Commit: e712547946e22d9e25f4b8d2c262da5f6862ac8b
Date: 2026-12-04T22:27:13.226Z (1 wk ago)
Electron: 39.2.3
Chromium: 142.0.7444.175
Node.js: 22.21.1
V8: 14.2.231.21-electron.0
OS: Windows_NT x64 10.0.26300
Language Server CL: 1036620296
```

Literally no window.

![alt text](no-window-for-adjusting-completions.png)

### Gemini Says

- .vscode/settings.json adding no inline completions etc. Nothing works. Restarting ide after does not fix it.


### Solution

![solution-tab-settings-bottom-right-of-antigravity](solution-tab-settings-bottom-right-of-antigravity.png)