## 1. 实现与验证

- [x] 1.1 用真实 HTTP 与 MongoDB 复现作者筛选、定位、收藏可见性和非公开互动缺口。
- [x] 1.2 实现作者内容筛选、原帖信息、稳定分页、身份隔离与不缓存。
- [x] 1.3 修正收藏排序、可见总数与公开互动范围，复测重复提交、临时下架和恢复。
- [x] 1.4 完成个人中心三页的状态筛选、定位、会话切换、末页回退及重试。
- [x] 1.5 复用详情与卡片互动，覆盖取消确认、失败回滚、并发与跨会话回执。
- [x] 1.6 通过隔离双账号浏览器流程复测待审定位、公开互动、收藏顺序和窄屏。
- [x] 1.7 复测提交途中下架、交错计数、写入异常与重复提交，核对稳定排序索引和本机时间精度。
- [x] 1.8 执行 change-review、完整回归、前后端构建及流程检查，记录验证命令与结果，更新设计与账本。

## 交付评审修正（2026-12-29）

- [x] 验证并发取消收藏遇到下架时分别恢复原关系与时间。

已运行 `PersonalForumListTests`。两个独立客户端在提交计数前依次暂停，再将帖子转为待审，核对增加、取消两种操作的关系、时间和计数。

复审用 `Disappearance_after_count_commit_keeps_relations_and_totals_consistent` 在计数写入后、读取快照前下架，核对点赞与收藏两种关系的新增、撤销和实际计数。相关论坛测试 104 项通过。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 提交 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 及验证证据。
- [x] 2.3 核对 CI 和评审结果。
- [x] 2.4 合并至 master。
- [x] 2.5 合并后归档、更新现行规范与账本，核对 pm-plan 和 Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

- 逐项复核[个人中心规范](../../../specs/forum-personal-center/spec.md)与[状态和定位增量](./specs/forum-personal-center/spec.md)。[个人接口](../../../../backend/src/JIssWeb.Model.Api/Controllers/ForumMeController.cs)只从当前登录身份取作者。先排除越权与未揭露内容，再计算页数。可访问原帖的标题按页批量查询。普通不可访问原帖只保留本人回复，不展示标题和入口。
- 复核[点赞收藏规范](../../../specs/forum-post-like-favorite/spec.md)与[可见性及互动增量](./specs/forum-post-like-favorite/spec.md)。[互动服务](../../../../backend/src/JIssWeb.Model.Api/Services/ForumEngagementService.cs)按收藏时间和关系编号倒序，先剔除不可见项，再统计和分页。只读列表不改变关系、收藏时间或浏览量。交错的计数写入按互动类型分开处理。写入期间转入复审或下架，撤回本次变更。
- [列表](../../../../frontend/src/composables/usePersonalContentPage.ts)区分加载中、不同筛选下的空结果、无效地址和可重试的失败。只有本人帖子和回复的全部首页合入本机内容。按实际时刻合并，保留服务端同刻顺序。列表和[详情](../../../../frontend/src/views/PostDetailView.vue)复用[公开互动](../../../../frontend/src/components/forum/ForumEngagementButtons.vue)。按钮独立预览，取消收藏确认后重查，末页失效时回退。
- 按[论坛设计](../../../../docs/modules/forum/design.md)和[前端设计](../../../../docs/modules/frontend/design.md)复核授权、缓存、索引、回执顺序与窄屏操作。没有改动审核决策、通知已读、积分、公开列表的排序规则或本机上传策略。保留进行中状态，交付后再同步现行规范。

## 验证证据（2026-12-29，本机 Windows）

| 范围 | 命令或回归落点 | 结果 |
| --- | --- | --- |
| HTTP、MongoDB 与并发 | [PersonalForumListTests.cs](../../../../backend/tests/JIssWeb.Model.Api.Tests/PersonalForumListTests.cs)，在 Model.Api.Tests 用 `dotnet test --filter` 连同 ForumMeEndpoints、ForumMeDrafts、ArenaPrivateHistory、ArenaPrivateForumAccess 和 ArenaSkillHttp 执行 | 首轮在 23 项中复现 21 项失败。最终新增 38 项，关联回归共 113 项通过。覆盖状态和身份隔离、标题可见性、收藏顺序、404 无副作用、页码溢出、缓存、重复提交和原帖恢复。MongoDB 带索引提示的 explain 确认三类排序都有可用索引 |
| 交错请求与失败 | 同一临时库中用两条独立连接，在发送写命令前切换顺序，另行模拟写入超时 | 复现两次收藏只计一次、先取消后写入计数、操作中转入复审和写入前下架。修复后新计数不被旧请求覆盖。新增与取消两种操作写入失败均恢复原关系、清除标记，重试成功 |
| 页面与接口 | 在 frontend 运行 `npm test -- src/views/me/personalContent.test.ts src/api/personalContent.test.ts src/views/postDetailNavigation.test.ts` | 初始新增场景共 27 项失败。补齐[个人列表](../../../../frontend/src/views/me/personalContent.test.ts)、[接口](../../../../frontend/src/api/personalContent.test.ts)与[详情](../../../../frontend/src/views/postDetailNavigation.test.ts)后 96 项通过。覆盖返回筛选页、本机楼层、旧会话、快速点击、跨字段回执与刷新、末页回退、毫秒排序和编辑后待审 |
| 后端构建 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo`，Model.Api 执行 `dotnet publish --no-restore -c Release` 到临时目录 | 0 警告、0 错误，Release 发布构建通过 |
| 后端全量 | Git Bash 执行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh` | Model 886、User 92、Report 57、Accounting 62、BFF 34，共 1,131 项通过，0 跳过，含真实 Redis 集成及一万帖、十万帖基准 |
| 前端全量 | 在 frontend 运行 `npm test -- --maxWorkers=4` 及 `npx vue-tsc --noEmit -p tsconfig.json`、`npx vue-tsc --noEmit -p tsconfig.app.json` | 48 个文件共 504 项通过，0 跳过，两套类型检查通过 |
| 生产构建 | 在 frontend 运行 `npm run build -- --manifest` 和 `node ../scripts/workflow/measure-home.mjs dist` | 首页 27 个 JS 和 5 个 CSS 的 gzip 合计 302,534 字节 |
| 双账号 Chromium | `npm test --prefix scripts/e2e`，[个人中心场景](../../../../scripts/e2e/personal.mjs) | 38 个检查点通过。读者筛选并高亮待审楼层，后退恢复状态。管理员只见本人列表。320 像素下核对详情点赞和收藏、刷新保留、末页最后一条取消、重新公开后恢复原收藏顺序 |
| 工作流 | `openspec validate improve-personal-forum-lists --strict`、`openspec validate --all --strict`、`npm run workflow:check`、`npm run workflow:test` 和后端运行器、镜像、隔离栈、里程碑脚本测试 | 严格校验 78 项通过，7 个模块、6 个进行中变更通过账本校验。流程与脚本测试分别 11 项、24 项通过 |

## 覆盖边界

浏览器测试仅启动本地隔离的七个服务、临时 MongoDB 和 Redis，使用两个合成账号与模拟审核数据。未连接生产数据、外部邮件或模型。受控的交错请求与超时测试不能覆盖主机突然断电或持续的数据库故障。单节点跨集合写入有时间间隔，异常恢复和回退见[设计说明](./design.md#risks-and-rollback)。本次只做本地开发和验收，未提交、推送、创建 PR 或部署。
