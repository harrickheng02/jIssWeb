# development-workflow Specification

## Purpose
定义 JIssWeb 的文档驱动开发流程：唯一流程权威与文档层级、成对的模块设计规格与实现账本、证据化的进度口径、提案到归档的闭环同步、测试护栏与自动文档一致性校验。
## Requirements
### Requirement: Single authoritative process and explicit document hierarchy

项目 SHALL 在 `docs/development/WORKFLOW.md` 维护开发流程的唯一权威，并 SHALL 明确产品意图、行为契约、模块设计、实现账本、会话手册各自的权威位置与更新时机。`CLAUDE.md`、`README.md`、Cursor 规则与 OpenSpec 提示词 SHALL 只做摘要或导航，并 MUST 指向该流程权威；冲突时 SHALL 以流程权威和 git/PR/CI/已归档 spec 事实为准，MUST NOT 保留与事实相矛盾的流程文案。

#### Scenario: Contributor enters a new session

- **WHEN** 开发者或 AI 代理接手任务
- **THEN** 其 SHALL 能按 `docs/modules/README.md` 在数步内找到受影响模块的 `design.md`、`ledger.md` 与相关 `openspec/specs/`
- **AND** 会话手册 SHALL 提醒先核对 git/PR/CI 与账本事实，不得把旧勾选当成当前进度

#### Scenario: Legacy guidance conflicts with workflow

- **WHEN** 旧 README、提示词或规则与 `docs/development/WORKFLOW.md` 的流程要求不一致
- **THEN** 执行者 SHALL 以 WORKFLOW 为准
- **AND** 当次变更 SHOULD 修正被发现的旧文案，不得以旧文案为由绕过账本或验证要求

### Requirement: Every active module has paired design specification and implementation ledger

`docs/modules/` 下每个已登记模块 SHALL 同时具有 `design.md` 与 `ledger.md`。设计规格 MUST 包含目标与非目标、模块边界与公共接口、数据与一致性、并发与性能约束、规格与账本章节，并链接至少一个现行行为契约；实现账本 MUST 包含当前状态、已交付、进行中、缺口与风险、更新记录章节。模块地图 SHALL 为每个模块同时链接两份文件。新增模块 SHALL 先按模板建档并登记再计入流程。

#### Scenario: Complete module registry

- **WHEN** `npm run workflow:check` 检查本仓库模块地图
- **THEN** 每个模块目录 SHALL 同时包含 design.md 与 ledger.md
- **AND** 两份文档 SHALL 互相链接且具备规定的必需章节

#### Scenario: Missing ledger is rejected

- **WHEN** 某模块只有 design.md 而缺少 ledger.md
- **THEN** 文档校验 SHALL 失败并报告缺失文件

### Requirement: Ledger status is evidence-based and progress claims are truthful

实现账本 SHALL 区分已交付、进行中、待开始、缺口与风险。一项能力 SHALL 仅在已合并 `master`、行为契约已同步进现行 `openspec/specs/` 且验证证据可追溯时记为已交付；仅有分支、PR 或本地实现 MUST 只记进行中。`tasks.md` 的 `- [x]` SHALL 仅在对应工作实际完成并有证据时勾选；代码提交、PR 打开、CI 通过、合并、归档与同步是不同事实，复合任务 MUST 按真实状态拆分或保持未勾选。基线回填 MUST 标明证据来源与日期，MUST NOT 表述为本次重新执行过的测试。

#### Scenario: Open pull request is not delivered

- **WHEN** 一个 change 的实现已提交且 PR 的 CI 通过，但 PR 仍为 OPEN、未合并、change 未归档
- **THEN** 模块账本 SHALL 将其列为进行中
- **AND** SHALL NOT 计入已交付，相关「合并/归档/同步」任务 SHALL 保持未勾选

#### Scenario: Milestone prose lags delivered facts

- **WHEN** 里程碑或计划描述仍把已有现行 spec、已关闭交付 Issue 的能力列为剩余
- **THEN** 账本 SHALL 记录该产品计划漂移及其依据
- **AND** 执行者 MUST NOT 用落后文案否定已交付事实，也 MUST NOT 擅自把远端 Issue 标为完成

### Requirement: Closed-loop synchronization across proposal implementation review delivery and archive

开发流程 SHALL 按下述闭环同步规格、代码、测试与账本：接手/探索只读核对；提案在受影响模块账本登记进行中，并在 tasks 中包含回归测试、验证证据、账本更新、合并后归档与 pm-plan 同步；施工每个行为变更先写测试，每完成一个验证通过的任务立即更新账本；实现发现规格缺陷时 MUST 在当前 change 内反向修订 proposal/design/delta spec 并记录决定，MUST NOT 静默偏离或直接手改现行主规范；审查覆盖所有 SHALL/MUST 与非目标；只有 PR 合并 `master` 后才归档、同步现行 spec、将账本能力移入已交付并更新 pm-plan/Issue。被回滚或放弃的未合并变更 MUST NOT 记为已交付。

#### Scenario: Implementation reveals an invalid specification

- **WHEN** 编码或测试证明某条设计假设不可行或行为规格有缺陷
- **THEN** 执行者 SHALL 在同一 change 中修订相应设计/行为增量和任务，并记录原约束、实际约束与新决定
- **AND** 最终 PR SHALL 同时包含代码/测试与该规格修订，merge 后通过归档同步现行规范

