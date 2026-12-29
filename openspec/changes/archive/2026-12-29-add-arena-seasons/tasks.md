## 1. 实现与验证

- [x] 1.1 先以 MongoDB 积分消费测试复现周任务未公开就能入账、提前耗盾的问题，再验证顺序、幂等和中断续跑。
- [x] 1.2 先写月、季查询回归，再实现登录接口和匿名同分榜，覆盖时间边界、真实收支、隐私与越界输入。
- [x] 1.3 实现过季归档和迟到补记，以真实 MongoDB 验证跨年、并发、失败恢复、重放和余额不变。
- [x] 1.4 接入个人中心与积分页，验证周期选择、季度明细、榜单、无记录、失败重试与会话切换。
- [x] 1.5 在隔离环境用双账号验收揭露、跨期、归档、窄屏操作、隐私和真实路由。
- [x] 1.6 复现周揭露写入中断与重复领取，冻结批次、幂等续跑，验证发布前身份与奖励隔离。
- [x] 1.7 验证发布后投递中断、过期领取、旧任务保护及按开关自动恢复，核对并发与原投递时间。
- [x] 1.8 完成本地 change-review，按发现的缺口反向修订设计和增量，运行全量回归与构建，核对账本、记录命令和结果。

## 交付评审修正（2026-12-29）

- [x] 验证小编号迟到结算、原季度入账、月度衰减时间戳及 AIQI 未公开周隔离。

已运行 `ArenaPointsConsumerTests`、`ArenaSeasonArchiveTests`、`ArenaRevealPipelineTests` 和 `ArenaBountyIntegrationTests`。覆盖新周先入账、旧游标前超过一页的漏项、并发停顿、归档人设和跨周悬赏。

复审补测 `Unpublished_late_miss_must_block_later_credits_across_restarts`。有无已放行前缀两种情况均覆盖。零余额先遇未公开的误判，再有 50 分奖励，重启后仍等待原周。放行后余额为 50。消费及 AIQI 的 41 项回归连续通过 8 轮。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 提交 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 及验证证据。
- [x] 2.3 核对 CI 和评审结果。
- [x] 2.4 合并至 master。
- [x] 2.5 合并后归档、同步现行规范与账本，核对 pm-plan 和 Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

2026-12-29（Asia/Shanghai）按当前工作区检查。对照[赛季](./specs/arena-seasons/spec.md)、[周揭露增量](./specs/arena-weekly-reveal/spec.md)、[个人中心](./specs/forum-personal-center/spec.md)和[现行周揭露约定](../../../specs/arena-weekly-reveal/spec.md)，结论如下。

- 用户确认季度归档、次季从零计分、可消费余额保留。采用账务原有的 UTC 自然月和季度。仅按非零命中、误判流水记分。保留月度衰减、余额下限、护盾、技能订单及库存原有规则。未参赛的本季显示 0 分且无名次，有真实收支的净零分照常排名。
- 原先假定积分事件已经公开。测试发现未完成周的事件会让应为 50 的余额提前变成 200，还可能核销护盾。改为核对批次状态与发布时间，遇到首个未公开事件暂停，保留后续顺序。旧任务无从核对时不能擅自补发。
- 只等待周任务发布会让中断的批次一直阻塞后续事件。补齐过期接管和发布后恢复。周五按配置的本地时区触发，账务按 UTC 归期。新任务在进入 settled 时一并锁定名单、金额与自白帖编号。实测中断后不再按后来变化的悬赏计分。批量判定与指认读取各一次，同分榜只返回人数、分数和名次。
- 发布前检查自白、原指认和整周事件。备用模板也被屏蔽时按原周规则顺延，保留同一批次和原始计分时间。重复事件金额、原帖归属或收件人无法核实时保留待核对记录。发布后的补投不改变原发布时间和已读状态。生成失败、缺少档案两条路径均验证日志不含账号和上游原文。
- 季度归档不能依赖全批写入均成功。通过 MongoDB 校验器中断归档后，查询按原流水汇总，补齐后重新采用归档。修正首次实现 MongoDB 合并时保留旧行的表达式，重复运行不会覆盖笔数更多的记录。榜单的全部身份字段在数据库分组时移除，仅本人可见自己的分月战绩。
- 不变更生产开关，不主动揭露幸存者，不推断历史缺失流水。真实用户数据、生产负载和线上调度尚未验证。旧周任务、原帖或奖励归属缺失时需核对原始材料，不能直接跳过账务位点。

## 验证记录

2026-12-29（Asia/Shanghai），Windows 当前工作区。以下结果来自本地命令输出，未提交、未执行远端 CI。

### 先复现再修复

