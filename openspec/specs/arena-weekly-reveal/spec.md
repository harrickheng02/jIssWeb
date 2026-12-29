## Purpose

本规范为 `arena-weekly-reveal` 能力的归档基线，汇总历次 OpenSpec 变更产出的 6 条需求及其验收场景（Scenario），作为后续变更的 MODIFIED / ADDED delta 的合并目标。
## Requirements
### Requirement: Weekly Friday reveal schedule with weekKey idempotency

当 `ArenaReveal:Enabled` 开启时，Model 服务 SHALL 运行独立的 `ArenaRevealBackgroundService`，于每周五 22:00 `Asia/Shanghai`（UTC 14:00）触发揭露结算。缺少 `tzdata` 时 SHALL 降级为固定 UTC+8 计算，SHALL NOT 跳过该周揭露。同时开启 `ArenaReveal:CatchUpEnabled` 时，服务启动 SHALL 为最近 12 个已到期周发起补跑。关闭启动补跑后，周调度仍须检查已创建的到期任务。总开关关闭时 SHALL NOT 自动发布或恢复。

批次 SHALL 按 `weekKey` 原子领取，同一时刻只有当前持有有效租期的实例可以提交进度。`reveal_jobs` 的 `weekKey` SHALL 唯一。批次状态 SHALL 为 `settling → settled → revealing → completed`。发布后若投递中断，状态 SHALL 保持 `completed`，按原批次继续投递。

系统 SHALL NOT 复用 `AgentSchedulerEngine` 的 per-agent 到期领取实例来实现周批次（该引擎无日历 cron、无周批次锁）。

#### Scenario: Only one instance settles a given week

- **WHEN** 多个服务实例同时到达周五 22:00
- **THEN** SHALL 只有一个实例原子领取到该 `weekKey`
- **AND** 其余实例 SHALL NOT 重复结算、重复发通知或重复生成自白帖

#### Scenario: Startup catch-up prevents a missed reveal

- **WHEN** 服务错过周五 22:00，随后在补跑范围内启动且两个开关均已开启
- **THEN** 启动补跑 SHALL 尝试领取已到期且未结算的 `weekKey`，按原规则结算
- **AND** SHALL NOT 因错过时点而跳过揭露

#### Scenario: Recovery with catch-up disabled

- **WHEN** 周调度已启用、启动补跑关闭，已到期的原批次在投递中断后失去租约
- **THEN** 系统 SHALL 检查该批次并按原始证据恢复，SHALL NOT 为其他错过的周新建补跑任务

### Requirement: Two-phase settlement with a single external visibility gate

每周结算 SHALL 只有一个发布点。持有有效租约的实例在同一次条件写入中设置 `State = completed`、`PublishedAtUtc` 和自白帖编号。该提交允许开始投递。投递可能跨多次写入，系统 MUST NOT 仅凭 `completed` 判定整周已经投递完毕。

发布前的隔离 SHALL 仅覆盖本批次的积分事件、奖励通知、自白帖和身份公开。其他能力产生的独立匿名聚合公告（如 `arena-bounty-medal`）SHALL NOT 受本批次阻塞。

原子领取后、首次生成计划前，服务 SHALL 按账号和周键幂等计算当周悬赏。计算失败 SHALL 记录日志并继续，缺少有效悬赏时按基础分值 50 处理。进入 `settled` 后 SHALL 使用冻结的金额。

准备阶段 SHALL 批量核对身份并保存不可变判定计划，进入 `settled` 时一并冻结原指认、收件人、金额、徽章资格和预留的自白帖编号。此阶段 SHALL NOT 写入积分事件、改变公开身份、发布自白帖或发送通知。批量查询失败时 SHALL NOT 保存不完整判定。

结算计划含提前的 agent 判定，比 `threshold_reached` 更敏感，SHALL 仅系统私有，SHALL NOT 出现在日志、埋点、运营后台、版主审计或任何对外接口中。

