# 微软积分管家 · Windows 桌面端（AwAUI）

把 [zPan2327/Microsoft-Rewards-Script-Ch](https://github.com/zPan2327/Microsoft-Rewards-Script-Ch) 的
**Control API + 仪表盘** 重做成一个 **Windows 原生桌面应用**。
UI 用 [AwAUI](https://awaui.com) 纯 C# 自绘（`.awaui` 声明式组件，构建期编译为 C#，无 WebView、零运行时反射），
后端用 Node 进程托管，应用通过 HTTP + SSE 连接 Control API。

> 状态：**已完成**。核心服务层 + 7 个视图 + 顶栏/运行控制条 + 真实 Control API/SSE 接入均已实现。

## 技术栈
- .NET 10 + AwAUI 0.2.4（`AwAUI` 元包 + `AwAUI.Markup` 源生成器 + `AwAUI.Desktop.Windows`）
- 目标：NativeAOT 单文件发布（`PublishAot`）
- 后端：Node ≥ 24 的 Control API（`127.0.0.1:3010`，Token 鉴权，SSE `/events`）

## 当前进度
全部完成：**7 个视图 + 顶栏导航 + 运行控制条 + 真实 Control API 接入**。

服务层（`Services/`）：
- `ControlApiClient`：Control API 的强类型 HTTP 封装（Token、camelCase、源生成 JSON、`GET /config` ETag；不含本机不支持的 `/schedule`）
- `SseClient`：`/events` SSE 订阅，事件回调 + 断线重连 + `Last-Event-ID`
- `BackendHost`：托管 `node dist/control-api/server.js`，解析 `__API_READY__`，优雅关闭
- `DashboardStore`：集中状态 + 轮询 + SSE 归并 + 运行控制 + Toast；连不上后端时回退演示数据并提示，恢复后自动补拉全量数据（全量刷新排队执行，不会被轮询丢弃）
- `Models.cs`：Control API 全部 DTO（源生成 `JsonSerializerContext`，NativeAOT 安全）
- `RunTracker`：从本轮运行的日志里读出接口没有的东西——此刻在做什么（运行条「当前任务」）、搜索进度、一类任务开始时还剩几项、本轮试过哪些打卡卡的哪一步——合成一个快照 `Store.RunInfo`。后端只在活动**出结果之后**才上报活动，没做的任务既没有记录也没有名字；整个搜索阶段 `/status`、`/points` 一个字段都不变。能用的只有日志：`Started solving … | remaining=N`、`Found N incomplete quest(s)`、`Searching | search=N`、`Waiting before next search | waitMs=…`、`Search points remaining | desktop=…`、`batch pointsGained=… | remaining=…`（每 4 次搜索核对一次）。打卡结果记录不带标题（它的 `offerId` 是子卡哈希），靠 `Step completion not yet confirmed | quest=… | step="…"` 与结果按时间对上。只认日志标题与消息前缀，按 id 顺序喂入，每条只处理一次；本轮运行见过的日志都留着，全量刷新只拉最近 300 条也不会把更早读到的进度忘掉
- **线程约定**：`AppServices.Store` 的 `State` 创建于 UI 调度器就绪之前，所以由根组件 `App.OnMount()` 先设置 `Reactive.DefaultDispatcher`、再调用 `AppServices.Start()` 启动时钟 / 轮询 / SSE。不要在根组件挂载前启动 Store 或写 `State`——否则状态传播会跑在后台线程上并与 UI 线程竞争组件重建队列，可能让界面永久停在旧帧（点击有处理但不重绘）

视图与外壳：
- 版面按设计稿（`index.html`）逐块移植：同一套 DOM 结构与样式表（`Styles/app.css`），总览是 5+4+3 / 8+4 / 12 的 bento 栅格，其余各页的卡片、表格列宽、行高都与设计稿一致
- `Views/` 7 视图：总览 / 账号 / 日志 / 历史 / 配置 / 诊断 / 连接（读 `AppServices.Store`）。设计稿里的「定时」页**有意不做**：后端的调度器只支持 Docker cron 部署，在本机 `GET /schedule` 回报 `supported:false`，保存必定失败
- **只放后端真支持的控件**：后端没有的功能不做控件，点了只弹提示的「假按钮」一律不做；后端有而界面原先没接通的（按账号启动、批量执行、快照下载）已接通
- 顶栏账号下拉 + 「开始」= 只运行所选账号（`POST /start` 的 `accountIndex`）；账号页勾选 + 「批量执行」= 运行所选账号（`excludedAccountIndexes`，排除未勾选的）；「全选」作用于当前筛选出的账号
- **口径只有一处**（`Views/ActivityRules.cs`，圆环、待办、任务明细、账号页共用）。「今日完成度」三环量的是同一件事——这一次运行做了多少：搜索 = 本次已得 / 开始时还差；每日任务 = 已完成 / 全部应做；打卡奖励 = 本次做完的卡 / 本次接手的卡；中心是三者的平均，拿不到的那一环不参与。搜索配额标记（`desktop-search-quota` / `mobile-search-quota`）只说明这一路搜索能不能做，**不算搜索结果**——后端把它记成 completed，当成结果就会在搜索还没开始时显示「完成」。「全部应做」= 已有结果的项 + 还没做的；「还没做的」按类别算（日志为某一类宣布的计划项数 − 这一类已有的结果，`ActivityRules.TaskScopeOf`）——只看结果的话，做到一半会先显示成「2 / 2」；拿全部结果数去比某一类的计划数也不行，别的类别（如连签保护）的结果会把待做的项遮住。后端不做的（不计积分的打卡卡等）不算应做：账号的全部打卡卡在运行前后几乎不变，量不出这一次
- 总览的「今日待办」「任务明细」是逐项列表（原稿这两处是汇总数字，按用户要求替换）：活动结果最新在前，带标题、原因、积分、时间；旁边是打卡卡逐张状态、搜索两路状态、逐项连签。没做的任务后端没有记录，只能计数（「N 项待做」），不出单独的行；一类任务一行记录都没有时，按任务阶段是否已经过去显示「无」或「未开始」
- `App.awaui`：品牌 + 7 导航 pill + 账号上下文 + SSE 指示 + 主题切换 + 运行控制条（状态徽章 / 当前账号 / 进度 / 时长 / 开始 / 停止 / 刷新状态）
- 配置页：字段全部是后端 `config.json` 的真实键，`PATCH /config` 写回（带 ETag）；「均衡」预设 = 后端 `config.example.json` 的取值
- 诊断页：故障快照的缩略图与灯箱显示后端的 `screenshot.png`（取回字节后以 data URI 内嵌——AwAUI 的图片不能直接用 http 地址），「下载」把该快照的文件存到「下载\快照名\」
- 会话重生成确认弹窗、日志等级 / 模块筛选与搜索、历史运行记录展开明细（取自后端历史记录里的搜索进度与任务结果）、主题 / 离线 / 空状态
- 账号页可**添加 / 编辑 / 删除账号**：表单写入后端 `.env`（`ACCOUNT_N_*`，原子写入并留 `.bak`），保存后自动重启托管的 Node 后端使新凭据生效（运行进行中则提示手动重启；外部实例无法接管则提示重启）
- 账号卡的明细表与总览同一口径：搜索行的状态跟这一路搜索的实时进度走（配额标记不是搜索结果，后端也不把它放进 `completion.completed`，靠它判断不出搜索是否已开始）；「每日任务」行 = 已完成 / 全部应做 + 打卡做完 / 接手，做过但有没完成的记「未完成」；下面逐条列出本轮的每日任务 / 打卡 / 签到结果。结果一律从 `activities[]` 取，不从 `completion` 的四个分组取——分组里的条目不带时间（两者靠 `operationId` 对应），时间列和打卡结果的名字都要用它

AwAUI 移植要点（与浏览器行为不同、代码里有注释的地方）：事件处理函数必须写 `State`（改普通字段不会重绘）；`<img>` 只认 `data:` / 本地文件；动态 SVG 的 `<text>` 需要带 `TextRenderer` 的解析选项（文字引擎在组件挂载后从 `Root.TextEngine` 取），`stroke-dashoffset` 方向与浏览器相反；纵向自适应高度的 flex 里 `flex:1` 会塌成 0，要用 `flex:1 1 auto`；吸顶容器的高度不会随后出现的子元素重算。

## 目录
```
RewardsApp.csproj        AwAUI 工程 + NativeAOT 配置（net10.0）
Program.cs               入口/组合根 + Application（主窗口）
App.awaui                根组件：顶栏导航 pill + 运行控制条 + 7 视图切换 + 弹窗/灯箱 + Toast
App.awaui.cs             根组件代码后台（导航项 / 账号上下文 / 运行控制）
Models.cs                Control API DTO + 源生成 JSON
Services/                API 客户端 / SSE / 后端托管 / 状态仓库 / 配置 / 账号 .env 读写 / 运行日志跟踪（RunTracker）
Views/                   7 个视图组件（总览/账号/日志/历史/配置/诊断/连接）
Views/ActivityRules.cs   任务分类与口径：圆环、今日待办、任务明细、账号页都从这里取
Views/Icon.awaui         图标组件（由 tools/gen-icon.js 从设计稿的 symbol 表生成，勿手改）
Views/*.cs               视图的纯函数辅助：总览投影与圆环 SVG、账号表模型、历史柱状图、通用格式化
tools/gen-icon.js        图标生成脚本：node tools/gen-icon.js <设计稿 index.html> Views/Icon.awaui
Styles/app.css           设计 token + 组件样式（设计稿样式表的完整移植，含夜间主题）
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
   # 调试用：REWARDS_VIEW=<视图 id> 指定启动时打开的页面，REWARDS_THEME=dark 以夜间模式启动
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

### 后端依赖必须在目标平台安装
.NET 程序可以在 Linux 上交叉发布，但 `backend/node_modules` **不能跨平台复用**：`impit` 的原生绑定是按平台预编译的，Linux 上 `npm ci` 装出来的目录带到 Windows 后，发起运行会报 `impit couldn't load native bindings`。已有的 Linux 依赖目录在 Windows 上补齐即可（版本需与 `impit` 一致；`--no-save` 不改 `package.json` / lock）：
```bash
cd backend
npm install impit-win32-x64-msvc@0.14.8 --no-save --omit=dev   # 不加 --omit=dev 会把 devDependencies 也装进来
npx patchright install chromium                               # 浏览器内核按平台下载到 %LOCALAPPDATA%\ms-playwright，不在包内
```
干净重装则用 `npm ci --omit=dev`，在哪个平台安装就带哪个平台的绑定。

## 安全
- 仓库**不含**任何 Token/账号密钥；`API_TOKEN` 只通过环境变量注入。
- `.gitignore` 已排除 `bin/ obj/ backend/ node_modules/ .env`。