- 在 `backend/tests/JIssWeb.Accounting.Api.Tests` 使用 `dotnet test --filter` 运行 `ArenaPointsConsumerTests`、`ArenaSeasonApiTests`、`ArenaSeasonArchiveTests`。先复现 4 个提前消费失败和 4 个赛季接口未实现的 404。归档测试初次编译缺少服务，随后真实 MongoDB 暴露合并表达式错误，修复后查询和归档 6 项通过。测试覆盖季末前后 1 毫秒、跨年、部分写入、重跑、迟到和账本库存不变。
- 在 `frontend` 运行 `npx vitest run src/views/me/MeSeasonsView.test.ts`。最初缺少页面，选月和跨年显示 0 分分别新增失败用例。覆盖固定季度链接、动态跨期、无名次、净零、负分、错误重试、切换账号和过期请求。
- 在 `backend/tests/JIssWeb.Model.Api.Tests` 验证 [中断续跑](../../../../backend/tests/JIssWeb.Model.Api.Tests/ArenaRevealRecoveryTests.cs)、[发布与投递一致性](../../../../backend/tests/JIssWeb.Model.Api.Tests/ArenaRevealIntegrityTests.cs)、[日志隐私](../../../../backend/tests/JIssWeb.Model.Api.Tests/ArenaConfessionPrivacyTests.cs)。先复现重复领取、提前公开、投递中断、旧记录错误关联、拦截后漏记及更换悬赏等失败。最终定向筛选 `ArenaReveal|ArenaConfessionPrivacyTests|ArenaContentModerationTests|ArenaBounty|ArenaAccusation|ArenaVisibility|ArenaInquiry`，各项加 `FullyQualifiedName~`。
- 定向回归曾在 Mongo2Go 清理集合时出现连接强制断开，随后 21 项失败。相同代码连续 4 次复跑均通过。将使用 `collMod` 注入故障的集合与其他临时库的生命周期隔离，保留用例内部多实例并发。隔离后连续 3 次各 89 项通过，无跳过。未确认首次连接中断的外部原因。
- 首两次浏览器联跑分别发现反复整页导航触发令牌接口 429，及读者在举报操作完成后进入赛季页超时。改用站内导航、月份选择和前进后退，在读者回复后验证赛季。保留服务端限流和对异常响应的断言。

### 完整回归

| 验证范围 | 本地命令和实测结果 |
| --- | --- |
| .NET 构建 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo` 通过，0 警告、0 错误。对 Model.Api 和 Accounting.Api 分别执行 `dotnet publish --no-restore -c Release -m:2 -o <独立临时目录>` 均成功。 |
| 后端五项目 | Git Bash 执行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh`，使用 Docker Redis，含十万帖基准。Model 968、User 92、Report 57、Accounting 72、Frontend.Bff 34，合计 1,223 项通过，0 失败、0 跳过。 |
| Vue | 在 `frontend` 执行 `npx vitest run src/views/me/MeSeasonsView.test.ts src/views/skillShop.test.ts` 通过 42 项。`npm test -- --maxWorkers=4` 通过 51 个文件的 575 项。分别对 `tsconfig.app.json` 和 `tsconfig.json` 执行 `npx vue-tsc --noEmit -p <配置文件>`，均成功。 |
| 前端生产构建 | 使用本地测试端口，执行 `npm run build -- --manifest` 和 `node ../scripts/workflow/measure-home.mjs dist`。首页 JS、CSS 共 32 个资源，合计 gzip 303,198 字节。 |
| 浏览器 | `npm test --prefix scripts/e2e`，两个隔离栈共 51 个检查点。首个栈验证[实际收支、匿名并列、320 像素回看和跨季补发](../../../../scripts/e2e/seasons.mjs)。第二个栈[从过期周任务恢复](../../../../scripts/e2e/settlement.mjs)，生产服务代码生成 1 篇自白、3 条通知、3 笔各 50 分的原期流水。390 像素页面中旧季 3 人并列第一，新季 0 分、无名次。 |
| 规格与工作流 | `openspec validate add-arena-seasons --strict` 和 `openspec validate --all --strict` 通过，全部 80 项成功。`npm run workflow:check` 通过 7 个模块、8 个进行中变更。`npm run workflow:test` 通过 11 项。`node --test scripts/workflow/test-backend.test.mjs scripts/workflow/pull-test-images.test.mjs scripts/e2e/stack.test.mjs scripts/github-sync/milestones.test.mjs` 通过 24 项。 |
| 文件检查 | `git diff --check`、`git diff --cached --check` 和本轮文件及未跟踪文本的行尾、末行换行与编码检查通过。 |

浏览器采用本机 HTTP、合成账号和新建的临时 MongoDB、Redis，不接入实际邮件、模型服务和生产数据。此前工作区已有其他进行中变更，上述结果对应组合工作区。交付与归档项仍待执行。