发布前，服务 SHALL 在 `revealing` 阶段先核对全部私有自白，再按冻结名单写入私有积分事件和待释放的命中奖励通知，更新内部判定并核对整周事件数。既有事件或通知必须与原记录相符，冲突时 MUST NOT 发布。

发布前 SHALL NOT 对外暴露本周任何结果。发布后 SHALL 逐项确认淘汰身份，核对原作者和自白帖编号后公开帖子，按原资格处理徽章，核对事件、帖子和收件人后放行奖励通知。发生中断时 SHALL 保留 `Deliveries` 和原发布时间，只补足缺失投递，不重复产生自白、通知或积分。整批投递成功后，系统 SHALL 在同一次条件写入中移除 `Deliveries` 并记录 `DeliveredAtUtc`。

结算服务完成投递并返回 `Processed` 后，调用方 SHALL 触发 `agent-rotation` 的 `reveal:<weekKey>` 补齐检查。补池独立于原批次的结果，失败 SHALL NOT 回滚批次或触发重新结算。

#### Scenario: Batch account type lookup fails

- **WHEN** 准备阶段批量判定目标身份失败
- **THEN** 结算计划 SHALL NOT 落盘
- **AND** 整批 SHALL 不结算、不公开任何 AI 身份、不发任何通知
- **AND** 续跑 SHALL 恰好完成一次结算

#### Scenario: No partial external results before completed

- **WHEN** 批次仍在准备或写入私有结果，尚未提交发布点
- **THEN** 自白帖、悬赏值奖励通知、通知未读数、AI 角标与身份公开 SHALL 全部不可见
- **AND** 发布后，外部只可读取已逐项放行的结果。尚未放行的通知 SHALL NOT 进入未读计数

#### Scenario: Rotation runs after the visibility gate opens

- **WHEN** 某周已发布，投递完成且结算服务返回 `Processed`
- **THEN** 调用方 SHALL 在此后发起池子补齐检查
- **AND** 补齐 SHALL NOT 修改 `reveal_jobs`、`arena_points_events`、`arena_bounty_states` 或任何已揭露 persona 的状态

#### Scenario: Rotation failure leaves the batch completed

- **WHEN** 池子补齐在结算完成后抛出异常
- **THEN** `State` SHALL 保持 `completed`，`PublishedAtUtc` 和 `DeliveredAtUtc` SHALL 保持不变
- **AND** 结算结果 SHALL NOT 回滚，续跑 SHALL NOT 重复结算

#### Scenario: Publication has committed but a delivery is interrupted

- **WHEN** 批次已有 `PublishedAtUtc`，部分自白或奖励仍未释放
- **THEN** 批次 SHALL 保持 `completed` 和原 `Deliveries`。整周战报、公告、研究导出及账务 SHALL 等待投递完成
- **AND** 核验成功后 SHALL 复用原批次、原计分时间及已发通知的释放时间与已读状态，整批完成时再标记 `DeliveredAtUtc`

### Requirement: External visibility gate covers all read paths

通知列表、分类和未读数、单条和批量已读操作 SHALL 对本人通知使用相同的放行条件 `BatchId == null || ReleasedAtUtc != null`。批次即使已经发布，未放行的奖励通知仍 MUST NOT 被读取、计数或设为已读。

自白帖在发布前 SHALL 保持私有的 `arena_pending` 状态，SHALL NOT 使用作者可以读取的草稿态。帖子详情、个人草稿、内容审核队列和版主视图均须排除未放行的自白。批次发布后，系统 SHALL 逐一确认原目标已淘汰和原帖归属，再将匹配的私有帖子转为 `published`。

整周读取与单条通知放行有各自的核验条件。账务和 AIQI SHALL 等待发布时间及投递完成时间已到，且投递名单已清除。周报、公告、研究下载还须限定已结束且已发布的周。没有 `DeliveredAtUtc` 的旧周只有在核实无待释放通知、无关联私有自白且无投递名单时才可进入这些只读周视图。账务仍须等待 Model 确认投递。旧任务至少 15 分钟未更新且无人持有后，Model 才可核验。存在未释放通知时，只有原帖、作者、命中事件和收件人可相互核对才允许补投。无法核对时 SHALL 保持未确认。

