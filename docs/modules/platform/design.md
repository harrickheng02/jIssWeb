# 平台与交付（platform）设计规格

> 状态：生效
> 模块标识：`platform`
> 实现账本：[ledger.md](./ledger.md)
> 最后校准：2026-12-29

## 目标与非目标

- **目标**：提供跨服务共享的运行时/约定、Gateway 与 BFF 边界、本地容器依赖、CI/验证基线，以及 OpenSpec + pm-plan + 模块账本的开发流程与文档工具。
- **非目标**：不承载具体论坛/图灵场业务规则；BFF 不访问数据库、不做权限判断、不承载写操作；不把客户/账务等周边骨架当成本轮产品主线。当前未建立的量化性能 SLO 不在此处编造。

## 模块边界与公共接口

[接入授权](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/design.md)为 Model 和 Report 复用只允许人类账号的策略。无 accountType 的旧登录仍按 human 处理。外部 Agent 凭证仅由 Model 的两个写动作识别。

- **共享层**：`backend/src/JIssWeb.Common`（托管、统一 `ApiResult` 信封、异常处理、JWT 校验/中间件、端口配置）、`JIssWeb.Domain` / `Application` / `Infrastructure`（DDD 与 Mongo/Redis/外部客户端），以及各 `*.Api/Program.cs` 的统一启动模式。规则总览见 [CLAUDE.md](../../../CLAUDE.md) 的配置模型、BFF 约定与 Backend architecture。
- **Gateway / BFF**：`JIssWeb.Gateway.Api` 仅 YARP 路由；`JIssWeb.Frontend.Bff` 只做前端专属 HTTP 编排、并发聚合、response shaping、Cookie 生命周期。[BffAuthController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffAuthController.cs)、[BffForumInitController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffForumInitController.cs)、[BffMeController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffMeController.cs) 是入口。BFF 下游请求并发、单路失败以 `warnings` 降级；不写库、不重签/读 Cookie 转发 Bearer；写操作永远直调域 API。
- **周边 API 骨架**：Customer 等上下文及报表/模型服务骨架保留既有边界，现行规范为 [model-service](../../../openspec/specs/model-service/spec.md)、[customer-record-crud](../../../openspec/specs/customer-record-crud/spec.md)、[customer-profile-service](../../../openspec/specs/customer-profile-service/spec.md)、[accounting-service](../../../openspec/specs/accounting-service/spec.md)、[report-service](../../../openspec/specs/report-service/spec.md)。技能账务已在[账务模块](../accounting/design.md)单列。
- **主要现行契约**：[shared-foundation](../../../openspec/specs/shared-foundation/spec.md)、[yarp-api-gateway](../../../openspec/specs/yarp-api-gateway/spec.md)、[frontend-bff-service](../../../openspec/specs/frontend-bff-service/spec.md)、[bff-cookie-session](../../../openspec/specs/bff-cookie-session/spec.md)、[bff-page-init-bundles](../../../openspec/specs/bff-page-init-bundles/spec.md)、[docker-compose-project](../../../openspec/specs/docker-compose-project/spec.md)、[docker-local-dependencies](../../../openspec/specs/docker-local-dependencies/spec.md)、[docker-runtime-connectivity](../../../openspec/specs/docker-runtime-connectivity/spec.md)、[github-pm-sync](../../../openspec/specs/github-pm-sync/spec.md)、[repo-pr-merge-checklist](../../../openspec/specs/repo-pr-merge-checklist/spec.md)、[readme-workflow-section](../../../openspec/specs/readme-workflow-section/spec.md)。
- **流程与工程效能**：[WORKFLOW.md](../../development/WORKFLOW.md) 是流程唯一权威；`.github/workflows/ci.yml` 是验证门禁定义；`.github/pull_request_template.md` 是 PR 证据模板；`scripts/workflow/check-docs.mjs` 是文档/账本自动校验器。`.claude/commands/opsx/*`、`.cursor/commands/opsx-*` 与 OpenSpec skills 只是工具提示，必须服从流程权威。

## 数据与一致性

[图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/design.md)Model 和 Report 共用判断已投递周的只读查询，BFF 沿用公告字段，浏览器回归核对匿名与个人数据隔离、名人堂与运营游戏进展的响应范围。

