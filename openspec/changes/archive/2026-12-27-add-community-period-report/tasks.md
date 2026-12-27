## 1. 提案与实现

- [x] 1.1 核对 #6、现有周报、授权和查询索引，登记 reporting 账本。
- [x] 1.2 用 Mongo2Go 和真实 JWT 编写失败回归，覆盖权限、时间边界、空集、状态、只读和分类。
- [x] 1.3 在 Report.Api 实现有界查询和管理员授权，保留周报行为。

## 2. 审查与验证

- [x] 2.1 执行 Report 测试、解决方案构建及隔离网关验证。
- [x] 2.2 按 delta 审查范围，更新设计与账本，执行 OpenSpec 和文档校验。

## 3. 交付

- [x] 3.1 提交变更并发起 PR。
- [x] 3.2 核对必需 CI 与评审，通过后合并到 master。
- [x] 3.3 归档 change，同步现行规范和账本。核对 #6 其他验收项后再同步 pm-plan 和 Issue。

## 本地验证记录（2026-12-27）

- `dotnet test backend/tests/JIssWeb.Report.Api.Tests --filter FullyQualifiedName~CommunityPeriodReportTests` 在路由实现前 13/13 失败（全部 HTTP 404）。随后 `dotnet test backend/tests/JIssWeb.Report.Api.Tests --no-restore -m:2 --nologo` 55/55 通过，无跳过。覆盖真实 JWT、角色拒绝、重复/缺失参数、UTC 毫秒与 31 天边界、草稿/待审/删除过滤、重复映射、空集合与前后集合快照。
- `dotnet build backend/src/JIssWeb.sln -m:2 --nologo` 成功，0 警告、0 错误。
- 随机回环端口启动隔离 MongoDB、Report.Api 与 YARP Gateway，配置 report-service 指向测试服务，使用临时签名 JWT 请求 `/api/report/community/posts`，6/6 通过。匿名 401，会员/版主各 403，管理员查询 2026 年 1 月返回总数 2（AI、人类各 1，草稿/删除/待审各 1 已排除），空区间返回 200 和空数组，超长区间 400。已清理临时进程与数据库。
- `openspec validate add-community-period-report --strict`、`npm run workflow:check`、`git diff --cached --check` 通过。未改界面，未做浏览器验收。未进行生产数据规模的性能验证。

## 交付复核

- 2026-12-27 [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并至 master（`38c692c`）。[三项 CI](https://github.com/harrickheng02/jIssWeb/actions/runs/52049691354) 全部成功。整合后本地 Model 筛选 313、User 48、Report 55、Vitest 120、工作流 7 项通过。
- 归档后检查现行规范 72/72 通过。产品规划与远端核对完成，#6 和 #9 已关闭，#18 已登记审计修复并保持开放。
