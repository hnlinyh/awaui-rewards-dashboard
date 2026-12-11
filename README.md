# 微软积分管家 · Windows 桌面端（AwAUI）

把 [zPan2327/Microsoft-Rewards-Script-Ch](https://github.com/zPan2327/Microsoft-Rewards-Script-Ch) 的
**Control API + 仪表盘** 重做成一个 **Windows 原生桌面应用**。
UI 用 [AwAUI](https://awaui.com) 纯 C# 自绘（`.awaui` 声明式组件，构建期编译为 C#，无 WebView、零运行时反射），
后端用 Node 进程托管，应用通过 HTTP + SSE 连接 Control API。

> 状态：**迁移中（WIP）**。核心服务层已完成，8 个视图的 UI 尚未实现，留待云端继续。

## 技术栈
- .NET 10 + AwAUI 0.2.4（`AwAUI` 元包 + `AwAUI.Markup` 源生成器 + `AwAUI.Desktop.Windows`）
- 目标：NativeAOT 单文件发布（`PublishAot`）
- 后端：Node ≥ 24 的 Control API（`127.0.0.1:3010`，Token 鉴权，SSE `/events`）

## 当前进度
已完成（`Services/`）：
- `ControlApiClient`：28 个端点的强类型 HTTP 封装（Token、camelCase、源生成 JSON）
- `SseClient`：`/events` SSE 订阅，事件回调 + 断线重连 + `Last-Event-ID`
- `BackendHost`：托管 `node dist/control-api/server.js`，解析 `__API_READY__`，优雅关闭
- `DashboardStore`：集中状态（Status/Points/Logs/History/Accounts/Sessions/Schedule/Config/Plan/Diagnostics…）+ 轮询 + SSE 归并 + 运行控制动作 + Toast
- `Models.cs`：Control API 全部 DTO（源生成 `JsonSerializerContext`，NativeAOT 安全）
- `Styles/app.css`：Apple-Bento 设计 token 与全套组件样式

待办（云端继续）：
- `Views/` 下 8 个视图：总览 / 账号 / 日志 / 历史 / 配置 / 定时 / 诊断 / 连接
- `App.awaui` 顶栏 8 个导航 pill、运行控制条、视图切换（目前是迁移基线页）
- 配置/定时写回（`PATCH /config`、`PUT /schedule`）、会话重生成确认弹窗、诊断快照查看

## 目录
```
RewardsApp.csproj        AwAUI 工程 + NativeAOT 配置（net10.0）
Program.cs               入口/组合根 + Application（主窗口）
App.awaui                根组件（迁移基线，含状态卡）
Models.cs                Control API DTO + 源生成 JSON
Services/                API 客户端 / SSE / 后端托管 / 状态仓库 / 配置
Styles/app.css           设计 token + 组件样式
docs/SPEC-frontend.md    （可选）前端 8 视图实现规格
docs/SPEC-control-api.md （可选）Control API 集成规格
```

## 构建
```bash
awaui check .        # .awaui 标记诊断（本仓库 CLI 需显式路径）
dotnet build         # 编译（.awaui 由源生成器编译）
```

## 接入后端（应用内托管）
1. 克隆后端到 `backend/`：
   ```bash
   git clone https://github.com/zPan2327/Microsoft-Rewards-Script-Ch backend
   cd backend && npm ci && npm run build
   ```
2. 设置 Token（不写入仓库）：
   ```bash
   export REWARDS_API_TOKEN=<你的 API_TOKEN>
   # 可选：REWARDS_API_HOST / REWARDS_API_PORT / REWARDS_BACKEND_DIR / REWARDS_NODE
   ```
3. 运行应用；若 `127.0.0.1:3010` 已有实例则直接连接，否则应用会拉起 `node dist/control-api/server.js`。

## NativeAOT 发布
```bash
dotnet publish -c Release -r win-x64 -o artifacts/win
# 体积优化：追加 -p:SizeOptimized=true
```

## 安全
- 仓库**不含**任何 Token/账号密钥；`API_TOKEN` 只通过环境变量注入。
- `.gitignore` 已排除 `bin/ obj/ backend/ node_modules/ .env`。
