## 施工

- [x] 1. 为 Model.Api 添加 Mongo 集成回归并记录修复前结果。
- [x] 2. 实现配置、排序、稳定分页、错误处理，必要时在此变更反向修订设计和增量。
- [x] 3. 跑定向、关联测试和实际 HTTP，更新 forum 设计与账本证据。
- [x] 4. change-review、严格校验与工作流检查。
- [x] 5. 提交。
- [x] 6. 创建 PR。
- [x] 7. CI 门禁通过。
- [x] 8. 合并 master。
- [x] 9. 归档、同步现行规范和账本。
- [x] 10. 核对 #6 报表及 #9 前端的交付事实后同步 pm-plan 与 Issue，不单独提前关闭。

## 验证证据

### 2026-12-27

- 先加 `ForumPostsTrendingTests`。执行 `dotnet test backend/tests/JIssWeb.Model.Api.Tests --filter FullyQualifiedName~ForumPostsTrendingTests`，初版 15 项中 14 项失败（trending 返回 400、配置未验证、同时间顺序不稳定），1 项既有非法值检查通过。实现后 15/15 通过。再增全零权重、缺字段及负数、超大页偏移回归，共 18 项。
- `dotnet test backend/tests/JIssWeb.Model.Api.Tests --filter 'FullyQualifiedName~ForumPostsTrendingTests|FullyQualifiedName~ForumPostsSearchTests|FullyQualifiedName~ForumPostsSearchStickySortTests|FullyQualifiedName~ForumPostsFeaturedFeedTests|FullyQualifiedName~ContentModerationVisibilityTests'` 通过 55/55。`dotnet build backend/src/JIssWeb.sln -m:2` 0 警告、0 错误。Model 原 CI 过滤器追加 `FullyQualifiedName~ForumPostsTrendingTests` 通过 294/294，无跳过。两个测试集有重叠。
- 独立 MongoDB 4.4.4 和 Model.Api 回环 HTTP 测试用 6 条已发布帖子和 1 条草稿，默认、空白、热度、趋势、搜索、精选、翻页、错误共 20/20。重启指定 `Forum__Trending__HalfLifeHours=1`，趋势顺序由 STACBD 变为 STACDB，hot 保持 STACBD，2/2。测试进程已退出。
- 复核可见性过滤先于计算和分页，热榜未引入用户身份或额外 DTO 字段，未改报表与 UI。实现中发现大页码偏移溢出，已同步 400 验收场景。未注入数据库超时、未跑历史外部依赖套件或生产量级压测。
- `openspec validate add-forum-trending-ranking --strict --no-interactive`、`npm run workflow:check` 均通过。前端和报表由独立变更验收。

## 交付复核

- 2026-12-27 [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并至 master（`38c692c`）。[三项 CI](https://github.com/harrickheng02/jIssWeb/actions/runs/52049691354) 全部成功。整合后本地 Model 筛选 313、User 48、Report 55、Vitest 120、工作流 7 项通过。
- 归档后检查现行规范 72/72 通过。产品规划与远端核对完成，#6 和 #9 已关闭，#18 已登记审计修复并保持开放。