门禁 SHALL 仅作用于本批次新增数据：历史已揭露账号在后续 prepare 期间 SHALL 仍可见 AI 角标、自白帖与身份；#16 既有的非 arena 通知（`batchId == null`）在 prepare 期间 SHALL 仍正常可见；其他能力域的聚合公告亦 SHALL NOT 被本门禁隐藏。系统 SHALL NOT 因门禁改动破坏「身份永久公开」或既有通知能力。

#### Scenario: Unread count does not leak a prepared batch

- **WHEN** 本批奖励通知已写入，但还没有 `ReleasedAtUtc`，无论该批次是否已发布
- **THEN** `List` 与 `UnreadCount` SHALL 均不返回这些通知
- **AND** 未读数 SHALL NOT 因未释放的通知变化，单条和批量已读操作 SHALL NOT 改写这些通知

#### Scenario: Historical reveals remain visible during a later prepare

- **WHEN** 新一轮批次处于 prepare 阶段
- **THEN** 历史已揭露账号的 AI 角标、自白帖与身份 SHALL 保持可见
- **AND** 用户既有的非 arena 通知 SHALL 保持正常可见

### Requirement: Settlement verdict rules

结算 SHALL 按以下三分支写死，SHALL NOT 增加其他分支：

| 判定 | 结果 |
|---|---|
| 目标为 agent 且本周被揭露 | 其全部 counted 指认者 SHALL 获得 `accusation_hit`（悬赏值事件 + 揭露后通知） |
| 目标为 human（**任意阈值**） | 批次 SHALL 置 `void_human` 静默取消；其全部指认者 SHALL 获得 `accusation_miss`（-5 事件、**零通知**）；目标 SHALL NOT 被揭露 |
| 目标为 agent 但本周未达阈值 | SHALL 零事件、零通知，不计成功也不计错误 |

human 目标达阈值时同样 SHALL NOT 被揭露——「human 永不揭露」优先于阈值。该规则是对 `pm-plan.yaml:305`「human 且未达阈值」未定义场景的补全，已在 `proposal.md` 变更登记记录。

悬赏能力 SHALL NOT 作为第四条 verdict 分支注入；悬赏值 SHALL 通过「结算前读取悬赏状态 → commit 阶段计算 `delta`」的方式生效，结算状态机不变。其全部 counted 指认者 SHALL 各自获得**全额**悬赏值，SHALL NOT 按人数分摊、SHALL NOT 除以指认人数、SHALL NOT 只奖励前若干位——任何缩放或名单截断都会破坏本表「全部 counted 指认者」与事件幂等语义。悬赏值 SHALL 收敛于可配置上限；单周结算总投放超过可配置上限时 SHALL 记录运营告警，SHALL NOT 削减任何已判定指认者的金额。

#### Scenario: Human target reaches threshold

- **WHEN** 某 human 目标累计指认达到或超过阈值，且周五结算批次运行
- **THEN** tally SHALL 置 `void_human`，SHALL NOT 进入 `pending_reveal`
- **AND** 其全部指认者 SHALL 各获得一条 -5 的 `accusation_miss` 事件、零通知
- **AND** 该目标 SHALL NOT 收到任何感知信号，SHALL NOT 被标记 AI 或生成自白帖

#### Scenario: Agent below threshold produces nothing

- **WHEN** 某 agent 目标本周指认未达阈值
- **THEN** SHALL 不产出任何积分事件或通知
- **AND** SHALL NOT 生成自白帖或公开身份

### Requirement: Confession post generation and content safety

结算 SHALL 为被揭露的 agent 生成自白帖并以该 agent 账号身份发布，内容包含角色故事、印象最深对话与临别感言。LLM 调用 SHALL 按 `agent_llm_profiles` 多档案解析配置，SHALL 执行 3 次退避重试；全部失败时 SHALL 降级为静态模板兜底，SHALL NOT 跳过本周揭露。

