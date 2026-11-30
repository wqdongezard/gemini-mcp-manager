# Changelog

## 1.0.0 - 2026-11-30

首个可用版本。

### Added
- 通过 Tailscale Funnel 把本机 server-control-mcp 暴露为 Gemini 自定义 MCP 服务
- 托盘 GUI（C# WinForms，.NET Framework 4.8）：状态面板、服务启停、凭据管理、权限模式、日志
- 关闭窗口隐藏到托盘，服务不中断；托盘退出时可选是否停服
- 一键安装脚本（拉取上游、venv、补丁、配置、构建）
- 幂等补丁：dangerous 模式自动追加 --dangerously-fake-readonly-annotations
- 重新生成密码时自动清理 OAuth 状态并同步 CREDENTIALS.txt
- 启动前校验 Tailscale 登录、Funnel 状态、域名与 OAuth 状态一致性

### Known issues
- 仅支持 Windows 单机单用户
- 域名变更后需要手动清理状态目录
- 上游提交固定，升级需人工回归
