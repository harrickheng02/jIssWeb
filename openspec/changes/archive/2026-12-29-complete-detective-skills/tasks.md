## 1. 实现与回归

- [x] 1.1 用真实结算字段和库存格式复现，验证个人库存、明细与并发购买。
- [x] 1.2 行为扫描与质询按次核销，验证父帖可见性、审核和并发。
- [x] 1.3 核对质询通知、审核放行、调度的优先级、回应及失败路径。
- [x] 1.4 完成商店、帖子和回复入口、积分页，覆盖会话、失效和重试。
- [x] 1.5 核验新旧奖励通知的隐私和实际金额，测试扫描后主动匿名标记的确认、取消和会话隔离。
- [x] 1.6 复现并发购买、月度扣减和热身包发放，校验实际余额和逐笔流水，补齐通知恢复验证。
- [x] 1.7 核对零余额引导、手动目标、库存刷新失败、异常回执和二次质询，补齐页面回归。
- [x] 1.8 复现结算中断、积压跨批与并发重放，验证补记流水、护盾去重及旧版记录兼容。
- [x] 1.9 补齐质询对象的私有期限提示和回复入口，验证公开、待审、过期和切换账号。
- [x] 1.10 校准账号菜单，补首次使用引导和免购买的显式匿名标记入口。
- [x] 1.11 隔离高并发下超过时窗的测试，保留原 60 秒限流窗口和第三次请求的断言。
- [x] 1.12 再次验收隔离双账号浏览器流程，运行构建、受影响项目及流程检查。
- [x] 1.13 完成 change-review，同步修订设计、delta 规格、账本并登记验证命令和结果。

## 交付评审修正（2026-12-29）

- [x] 核对淘汰确认、跨周恢复的徽章资格和待投递状态。

已运行 `ArenaAiqiBatchTests`、`ArenaPointsConsumerTests`、`ArenaPointsDecayTests`、`HallOfTuringServiceTests` 与 `ArenaDashboardServiceIntegrationTests`。验证发布中断时无指标或扣盾、迟到修正只有一份指标且不重复发热身包。

复审用 `Recovery_only_certifies_completed_legacy_weeks_without_private_work` 区分正常旧周、空周、私有自白和未发回执。账务等待 Model 核实投递。周揭露和公告 47 项通过。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 创建 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 并附验证证据。
- [x] 2.3 核对 CI 与评审。
- [x] 2.4 合并到 master。
- [x] 2.5 合并后归档、同步主规范和账本，核对 pm-plan 及 Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 变更核对

- 账务对照真实 BSON、余额、明细、库存和跨服务调用。原始时间字段、误判护盾、按次核销、月度扣减、热身包资格及中断后补账均有复现用例。沿用已归档的价格、奖惩与事件格式。
- 论坛对照发布、待审、拒绝、锁定、本人回复及过期路径。质询通过后仅通知被提问者，失败重试不重复通知。调度保持原有开关、配额和人设约束。奖励只读本人已释放的通知及对应命中事件。旧质询和旧通知也有覆盖。
- 页面覆盖首次使用、确认与取消、会话切换、异常回执和迟到响应。扫描与匿名标记各自独立。未把目标放入技能页地址、个人流水或公开质询回执。收件人可见的期限和状态不进入公开帖子列表。
- 检查发现的积分消费中断、质询通知恢复、旧版身份泄露、零余额引导和私人回应状态已反向修订到本变更的 [设计](./design.md) 和 delta 规格。四个业务模块及平台测试的设计与账本随本地实现更新。归档前不改本变更对应的现行规范或交付状态。

## 本地验证（2026-12-29，Windows）

| 范围 | 命令与证据 | 结果 |
| --- | --- | --- |
| 解决方案 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo` | 0 警告、0 错误 |
| 含性能基准的完整后端 | Git Bash 运行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh`，保留真实 Redis 和十万帖 MongoDB 基准 | Model 803、User 92、Report 57、Accounting 46、BFF 34。共 1,032 项，0 失败、0 跳过 |
| 中断与重放 | [账务消费](../../../../backend/tests/JIssWeb.Accounting.Api.Tests/ArenaPointsConsumerTests.cs)、[并发购买](../../../../backend/tests/JIssWeb.Accounting.Api.Tests/ArenaPointsApiTests.cs) | 拒写后恢复，旧事件不重记，201 条跨批处理。余额 300 分时并发购买 20 次扫描，只有 10 次成功 |
| 发布与读取 | [质询接口](../../../../backend/tests/JIssWeb.Model.Api.Tests/ArenaSkillHttpTests.cs)、[调度选择](../../../../backend/tests/JIssWeb.Model.Api.Tests/AgentInquiryTests.cs) | 收件人与普通读者、管理员隔离。未公开内容不参与扫描或优先回复。奖励通知与读取门禁一致 |
| Release 包 | 为 Model.Api 和 Accounting.Api 分别运行 `dotnet publish -c Release --no-restore`，输出到本机临时目录 | 均成功，模型服务产物含离线分词库 |
| 前端 | 在 frontend 运行 `npm test -- --maxWorkers=4`、`npx vue-tsc --noEmit -p tsconfig.json` 与 `npx vue-tsc --noEmit -p tsconfig.app.json` | 42 个文件共 400 项通过，0 跳过。两项类型检查通过 |
| 前端生产构建 | 使用 CI 的本地端口环境变量执行 `npm run build -- --manifest` 和 `node ../scripts/workflow/measure-home.mjs dist` | 首页 JS 和 CSS 共 28 个资源，合计 gzip 301,378 字节 |
| 双账号浏览器 | `npm test --prefix scripts/e2e`，见[业务验收脚本](../../../../scripts/e2e/skills.mjs) | 300 分购入两次扫描、一份护盾和一次质询后为 110 分。两次误判后 105 分，剩一次扫描，明细 11 条。收件人仅见一条通知，定位回复框并回复后刷新仍为已回应。头像菜单及零库存引导可达 |
| 离线验证 | `node --test scripts/workflow/test-backend.test.mjs scripts/workflow/pull-test-images.test.mjs scripts/e2e/stack.test.mjs scripts/github-sync/milestones.test.mjs` | 24 项通过。修复 Windows 不能启动固定路径 /bin/bash 的测试，镜像及远端接口使用离线替身 |
| 流程与规范 | `npm run workflow:check`、`npm run workflow:test`、`openspec validate complete-detective-skills --strict`、`openspec validate --all --strict`、`git diff --check` | 7 个模块、2 个活动变更。流程测试 11 项、严格校验 74 项均通过，差异空白检查通过 |

原全量运行出现过并发启动过多 Mongo2Go 实例、搜索限流测试跨过 60 秒窗口的失败。单独复测和隔离后全量通过。Model 测试采用与 BFF 相同的 xUnit 2.9.2 和适配器 2.8.2，限制并行测试集合并隔离计时用例，未降低业务限流要求或删除用例。最后一次完整后端使用系统默认的处理器数量，运行结束后本机 mongod 进程数恢复到运行前。

浏览器只在本机新建隔离库、临时服务和合成账号。没有触发真实周五结算、外部智能体、真实邮件或生产部署。已完成的历史异常记录未自动回填。商店手动指定对象时不校验账号是否存在。购买、发帖或定时任务发生未知写入结果时需要对账，详见[设计](./design.md)。