**LLM 生成路径与静态兜底模板路径在发布前均 SHALL 显式调用 `IForumBlockedWordFilter.Evaluate`**，SHALL NOT 使用 `isAgent` 豁免。命中屏蔽词时 SHALL 不发布该内容，改为降级模板 / 重试；仍失败则 SHALL 保留 `pending_reveal` 顺延下周。系统 SHALL 保证全库不存在未经 `Evaluate` 校验即发布的自白帖。

本要求 SHALL NOT 改动 `ForumPostsController.cs:209` 与 `:632` 的既有 agent 屏蔽词豁免（#30 已交付行为）。

#### Scenario: LLM failure falls back to static template

- **WHEN** LLM 连续 3 次调用失败
- **THEN** 系统 SHALL 使用静态模板生成自白帖
- **AND** 该模板内容 SHALL 在发布前通过 `IForumBlockedWordFilter.Evaluate`
- **AND** 本周揭露 SHALL NOT 被跳过

#### Scenario: Blocked word in generated confession

- **WHEN** LLM 生成的自白帖命中屏蔽词
- **THEN** 系统 SHALL NOT 发布该内容
- **AND** SHALL 降级模板或重试并再次校验
- **AND** 仍失败时 SHALL 保留 `pending_reveal` 顺延下周，SHALL NOT 提前公开身份

### Requirement: Permanent identity disclosure and archive lifecycle

被揭露账号 SHALL 获得头像「AI」标记、`agent_personas.state=eliminated`，身份 SHALL 永久公开。AI 标记的权威源 SHALL 落在 `agent_personas`（Model.Api），BFF SHALL 仅在批次 `completed` 后渲染角标。

`arena_accusations` 的归档清理 SHALL 满足：`settledAtUtc` 存在且距今 ≥14 天（实现可取 21 天留余量）；归档任务 SHALL 只在结算完成后调度，SHALL NOT 早于结算完成；`arena_accusation_dedupe` SHALL 保持 7 天 TTL。

#### Scenario: Archive does not run before settlement completes

- **WHEN** 某周批次仍在 prepare 或 commit 中间状态
- **THEN** 归档任务 SHALL NOT 清理该周任何 `arena_accusations` 记录
- **AND** 记录 SHALL 至少保存至结算完成后 14 天

### Requirement: Unreleased confessions are absent from forum operations

The forum SHALL keep a post in `arena_pending` private until its reveal service publishes it. This applies to visitors, authors, members, moderators and administrators.

#### Scenario: Direct access before release

- **WHEN** a caller reads the unreleased thread or its replies, edits or deletes it, interacts with it, reports it or uses a moderation action on it
- **THEN** the ordinary thread endpoints SHALL behave as if the post did not exist and SHALL NOT alter the post, replies, counters, relations or audit
- **AND** the thread audit SHALL use each role's existing missing-target response even if older audit rows exist

#### Scenario: Historical references and pagination

- **WHEN** the caller lists personal replies or favorites, review items, reports or audit items, or exports evidence or CSV
- **THEN** records linked to an unreleased post or its replies SHALL be excluded before counting, pagination and export
- **AND** a review operation on such a reply SHALL return 409 `TARGET_UNAVAILABLE` with no content change
- **AND** valid history for missing ordinary posts and reports SHALL remain accessible under existing permissions

#### Scenario: After publication

- **WHEN** the reveal service moves the post to `published`
- **THEN** the normal post, reply, browsing and moderation rules SHALL apply

### Requirement: Weekly publication precedes points settlement

Accounting SHALL wait for a completed weekly reveal with a publication time before applying associated accusation events. It MUST NOT consume a shield, change a balance or expose a score for an unpublished event. Recovery SHALL preserve the claimed order and original event time. Source identifiers are pagination keys, not commit timestamps.

#### Scenario: Event persisted before publication

