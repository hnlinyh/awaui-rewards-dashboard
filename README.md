# 微软积分管家 · Windows 桌面端（AwAUI）

把 [zPan2327/Microsoft-Rewards-Script-Ch](https://github.com/zPan2327/Microsoft-Rewards-Script-Ch) 的
**Control API + 仪表盘** 重做成一个 **Windows 原生桌面应用**。
UI 用 [AwAUI](https://awaui.com) 纯 C# 自绘（`.awaui` 声明式组件，构建期编译为 C#，无 WebView、零运行时反射），
后端用 Node 进程托管，应用通过 HTTP + SSE 连接 Control API。

> 状态：**已完成**。核心服务层 + 8 个视图 + 顶栏/运行控制条 + 真实 Control API/SSE 接入均已实现。

## 技术栈
- .NET 10 + AwAUI 0.2.4（`AwAUI` 元包 + `AwAUI.Markup` 源生成器 + `AwAUI.Desktop.Windows`）
- 目标：NativeAOT 单文件发布（`PublishAot`）
- 后端：Node ≥ 24 的 Control API（`127.0.0.1:3010`，Token 鉴权，SSE `/events`）

## 当前进度
全部完成：**8 个视图 + 顶栏导航 + 运行控制条 + 真实 Control API 接入**。

服务层（`Services/`）：
- `ControlApiClient`：28 个端点的强类型 HTTP 封装（Token、camelCase、源生成 JSON、`GET /config` ETag）
- `SseClient`：`/events` SSE 订阅，事件回调 + 断线重连 + `Last-Event-ID`
- `BackendHost`：托管 `node dist/control-api/server.js`，解析 `__API_READY__`，优雅关闭
- `DashboardStore`：集中状态 + 轮询 + SSE 归并 + 运行控制 + Toast；连不上后端时回退演示数据并提示
- `Models.cs`：Control API 全部 DTO（源生成 `JsonSerializerContext`，NativeAOT 安全）

视图与外壳：
- `Views/` 8 视图：总览 / 账号 / 日志 / 历史 / 配置 / 定时 / 诊断 / 连接（读 `AppServices.Store`）
- `App.awaui`：品牌 + 8 导航 pill + 账号上下文 + SSE 指示 + 主题切换 + 运行控制条（状态徽章/进度/时长/开始/停止/重启/刷新）
- 配置页 `GET /config`（JsonNode）渲染关键字段并 `PATCH` 写回；定时页 `/schedule` + `PUT` 写回（不可写时禁用）
- 会话重生成确认弹窗、诊断快照列表 + 文件下载 URL、日志等级筛选/搜索、账号/历史折叠、主题/离线/空状态
- 账号页可**添加 / 编辑 / 删除账号**：表单写入后端 `.env`（`ACCOUNT_N_*`，权限 600、原子写入并留 `.bak`），保存后自动重启托管的 Node 后端使新凭据生效（运行进行中则提示手动重启；外部实例无法接管则提示重启）

## 目录
```
RewardsApp.csproj        AwAUI 工程 + NativeAOT 配置（net10.0）
Program.cs               入口/组合根 + Application（主窗口）
App.awaui                根组件：顶栏导航 pill + 运行控制条 + 8 视图切换 + Toast
App.awaui.cs             根组件代码后台（导航项 / 运行态辅助）
Models.cs                Control API DTO + 源生成 JSON
Services/                API 客户端 / SSE / 后端托管 / 状态仓库 / 配置
Views/                   8 个视图组件（总览/账号/日志/历史/配置/定时/诊断/连接）
Styles/app.css           设计 token + 组件样式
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

## 打包为 Windows 免安装包
在 Linux（或任意平台）交叉生成 Windows x64 自包含程序（目标机无需安装 .NET）：
```bash
dotnet publish -c Release -r win-x64 -p:PublishAot=false -p:SelfContained=true -o artifacts/win-x64
```
再把运行所需放入同目录：`node.exe`（Node 24）、`backend/`（Control API 的 `dist/`、生产依赖 `node_modules/`、`scripts/`、`config.json`）。程序启动时优先使用 exe 同目录的 `node.exe`，并自动在 `backend/dist/control-api/server.js` 拉起后端。
产物示例：`artifacts/RewardsApp-win-x64.zip`（含 `RewardsApp.exe` / `node.exe` / `backend/` / `启动.bat` / `使用说明.txt`）。

> 注：`PublishAot=true`（单文件 NativeAOT）需在 Windows + MSVC 上执行；Linux 交叉发布请用上面的自包含（非 AOT）方式。

## 安全
- 仓库**不含**任何 Token/账号密钥；`API_TOKEN` 只通过环境变量注入。
- `.gitignore` 已排除 `bin/ obj/ backend/ node_modules/ .env`。
