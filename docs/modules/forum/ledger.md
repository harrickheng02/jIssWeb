# forum 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；本轮已合并 PR #56 `588a725`、流程重构 PR #57 `dab00d8`；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：论坛主链路、治理与反垃圾基线已在主线；AI 版主阶段一（V0.3）已合并并归档。正在施工 #24 change-D 行为信号降速（实现与测试本地方案已完成，未合并归档）。
- **已交付基线**：内容/互动、举报与治理、标签、CAPTCHA 接入、分布式限流与 AI 版主阶段一在现行规范中。
- **进行中**：`forum-anti-spam-behavior-signals`（Issue #28，分支 `feat/forum-behavior-signals`）：新人类账号更严发帖/回复配额 + 同 sub/IP 重复正文拒绝，两个独立开关，agent 豁免。已实现并通过本地测试，待审查/PR/合并/归档，不计已交付。
- **主要缺口**：CI 的 Model 门禁是自包含筛选套件，不等于全部历史测试通过；#29 屏蔽词运营化与治理/推荐增强仍是 open Issue。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录、合并历史与 CI 配置，不是本轮重新执行测试。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 论坛内容主链路：帖子/回复、首页、搜索、草稿、自编辑、点赞收藏、个人中心 | [forum-content-api](../../../openspec/specs/forum-content-api/spec.md)、[forum-post-search](../../../openspec/specs/forum-post-search/spec.md)、[forum-draft-lifecycle](../../../openspec/specs/forum-draft-lifecycle/spec.md)、[forum-post-self-edit](../../../openspec/specs/forum-post-self-edit/spec.md)、[forum-post-like-favorite](../../../openspec/specs/forum-post-like-favorite/spec.md)、[forum-personal-center](../../../openspec/specs/forum-personal-center/spec.md) | [ForumPostsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumPostsController.cs)、[ForumDraftsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumDraftsController.cs)、[ForumMeController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumMeController.cs) | 归档 `2026-04-10-add-forum-homepage-skeleton`、`2026-04-11-forum-mvp-api-feed`、`2026-04-12-forum-post-search`、`2026-04-18-post-like-favorite-foundation`、`2026-05-31-forum-post-edit-draft-minimal` 等；现行 spec 已同步 |
| 站内通知与举报/结案通知 | [in-app-notifications](../../../openspec/specs/in-app-notifications/spec.md)、[m2-in-app-notifications-minimal](../../../openspec/specs/m2-in-app-notifications-minimal/spec.md)、[report-acknowledged-notification](../../../openspec/specs/report-acknowledged-notification/spec.md)、[report-resolved-notification](../../../openspec/specs/report-resolved-notification/spec.md) | [ForumNotificationsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumNotificationsController.cs) | 归档 `2026-04-12-m2-in-app-notifications`、`2026-04-19-m2-in-app-notifications-minimal`、`2026-05-15-m3-report-resolved-notification`、`2026-05-31-forum-report-acknowledged-notification` |
| 举报、证据导出、版主帖子/回复/举报操作、制裁、审计、软删除 | [forum-report-api](../../../openspec/specs/forum-report-api/spec.md)、[forum-report-evidence-export](../../../openspec/specs/forum-report-evidence-export/spec.md)、[forum-user-sanctions](../../../openspec/specs/forum-user-sanctions/spec.md)、[forum-moderation-post-ops](../../../openspec/specs/forum-moderation-post-ops/spec.md)、[forum-moderation-delete-content](../../../openspec/specs/forum-moderation-delete-content/spec.md)、[forum-moderation-audit-feed](../../../openspec/specs/forum-moderation-audit-feed/spec.md)、[forum-soft-delete](../../../openspec/specs/forum-soft-delete/spec.md) | [ModReportsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModReportsController.cs)、[ModPostsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModPostsController.cs)、[ModUserSanctionsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModUserSanctionsController.cs)、[ModAuditController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModAuditController.cs) | 归档 `2026-05-07-forum-report-governance-full`、`2026-06-01-forum-report-evidence-export-operational`、`2026-05-31-forum-user-sanctions-minimal`、`2026-05-15-m3-forum-post-featured-operation`、`2026-06-02-forum-moderation-audit-global-feed` 等 |
| 标签注册表与管理端、精选、置顶、审核审计等 | [forum-tag-registry](../../../openspec/specs/forum-tag-registry/spec.md)、[forum-tag-admin-api](../../../openspec/specs/forum-tag-admin-api/spec.md)、[forum-tag-admin-ui](../../../openspec/specs/forum-tag-admin-ui/spec.md)、[forum-post-featured-feed](../../../openspec/specs/forum-post-featured-feed/spec.md)、[forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md) | [ForumTagsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumTagsController.cs)、[AdminTagsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminTagsController.cs) | 归档 `2026-05-25-forum-tag-registry` 及 2026-04/05 相关治理归档；现行 spec 已同步 |
| 反垃圾基础：屏蔽词本地模式、分布式滑动窗口限流、AI 版主阶段一 | [forum-anti-spam-placeholder](../../../openspec/specs/forum-anti-spam-placeholder/spec.md)、[forum-blocked-word-local-only](../../../openspec/specs/forum-blocked-word-local-only/spec.md)、[forum-distributed-ratelimit](../../../openspec/specs/forum-distributed-ratelimit/spec.md)、[forum-ai-moderator](../../../openspec/specs/forum-ai-moderator/spec.md) | `backend/src/JIssWeb.Model.Api/Services/` 限流/审核服务、[ModReviewQueueController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModReviewQueueController.cs) | 归档 `2026-06-14-forum-anti-spam-write-path`、`2026-06-21-forum-anti-spam-distributed-ratelimit`、`2026-11-17-turing-arena-ai-moderator`；AI 版主阶段一随 PR #53 合并，Issue #55 closed；`ci.yml` Backend 自包含门禁包含 `ContentModeration` 等筛选 |

