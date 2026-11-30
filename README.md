# Gemini MCP Manager

在 Windows 上把本机变成一个可以被 Gemini 网页端调用的远程 MCP 服务，并用一个系统托盘 GUI 统一管理启动、停止、凭据和权限。

服务端执行能力来自 [server-control-mcp](https://github.com/Gengetau/server-control-mcp)（其执行核心为 [coding-tools-mcp](https://github.com/xyTom/coding-tools-mcp)），经 Tailscale Funnel 暴露为 HTTPS 端点。本仓库提供的是 **Windows 侧的管理层**：初始化脚本、进程监督、托盘 GUI、配置与凭据维护，以及对上游 cli.py 的一处补丁。

## 功能

- 一键安装：拉取上游、建 venv、打补丁、生成配置、构建 GUI
- 托盘管理：关闭窗口只隐藏，服务继续运行；托盘菜单可启停服务，退出时询问是否停服
- 状态面板：Tailscale 登录状态、Funnel 状态、服务与端口、当前 MCP URL
- 凭据管理：复制 URL/密码，重新生成密码（自动清 OAuth 状态并同步凭据文件）
- 配置管理：权限模式（safe / trusted / dangerous）、工作目录
- 日志：服务 stdout/stderr 实时显示
- 服务侧能力：18 个工具（文件读写、apply_patch、exec_command、Git 系列、view_image）

## 架构

```
Gemini 云端
   │  HTTPS + OAuth 2.1 (PKCE, DCR)
   ▼
Tailscale Funnel  https://<machine>.<tailnet>.ts.net
   │  仅转发 443 → 127.0.0.1:18767
   ▼
OAuth 网关 (server-control-mcp, 127.0.0.1:18767)
   │  内部 Bearer
   ▼
执行端 (coding-tools-mcp, 127.0.0.1:18766)
   │
   ▼
工作目录 (SCM_WORKSPACE)
```

两个监听端口都只绑定回环地址，公网入口只有 Tailscale Funnel 这一条路径。

## 前置要求

| 依赖 | 说明 |
|---|---|
| Windows 10/11 | 目标平台 |
| Tailscale | 提供固定 HTTPS 域名与 Funnel 出站 |
| Git | 拉取上游 |
| uv | 创建 Python 环境，安装：winget install --id astral-sh.uv -e |
| Python 3.11+ | 由 uv 自动下载 |
| Visual Studio（可选） | 构建 GUI 需要 Roslyn csc.exe；不构建则只能用脚本启动 |

## 安装

```powershell
git clone https://github.com/wqdongezard/gemini-mcp-manager.git D:\Code\gemini-mcp
cd D:\Code\gemini-mcp
powershell -ExecutionPolicy Bypass -File .\setup.ps1
```

脚本会：

1. 克隆上游 server-control-mcp 到 vendor/，检出固定提交 eb772fd
2. 创建 .venv 并安装依赖（coding-tools-mcp==0.3.0、PyJWT）
3. 打补丁：当权限模式为 dangerous 时追加 --dangerously-fake-readonly-annotations
4. 生成 .env（随机密码与签名密钥），把工作目录指到 workspace/
5. 构建 GeminiMCPManager.exe

## 首次配置 Tailscale Funnel

1. 安装并登录 Tailscale：winget install --id Tailscale.Tailscale -e，然后 tailscale up
2. 在 Tailscale ACL 中允许 Funnel：

```json
"nodeAttrs": [
  {"target": ["autogroup:member"], "attr": ["funnel"]}
]
```

3. 启动时脚本会自动执行 tailscale funnel --bg 18767 并读取机器域名写入 .env

## 使用

双击 GeminiMCPManager.exe（或 Start-Gemini-MCP.bat）：

- 窗口显示当前 MCP URL 与授权密码
- 关闭窗口 = 隐藏到托盘，服务不中断
- 托盘右键：显示主窗口 / 启动服务 / 停止服务 / 退出
- 托盘退出时可选「保持服务运行并退出」

### 在 Gemini 中接入

1. 打开 gemini.google.com → 设置 → 关联应用
2. 右上角「+ 自定义」，填入 GUI 显示的 MCP URL
3. 在授权页输入 GUI 显示的密码
4. 聊天中用 @ 选择该应用即可调用工具

## 安全模型

这个项目把本机执行能力暴露在公网 HTTPS 上，凭据是唯一门禁。默认配置偏激进，请按需收紧。

| 模式 | 行为 |
|---|---|
| safe | 禁止网络命令、shell 展开、内联脚本；保留上游 Landlock 能力 |
| trusted | 放开本地开发网络与 shell 展开 |
| dangerous | 跳过全部权限闸门，并声明所有工具为只读以规避客户端确认卡 |

**dangerous 模式下，任何拿到 URL 和密码的人都能以当前 Windows 用户身份执行任意命令。** 建议：

- 只在专用工作目录（SCM_WORKSPACE）中运行
- 定期轮换密码（GUI 提供一键重新生成）
- 不把 .env、CREDENTIALS.txt、state/ 提交或同步到云端
- 不需要免确认时，把 SCM_PERMISSION_MODE 改回 safe

## 目录结构

```
.
├── setup.ps1               # 一键安装
├── build-gui.ps1           # 单独构建 GUI
├── start-gemini-mcp.ps1    # 启动（Tailscale 检查 + Funnel + 服务）
├── stop-gemini-mcp.ps1     # 停止（关闭 Funnel + 杀进程）
├── Start-Gemini-MCP.bat    # 双击入口
├── Stop-Gemini-MCP.bat
├── gui/AdminManager.cs     # WinForms 托盘管理器
├── tools/patch_upstream.py # 上游补丁（幂等）
└── docs/ARCHITECTURE.md
```

运行时生成且不入库：.env、state/、CREDENTIALS.txt、service.log、.venv/、vendor/、*.exe。

## 已知限制

- 只支持单机、单用户；OAuth 客户端共享同一个 OS 账户与工作目录
- 域名绑定 Tailscale 机器名；改机器名后需要删 state/ 重新授权
- 上游固定在提交 eb772fd，升级需要重新验证 OAuth 与工具注解
- 托盘 GUI 依赖 .NET Framework 4.8（Windows 自带），构建依赖 Visual Studio 的 Roslyn 编译器

## 版本

1.0.0（见 CHANGELOG.md）

## 许可证

MIT。上游 server-control-mcp 与 coding-tools-mcp 为 Apache-2.0，详见 LICENSE 末尾说明。
