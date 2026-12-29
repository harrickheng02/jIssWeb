## 1. 实施与验证

- [x] 1.1 以本地回归验证签发、认证、范围选择和治理接口的现有偏差。
- [x] 1.2 修正 User 版主签发、公共认证和 Model 范围解析。
- [x] 1.3 覆盖登录与续期、空范围、非法类型、名册优先级、审计列表、CSV 与写操作。
- [x] 1.4 运行五个后端项目，复核双账号浏览器、工作流与严格规范。
- [x] 1.5 核对角色和自有内容边界，更新 identity、platform 与 forum 的设计、账本。

### 定向验证

- 独立签发、共享范围解析与 Model 授权初测分别出现 2、18、14 项失败。新增角色格式组复现 7 项失败。修正后 `dotnet test backend/tests/JIssWeb.User.Api.Tests --filter "FullyQualifiedName~ForumBoardIdsClaimTests|FullyQualifiedName~AgentAccountTests"` 通过 53 项。基础范围组还以临时测试项目验证了 IdentityModel 7.1.2 和 8.17.0，各 31 项通过。
- `dotnet test backend/tests/JIssWeb.Model.Api.Tests --filter "FullyQualifiedName~Moderator_scope_precedence"` 初次 3/6 失败。审计返回两块而非一块，两个受保护写操作未被拒绝。修正后发现测试置顶操作影响原列表断言，改为独立 Mongo2Go 夹具。合跑写入、授权、审计、置顶、屏蔽词、删除和角色共 67 项通过。保留管理员与自有内容既有边界。

### 全量验证

- 解决方案和 Report 测试项目构建 0 警告、0 错误。启用十万帖基准的 `JISS_TRENDING_BENCH=1 bash scripts/workflow/test-backend.sh` 通过 Model 568、User 92、Report 55、Accounting 28、BFF 34，合计 777 项。
- `CHROMIUM_PATH=/usr/bin/chromium node scripts/e2e/forum.mjs` 七服务双账号通过，包含管理员登录和恢复会话、复核与导出审计、退出。严格规范 83/83，工作流测试 7 项、离线 24 项、actionlint 和文档检查通过。

## 2. 交付

- [x] 2.1 提交并创建 PR。
- [x] 2.2 四项检查通过后合并。
- [x] 2.3 归档、同步规范与账本，核对规划和长期治理项。

## 2026-12-29 归档核对

[PR #76](https://github.com/harrickheng02/jIssWeb/pull/76) 已合并至 `master`（`75d0316`），GitHub 检查通过 4/4。已补录本地规划，[长期事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18) 保持开放，未推送远端。
