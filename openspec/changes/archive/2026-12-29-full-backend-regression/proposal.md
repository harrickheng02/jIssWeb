## Why

PR #64 已隔离论坛写入测试。原门禁按类名只选 371 项 Model 测试，仍漏掉真实 Redis、Accounting 和 BFF。旧版 Actions 使用 Node 20，Mongo2Go 所需的旧库通过跳过软件源认证的方式安装。

## What Changes

- 保留三个现有检查名。新增可在本地和 Actions 复用的后端测试入口，无筛选执行五个项目并检查 Docker。
- 升级 Actions 到 Node 24 运行时，改用 HTTPS、固定摘要和独立目录提供 Mongo2Go 所需兼容库。
- 取消跟踪两个无子模块映射的本地工作树链接，并让 DotRush 使用仓库相对路径。
- 为任务范围和错误传播增加回归测试，更新流程说明、platform 的 design.md 与 ledger.md。

## Capabilities

### Modified Capabilities

- `development-workflow`：增加后端完整项目覆盖、可验证依赖和失败处理要求。

## 非目标

不改变业务行为、已有测试断言、分支保护规则、容器部署或浏览器验收范围。不操作共享账号、外部数据库和产品 Issue。

## Impact

GitHub Actions 的后端检查需要可用的 Docker 守护进程，首次执行需拉取 Testcontainers 的 Redis 与 Ryuk 镜像。前端与文档检查保留原有任务。
