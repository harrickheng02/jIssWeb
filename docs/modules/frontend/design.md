# 前端（frontend）设计规格

> 状态：生效
> 模块标识：`frontend`
> 实现账本：[ledger.md](./ledger.md)
> 最后校准：2026-12-27

## 目标与非目标

- **目标**：单一 Vue 3 SPA 提供登录/注册/找回密码、论坛内容与个人中心、治理台、图灵场运营仪表盘/名人堂/技能商店等用户界面，并通过统一客户端访问域 API 与 BFF。
- **非目标**：不在浏览器承担权限或业务规则；不直连数据库；写操作不走 BFF；不绕开统一 HTTP 客户端自行新建 axios 实例。

## 模块边界与公共接口

- **所有权**：`frontend/`。路由：[router/index.ts](../../../frontend/src/router/index.ts)；HTTP 客户端与 DTO/API 函数：[api/clients.ts](../../../frontend/src/api/clients.ts) 及同目录分域模块；Pinia stores：`src/stores/`；视图：`src/views/`；样式令牌：`src/styles/forum-tokens.css`。
- **公开入口**：各路由页面与 `requiresAuth` / `requiresModerate` / `hideAppShell` 元标记；客户端前缀区分 `/api/forum` 直连与 `/api-user`、`/api-model`、`/api-report` 等代理；开发服务器从仓库根 `.env` 读取 `VITE_PROXY_*` / `VITE_DEV_SERVER_PORT`。
- **后端消费模式**：首屏聚合读 `/api/bff/forum-init`、`/api/bff/me`；首次之后分页/筛选直调轻量域 API；`/bff/me` 数据由 `useCurrentUser` 单例持有；登录/刷新/登出 Cookie 生命周期由 BFF 负责。
- **主要行为契约（现行）**：[frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[auth-page-experience](../../../openspec/specs/auth-page-experience/spec.md)、[bff-page-init-bundles](../../../openspec/specs/bff-page-init-bundles/spec.md)、[forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md)、[forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md)、[forum-tag-admin-ui](../../../openspec/specs/forum-tag-admin-ui/spec.md)。视觉与样式细则见 [forum-ui 规则](../../../.cursor/rules/forum-ui.mdc) 与 [UI 设计规范](../../ui/design-spec.md)；bff-cookie-session 的浏览器侧配合见 `platform`。

## 数据与一致性

- 详情举报按登录会话、目标类型和编号防止重复提交。已删除目标及已删除父帖下的回复不再展示举报按钮。提交失败保留当前理由。关闭后再打开、切换账号或离开详情页时，旧响应不能控制新对话框。关闭弹窗不会撤回已发出的请求。
- 编辑和删除使用当前帖子及会话。冲突时保留表单正文并展示服务端说明。保存期间锁定提交目标，旧响应不影响新会话。待审回复显示状态标记。远端帖的公开计数只跟随真实公开回复变动，本地及待审回复不计入。举报面板根据已匹配的回复快照判断原状态。

- 首页趋势使用 `sort=trending`，切换回第 1 页并保留版块和标签，搜索优先。仅最新模式第一页合并本地内容并保留置顶次序，热门、趋势和精华直接保留服务端顺序。旧响应不得覆盖当前查询。侧栏继续查询同版块热门前 8 项。
- 管理员可在社区数据面板选择最多 31 个北京时间自然日，按需读取 `GET /api/report/community/posts` 的已发布帖子汇总。仅客户端计算占比，最终鉴权由 Report.Api 执行。旧周报保留原统计口径。周报暂时不可用不影响独立的管理员日期查询，权限被拒后隐藏区间和结果。每分钟自动刷新默认关闭，开启后只在页面可见且空闲时刷新聚合。手动刷新与重试复用相同保护。
- [report-raw-response-client](../../../openspec/specs/report-raw-response-client/spec.md) 约定四个只读 Report 接口在 `clients.ts` 的 `normalizeReportResponse` 统一转换。原始对象或数组作为成功结果的 `data`，带布尔 `success` 的响应原样保留，公开档案的 404 仍返回 `NOT_FOUND`。
- 所有鉴权业务 HTTP 必须复用 `createClient(prefix)`：附带 Bearer Token，遇到 401（BFF 鉴权接口自身除外）按会话合并并发刷新后重试一次；不得开新 axios 实例复制逻辑。
- 认证状态由 Pinia `auth` store 持久化并派生 `canModerate`；路由守卫消费它，但服务端仍是最终权限边界。个人信息、未读数和受限路由按身份变化处理，跳过同一账号的正常续期。新标签没有令牌时优先询问其他标签。无响应且有登录提示时，受限路由等待首次 Cookie 恢复结果。
- 两个退出入口共用 `logout()`。发起时先保存撤销所需的 Bearer，清空本地登录态并通知其他标签，再检查 BFF 撤销结果。上游未确认时提示用户。旧通知页离开不得修改新身份的已读状态。
- 服务端数据不复制为多份全局状态；首屏 BFF 数据按约定缓存/去重，用户状态只由 `useCurrentUser` 单例读取，避免重复请求和状态漂移。
- 注册页有有效余量时展示当日全站剩余名额，-1 显示不限。未获取状态时不展示余量，关闭、用尽或提交失败时优先提示原因。注册页的开放状态/剩余名额、治理台「注册流入」卡片（含 `enabled`/`available`、注册已关闭/数据暂不可用提示）已随 PR #56 合并，并按现行 [registration-gate](../../../openspec/specs/registration-gate/spec.md) 契约生效；不再当作待生效改动。

## 并发与性能约束

- 页头使用小屏两排、宽屏单排布局。320、390、768、1360 CSS 像素下复测访客和登录态，保留核心入口。未读徽标不得覆盖发帖按钮。
- 页头发帖、板块和热门复用首页组件。跨路由只传递一次动作，取消跳转时清理，返回或刷新不会重复打开编辑器。首页热门保留当前过滤条件，已有搜索优先。导航开始或组件销毁会取消排队搜索。板块列表未就绪时可手动重试，编辑框保留输入，加载成功后再允许发布或保存。后来的标签查询优先于迟到的首屏结果。
- 访客点击发帖前往登录。登录后重复发帖不重置正在输入的内容，发布和保存草稿互斥。账号按钮支持悬停、点击、触摸和键盘操作。按 Escape 关闭并按需恢复焦点，点击或聚焦外部也会关闭。
- [组件清单](../../../frontend/src/element.ts) 用 Element Plus 的 `makeInstaller` 注册项目现用插件，保留全局主题样式、中文 locale 与消息组件。新增模板组件或指令需通过[全路由静态模板测试](../../../frontend/src/element.test.ts)，动态引用另行复核。
- CI 通过 [Vite manifest 体积报告](../../../scripts/workflow/measure-home.mjs)核对首页 HTML 预加载、入口和首页路由的静态 JS、CSS，去重后按文件分别 gzip。该指标不包含接口、图片、字体或网络延迟，不另设构建阈值。

- 会话切换时同步清空首页已合并的本机帖子、表单、草稿与计数。保留原作者已保存的本机内容，同一会话内正常续期不影响编辑。只有发起操作的有效会话可以应用返回结果和继续发布。离开编辑页后取消尚未发送的后续写入。
- 草稿列表的发布与删除从确认开始按草稿互斥。编辑器写入期间锁定输入和关闭操作，失败可重试。列表、详情与标签采用最新请求。末页越界且仍有草稿时只补查一次。板块加载失败可重试，旧板块停用时由作者选择新板块。

- 帖子详情按帖子 ID 和访问者分配视图。回复锚点变化保留当前输入，切帖、换账号后旧视图的请求和确认不可操作新内容。治理面板在变更操作对象、访问者或权限后作废旧确认。队列中的内容删除成功只刷新列表，详情页删除当前主帖后回到首页。
- 复审队列仅接收当前版主与最后一次查询的结果。切页、刷新和换号清理过期确认，行内裁决互斥。若收到已处置、目标忙碌或目标不可用冲突，重新获取当前列表。筛选或页码已改变时丢弃旧操作结果。对中断的裁决展示原操作和重试时间，只提供原结论的重试，时间由服务端核对。
- 举报结果收缩时，优先采用服务端已校正的有效页。越界空页但仍有举报时，只补查最后有效页。无结果则复位第一页，新的筛选可以取代尚未完成的补查。

- 举报队列按最新列表请求隔离行、总数、错误和加载状态。切换筛选或页码时重置展开项，操作刷新则重读仍可见的展开工单。每页仅缓存本页工单预览，同帖已确认的置顶、加精、锁帖状态按帖子 ID 合并，切换工单不影响其他主帖。刷新时重新以服务器为准。
- 治理台审计列表和每个帖内操作记录抽屉独立管理并发查询。仅当前查询可更新列表、总数、错误和加载状态。关闭抽屉或切换帖子后，旧查询不再影响后续展示。
- 并发 401 共享当前会话的刷新请求。Cookie 写操作通过 Web Locks 同源串行执行，不支持时仅在标签内排队。登录和退出更新共享的非凭据代号，检查请求所属会话，防止旧请求在新身份下重试或回写。
- 首屏走 BFF 聚合减少往返；翻页/筛选不反复拉初始化束。未定义前端包体积/LCP 等数值 SLO；新增依赖、同步阻塞或大列表策略变更需在变更设计里说明并测量。
- 样式硬约束：只用 `forum-tokens.css` 的 CSS 变量（无硬编码颜色/间距，8px 网格：4/8/12/16/24/32/40）；主操作使用 `el-button type="primary"`（或 `BaseButton type="primary"`）；避免 `::v-deep` / `:deep()`；标题/摘要最多 2 行；暗色由 `html.dark[data-theme='dark']` 令牌驱动。

## 规格与账本

- 先读本文件、[实现账本](./ledger.md)、受影响视图对应的行为 spec 与 UI 规则；按 [WORKFLOW.md](../../development/WORKFLOW.md) 施工。
- 行为/UI 变更必须给 `npx vitest run` 覆盖与类型检查/构建证据；可运行环境需记浏览器黄金路径，不能运行则显式记缺口。