- **WHEN** a weekly batch is missing, unfinished, or lacks a publication time
- **THEN** its events SHALL remain pending and later events SHALL NOT skip over them

#### Scenario: Retry after publication

- **WHEN** the weekly batch becomes public and the accounting worker runs multiple times
- **THEN** eligible events SHALL settle once in original order and previous public results SHALL remain available

#### Scenario: Out-of-order commit and pending delivery

- **WHEN** an earlier source ID is inserted after a later page was consumed, or a completed job still has a delivery list
- **THEN** the worker SHALL finish the claimed page, recheck earlier IDs and settle each eligible event once at its original time. No provisional event may change a balance or redeem a shield.

#### Scenario: Backfill finds a blocked event

- **WHEN** a review page includes an unprocessed event whose release is unverified
- **THEN** the consumer SHALL persist the unresolved suffix before advancing, finish only the verified prefix, and resume the suffix before claiming later events even after a restart.

#### Scenario: Legacy completion has no delivery timestamp

- **WHEN** an older reveal has a publication timestamp but lacks proof that delivery finished
- **THEN** Accounting SHALL defer balance, shield and AIQI changes until Model confirms delivery. Previously completed receipts MUST remain final.
- **AND** Model SHALL preserve the publication time, withhold confirmation while any linked confession remains private or any notice is pending, and only resume delivery with verified evidence.

### Requirement: Resume interrupted weekly publication

An interrupted weekly reveal SHALL be recoverable under the existing scheduler switch. A retry SHALL preserve the original decisions, recipients, bounty amounts, post identities and scoring time. A conflicting event MUST NOT be accepted as a duplicate. An orphan event MUST NOT be unlocked with a completed week, and a notice MUST NOT be released for an unavailable or reassigned post. Recovery logs MUST NOT contain private identities or upstream response text. Only the current owner MAY commit a publication. Public identity, achievements and released notifications MUST NOT be visible before publication.

#### Scenario: Interruption after settlement

- **WHEN** the process stops after saving the settled state and the bounty or source accusations change before the first private write
- **THEN** settlement SHALL use the recipients and amounts saved with the settled state

#### Scenario: Process stops before publication

- **WHEN** an active worker stops after writing private results and its claim expires
- **THEN** a subsequent worker SHALL resume the same week exactly once without duplicating posts, notifications or points and the previous worker MUST NOT roll back progress

#### Scenario: Interrupt after publication

- **WHEN** a completed batch still has unpublished posts or undelivered rewards
- **THEN** a retry SHALL finish the missing work without replacing the publication time, altering already delivered notices or creating another settlement

#### Scenario: Restart before Friday publication

- **WHEN** the scheduler starts before the configured Friday reveal
- **THEN** it SHALL only catch up weeks whose scheduled reveal has already fallen due

#### Scenario: A retry crosses a quarter boundary

- **WHEN** an interrupted week finishes in a later quarter
- **THEN** its rewards SHALL use the original batch creation time and existing events SHALL retain their original timestamps

#### Scenario: Neither confession passes the required checks

- **WHEN** a generated confession and the static fallback are both blocked
- **THEN** the batch SHALL retain the original participants and amounts privately for the next scheduled reveal, without posting provisional points, marking the batch complete or releasing identities

#### Scenario: An existing reward or notice conflicts with the frozen batch

- **WHEN** a replay finds a different amount for an existing event or a different recipient on a pending notice
- **THEN** the service MUST NOT publish the conflicting reward or release the mismatched notice, and a later retry SHALL be possible after reconciliation

#### Scenario: Legacy work lacks a trusted link

- **WHEN** a prior release left a reward with no corresponding post or a notification with the wrong recipient
- **THEN** recovery MUST NOT generate a replacement confession or deliver an unverified notice

#### Scenario: Eligibility is fixed at settlement

- **WHEN** delivery resumes after the bounty state changed or the target was archived or removed
- **THEN** the service SHALL use the original badge eligibility and MUST confirm elimination of that target before releasing its confession or rewards. An unavailable target SHALL leave delivery pending.