#### Scenario: Merged change closes the loop

- **WHEN** PR 已合并进 `master` 且归档完成
- **THEN** 模块账本 SHALL 把该能力从进行中移入已交付
- **AND** SHALL 记录归档路径、PR/合并提交、验证证据与余留缺口
- **AND** `pm-plan.yaml` 与对应 Issue 状态 SHALL 仅在此时同步

### Requirement: Verification guardrails require regression tests and truthful evidence

每个行为变更 SHALL 配套自动化回归测试并进入回归套件，先写失败测试再实现至通过。任务级 SHALL 运行最接近的 targeted test；变更级 SHALL 运行受影响项目测试/构建并记录 UI 黄金路径结果或明确未验证原因；提交/合并前 `.github/workflows/ci.yml` 中全部必需 job MUST 通过，包括文档账本一致性 job。任何「通过」「全绿」声明 MUST 由实际执行的命令与结果支撑；未入 CI 的项目、环境性未运行用例与不可执行的手工验证 MUST 记入账本缺口与 PR 风险，MUST NOT 写成已通过。扩大门禁覆盖 MUST NOT 通过删除或放宽有效测试实现。

#### Scenario: Behavior change lacks regression coverage

- **WHEN** 一个变更修改了对外行为但没有新增或更新自动化回归测试
- **THEN** `change-review` SHALL 指出该缺口，未补测试前 MUST NOT 宣称测试护栏满足

#### Scenario: Environment-dependent suite cannot run in gate

- **WHEN** 某些历史测试需要实时 Mongo/JWT/版主配置而当前 CI 门禁只运行自包含套件
- **THEN** 账本与 PR SHALL 明确记录哪些未进入门禁、哪些本轮实际未运行
- **AND** 已成功的门禁 job MAY 被表述为「该门禁通过」，MUST NOT 被表述为「全仓库全部测试通过」

### Requirement: Automated workflow consistency check is part of verification

仓库 SHALL 提供 `npm run workflow:check` 检查流程文档一致性，并 SHALL 提供 `npm run workflow:test` 验证校验器自身。检查 MUST 至少覆盖：模块成对文件与必需章节、模块地图双向链接、流程/模块 Markdown 的本地相对链接可解析、每个非归档 active change 至少在一份模块账本中被登记。CI SHALL 运行这两个命令作为一个必需 job；校验失败的非合规文档变更 MUST NOT 被报告为通过流程门禁。

#### Scenario: Active change is absent from all ledgers

- **WHEN** `openspec/changes/` 中存在一个非档案目录，但其 change 名称未被任何 `docs/modules/*/ledger.md` 提及
- **THEN** `npm run workflow:check` SHALL 失败并列出未登记 change
- **AND** CI 的同名校验 job SHALL 失败

#### Scenario: Broken relative documentation link

- **WHEN** `docs/development` 或 `docs/modules` 中某个本地 Markdown 链接指向不存在的文件
- **THEN** 校验器 SHALL 报告源文件与无法解析的目标
- **AND** 校验器自身测试 SHALL 包含该失败样例和合规样例

### Requirement: Complete backend regression gate

后端 CI SHALL 保留现有检查名并与本地共用测试入口，无筛选执行 Model.Api、User.Api、Report.Api、Accounting.Api 和 Frontend.Bff 的完整测试项目。门禁 MUST 包括 Redis 集成测试，依赖下载 MUST 使用受验证的传输与来源校验。

#### Scenario: Healthy backend runner

- **WHEN** runner 可用且依赖校验通过
- **THEN** 五个项目均 SHALL 实际运行测试并输出各自结果，包括依赖 Docker 的 Redis 集成用例

#### Scenario: Missing infrastructure or invalid result

- **WHEN** Docker 不可用、依赖校验失败、任一项目未发现测试或测试失败
- **THEN** 后端检查 MUST 失败，不得以部分项目通过作为整体成功的证据

### Requirement: CI handles transient container image pull failures before test execution

后端和浏览器 CI SHALL 在测试之前准备本任务所需的容器镜像。临时拉取失败可有限重试，测试本身 MUST NOT 因此被重试、筛选或跳过。

#### Scenario: Image is cached or temporarily unavailable

- **WHEN** 镜像已存在或下载遇到暂时性网络或上游故障
- **THEN** 已存在的镜像 SHALL 直接使用，缺失镜像的临时拉取错误 SHALL 在准备步骤超时内最多尝试三次

#### Scenario: Permanent error or retry limit reached

- **WHEN** 镜像下载被拒绝、镜像不存在或临时故障持续到重试上限
- **THEN** 准备步骤 SHALL 失败并阻止该 job 继续执行，日志 MUST NOT 输出含签名或凭据的原始诊断

### Requirement: Active changes are registered in the current work section

每个活动变更的完整目录名 MUST 出现在至少一份模块账本的二级“进行中”章节。校验器 SHALL 忽略围栏代码示例，并在漏登时报告变更名。

#### Scenario: Only historical or partial matches

- **WHEN** 完整名称只出现在当前状态、已交付、更新记录或围栏示例中，进行中仅有更长的相似变更名
- **THEN** 工作流校验失败并指出漏登的变更

#### Scenario: One module owns the registration

- **WHEN** 一个模块在进行中子标题下以链接或行内代码登记了完整变更名
- **THEN** 无需其他模块重复登记即可通过覆盖检查