## 进行中

| change / 范围 | 当前事实（核对日期与来源） | 尚未完成 | 下一步 |
| --- | --- | --- | --- |
| [forum-anti-spam-behavior-signals](../../../openspec/changes/forum-anti-spam-behavior-signals/tasks.md)（Issue #28，change-D）：新账号严格配额、规范化正文重复拒绝、agent 豁免、独立开关 | **2026-12-20 已提交 `575f97a`、PR [#58](https://github.com/harrickheng02/jIssWeb/pull/58) OPEN**：`ForumBehaviorSignalsOptions` + `ForumBehaviorSignalService`；`ForumPostRateLimitService` 的 `isNewAccount` 只收紧人类 sub；`ForumPostsController.Create/CreateReply`、`ForumDraftsController.PublishDraft` 接入重复拒绝 429 `DUPLICATE_CONTENT_REJECTED`；User.Api 内部状态 DTO 补 `accountCreatedAtUtc`；安全复核后补 `Forum:ClientIp:TrustForwardedHeaders`（默认 false、仅最右一跳、model-api 回环）与前端 429 错误映射。 | 本地：`ForumBehaviorSignalTests` **17/17**；User.Api 全量 **48/48**；自包含反垃圾/限流相关筛选 **53/53**；CI 等效 Model 筛选 **266/266**；Report **42/42**；前端全量 **82/82** + `vue-tsc` + build；解决方案构建 0 警告 0 错误；Compose 配置校验与 `openspec validate --strict` valid。 | 等 PR #58 CI 三项全绿后合并、归档并同步 Issue #28/#24 与 pm-plan。 |

## 缺口与风险

- **验证覆盖边界**：`ci.yml` 对 Model.Api 仅运行自包含筛选套件（Arena/Agent/ContentModeration 等）；文件注释记录 42 条需要实时 Mongo/JWT/版主配置的环境性用例不在默认 CI 门禁，不能把该 job 绿灯表述为 Model.Api 全部测试通过。未在本轮重新运行这些测试。
- **仍开放的产品规划项**（来自 2026-12-20 GitHub/`pm-plan.yaml`）：#24 反机器人分布式风控增强父项（#28 施工中、#29 待开始）；#18 版主治理与帖子操作后台持续建设；#6/#9 推荐与报表由对应模块处理。#27 CAPTCHA 已 closed；更完整的反垃圾/推荐不在本账本计入已交付。
- **规格/归档漂移**：旧归档中部分 `tasks.md` 仍有未勾选项或缺少 `.openspec.yaml`（本轮流程校验仅对现行流程必需项硬失败，历史只登记不改写历史事实）；`github-pm-sync` 正文有旧 Gitee 措辞归 `platform` 账本处理。

## 更新记录

- 2026-12-20：首次建档；按现行 spec、归档记录、CI 配置与 2026-12-20 的 GitHub 开放 Issue 清单回填。确认 AI 版主阶段一已在 master，未把 open 的 M3 增强算作已交付。
- 2026-12-20（续）：为 Issue #28 创建 `forum-anti-spam-behavior-signals` 提案并登记为进行中；清理旧的 registration active 文案（该 change 已归档，现行为以 account 相关账本为准）。尚未实现，不计已交付。
- 2026-12-20（续二）：#28 实现与测试完成（见进行中行）；仍为进行中，待 review/PR/合并/归档。验证边界：未执行真实浏览器（本变更无前端）与 Redis 实例下的行为信号冒烟；新增回归已纳入 CI 筛选，使用进程内后端覆盖窗口过期与键行为。
- 2026-12-20（续三）：bugbot/security 复核完成；修复安全高风险（Model.Api 客户端 IP 不再直接采信 XFF 第一段，默认不信任可信代理头，显式开启只取最右一跳，Compose model-api 回环绑定）与 bugbot 前端 429 展示缺口，并补回归。最新本地证据见上行与 active tasks；仍未合并归档，不计已交付；保留并发检查-记账竞态和 Redis 异常 fail-open 已披露风险。