- [规划同步工具](../../../scripts/github-sync/index.mjs) 通过 `PM_SYNC_PROVIDER=github|gitee` 或 Git 来源选择后端，无法识别时使用 GitHub。推送预览只展示本地计划，拉取预览仍需远端读取权限。
- GitHub 按标题匹配全部状态的里程碑。已有条目只写变化的 `description`，省略或 YAML 空值保留原文，`description: ""` 表示主动清空。含 ` #` 的描述宜用 `>-` 或引号，避免 YAML 将后文解析为注释。Gitee 保留已有条目。仅推送 GitHub 里程碑时可用只含 `milestones` 的计划，避免触发完整 Issue 字段同步。
- 规划推送按请求生效。读写之间没有事务保护，维护者应避免并发编辑同一里程碑。失败后先核对远端，再重跑以跳过已同步的描述。
- 配置单一来源：仓库根 `.env` 管端口/密钥/JWT/代理（`vite.config.ts` 从根读取）；各 API 的 `appsettings.Local.example.json` 是本地模板，`appsettings.Local.json` 不入库；不得静默删除 `.env.example` 的必需 key。
- 统一 API 响应信封与错误语义由 shared-foundation 规范定义；JWT 校验共享，仅 User.Api 签发；Report.Api 等只读边界不引用其他服务 API 程序集、不发服务间 HTTP。
- JWT 验证按 [身份契约](../../../openspec/specs/token-identity-consistency/spec.md) 检查已验证的原始载荷。角色缺失沿用普通成员默认值。存在时必须是一个合法角色字符串。版主范围接受 JSON 字符串或原生数组，统一为单条列表声明。非法角色或范围在受保护路由返回 401，日志不包含字段内容。
- **文档即事实链**：产品意图（PRD/pm-plan）→ 行为契约（OpenSpec）→ 模块设计（design.md）→ 实现账本（ledger.md）→ 代码与测试证据。一个事实只有一个权威位置；工具提示、README、CLAUDE 只导航不复制细节。更新时机与冲突处理见 [WORKFLOW.md](../../development/WORKFLOW.md)。
- CI 与流程规则同属受版本控制的工程制品；修改流程工具必须带校验器测试。`npm run workflow:check` 检查模块双文件/必需章节/相对链接、索引一致性与 每个活动变更的完整名称是否出现在至少一份账本的“进行中”章节；`npm run workflow:test` 用临时夹具验证通过/失败路径。

## 并发与性能约束

- BFF 聚合用 `Task.WhenAll` 并发调用下游，单路失败写 `warnings` 并返回 `null`，整体仍 200；`warnings` 位于 `ApiResult<T>.data` 内而非 HTTP 根。禁止让一次下游故障把整个首屏变成 5xx。
- [离线 Bash 测试](../../../scripts/workflow/bash-fixture.mjs)在 Windows 使用 Git for Windows 的 Bash 并处理 CRLF，可通过 `GIT_BASH` 指定安装路径。Linux CI 沿用 /bin/bash。镜像测试保持隔离的查找路径。Model 集成套件限制并发集合，避免同时初始化过多数据库和宿主。十万帖基准与依赖真实时钟的搜索限流测试单独运行。
- CI 先用[镜像准备脚本](../../../scripts/workflow/pull-test-images.sh)核对后端或浏览器组缓存。只对下载瞬时故障有限重试，不重复执行测试。升级 Testcontainers.Redis 时须核对 RedisBuilder 和 ResourceReaper 的默认标签，浏览器镜像需与实际栈一致。用[离线回归](../../../scripts/workflow/pull-test-images.test.mjs)核实。
- BFF 撤销使用当前 Cookie 与 Bearer。无 Cookie 时幂等成功。有 Cookie 时须收到 User.Api 的 HTTP 成功状态及 `success: true` 才能确认撤销，其他情况统一返回 502 和 `REVOKE_UNCONFIRMED`。两种结果均清除 Cookie，不回显上游响应。
- 前端 token 刷新单飞、鉴权 Cookie 的 CSRF/限流等属 `frontend`/BFF 当前 spec；平台侧不得绕开约定。网关只做路由转发，不并入业务逻辑。
- 当前没有独立 p95/吞吐 SLO；CI 完整运行时间与各服务启动性能未定指标。任何平台改造若引入全局依赖/阻塞须给出测量与回退策略。
- 当前验证门禁以 [.github/workflows/ci.yml](../../../.github/workflows/ci.yml) 为准，包含后端、前端、隔离浏览器和文档四项检查。前端和流程文档使用 Node.js 24。后端和本地共用 [test-backend.sh](../../../scripts/workflow/test-backend.sh)，先检查 Docker，再无筛选依次构建和运行 Model.Api、User.Api、Report.Api、Accounting.Api、Frontend.Bff 五个测试项目。Accounting 与 Report 测试未列入解决方案，不能只运行解决方案测试。
- 论坛写入测试使用 Mongo2Go、测试 JWT 与内存处罚服务，真实 Redis 由 Testcontainers 拉起。CI 以 HTTPS 下载 Linux x64 兼容库并校验固定的 SHA-256，仅在临时目录解包，库搜索路径只传给后端命令。依赖不可用须排查并保留失败，不降级为旧筛选。
- [后端入口回归](../../../scripts/workflow/test-backend.test.mjs) 验证全部项目覆盖及失败传播。新增测试项目须一并更新测试入口。
- 文档检查在仓库根目录执行 `npm run pm:ci` 安装规划工具锁定依赖，再运行[规划同步 CLI 回归](../../../scripts/github-sync/milestones.test.mjs)。测试使用临时计划和进程内模拟 HTTP，无需托管平台令牌。

## 规格与账本

- 按 [WORKFLOW.md](../../development/WORKFLOW.md) 做任何变更；流程/工具改动本身也须走 OpenSpec change、登记模块账本并在合并后归档。
- 流程重构已归档为 [2026-12-20-docs-driven-development-workflow](../../../openspec/changes/archive/2026-12-20-docs-driven-development-workflow/tasks.md)，现行行为契约是 [development-workflow](../../../openspec/specs/development-workflow/spec.md)；后续流程调整必须以新 change 修订它，不能绕过现行 spec。平台已交付与未覆盖项见 [实现账本](./ledger.md)。
