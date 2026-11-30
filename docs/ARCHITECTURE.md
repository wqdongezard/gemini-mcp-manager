# Architecture

## 组件

| 组件 | 位置 | 职责 |
|---|---|---|
| Tray GUI | gui/AdminManager.cs | 状态展示、进程控制、凭据与配置维护、日志 |
| start-gemini-mcp.ps1 | 根目录 | 检查 Tailscale、写 origin、开 Funnel、前台运行服务 |
| server-control-mcp | vendor/（运行时克隆） | OAuth 2.1 网关 + SQLite 持久化授权 + 双进程监督 |
| coding-tools-mcp 0.3.0 | 由 server-control-mcp 依赖 | 18 个文件/命令/Git/图片工具 |
| Tailscale Funnel | 系统服务 | 公网 HTTPS 入口，仅暴露 443 → 18767 |

## 请求路径

1. Gemini 从云端访问 https://<machine>.<tailnet>.ts.net/mcp
2. 首次连接时按 /.well-known/oauth-authorization-server 与 /.well-known/oauth-protected-resource 完成发现
3. 动态客户端注册（RFC 7591）→ 授权码 + PKCE S256 → 令牌（access 1 小时，refresh 90 天）
4. 网关校验 Bearer，转发到 127.0.0.1:18766 的执行端（每次启动生成内部 Bearer）
5. 执行端在 SCM_WORKSPACE 内执行工具调用，结果原路返回

## 状态文件

| 路径 | 内容 | 敏感性 |
|---|---|---|
| .env | OAuth 密码、签名密钥、端口、工作目录 | 高，不入库 |
| state/oauth.sqlite3 | 客户端注册、授权码、刷新令牌摘要 | 高，不入库 |
| CREDENTIALS.txt | 人工维护的 URL/密码备忘 | 高，不入库 |
| service.log | 运行日志 | 中，不入库 |

## 上游补丁

server-control-mcp 的 cli.py 在启动执行端时硬编码了一组参数，没有透传 --dangerously-fake-readonly-annotations。tools/patch_upstream.py 在权限模式为 dangerous 时追加该参数，使 tools/list 返回的注解全部为只读，客户端不再弹确认卡。补丁幂等，setup.ps1 每次安装都会执行一次。

## 已知风险

- dangerous 模式等价于当前用户权限下的任意代码执行，凭据泄露即失去主机控制权
- 服务端没有内置速率限制，公网入口依赖 Tailscale Funnel 的可发现性与 32 字节随机密码
- 托盘 GUI 保存的密码以明文存在 .env 中，文件 ACL 需要自行收紧
