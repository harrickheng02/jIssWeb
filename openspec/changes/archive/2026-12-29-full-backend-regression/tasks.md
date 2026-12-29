## 1. 设计和回归

- [x] 1.1 核对五个测试项目、现有筛选器与 Docker 依赖，登记平台账本。
- [x] 1.2 先写覆盖五项目、Docker 不可用与测试失败的回归，观察失败结果。
- [x] 1.3 提供统一测试入口，更新 Actions 和依赖验证，保持三个检查名。

## 2. 验证和审查

- [x] 2.1 执行五个后端测试项目，复核 Redis、零发现和错误退出行为。
- [x] 2.2 运行前端门禁、文档工具测试和 OpenSpec 校验，记录实际结果。
- [x] 2.3 校准平台设计和流程说明，复核需求、代码、非目标及账本。

## 3. 交付

- [x] 3.1 提交后端门禁（`815b2f1`）和检出可移植性修复（`6349dd6`）。
- [x] 3.2 创建 PR，附验证证据及限制。
- [x] 3.3 核对远端三项 CI 与合并记录。
- [ ] 3.3a 核对独立评审通过记录。
- [x] 3.4 归档 OpenSpec、同步平台账本并核对 pm-plan / Issue 影响（无产品范围变化）。

## 2026-12-27 本地证据

- `node --test scripts/workflow/test-backend.test.mjs`：入口未实现时 3 项失败，完成后 3/3 通过，验证项目覆盖、拒绝筛选参数、Docker 与各个项目失败状态传播。
- 使用 Debian archive keyring 和 sqv 验证 bullseye InRelease，再用 Release 校验 main/binary-amd64/Packages.xz，确认其中 libssl1.1 的 SHA-256 与实际 HTTPS 下载结果一致。错误包摘要模拟在解包前退出 1。
- `actionlint .github/workflows/ci.yml`（1.7.9）通过。对照上游三个 Action 的版本标签与 action.yml，均为 node24 运行时。比较 YAML 确认三个检查名和触发条件均未改变。
- `dotnet test backend/tests/JIssWeb.Model.Api.Tests --no-build --filter FullyQualifiedName~JWCI_ZEROMATCH -- RunConfiguration.TreatNoTestsAsError=true` 无匹配测试，按预期退出 1。同命令改为筛选 `RateLimitRedisIntegrationTests`，Docker 实例测试独立复查 4/4 通过，不重复计入总数。
- Node 24.22.3 下执行 `npm ci`、`npx vue-tsc --noEmit -p tsconfig.json`、`npx vitest run`、`npm run build`，全部成功，Vitest 23 个文件 120/120，保留原有大分块提示。
- `dotnet build backend/src/JIssWeb.sln -m:2 --nologo --artifacts-path <独立输出目录>` 成功，0 警告、0 错误。另运行 `npm run workflow:check`、`npm run workflow:test`、`openspec validate full-backend-regression --strict`，文档一致性通过，文档工具测试 7/7，增量规范有效。
- 提取 ci.yml 后端 run 块并在本地 Bash 执行，移除宿主 LD_LIBRARY_PATH 以单独验证临时库。2026-12-27 03:39:15–03:42:08 UTC，五个项目依次通过 Model 542、User 48、Report 55、Accounting 28、BFF 24，共 697/697，0 失败、0 跳过。实际 GitHub 托管 runner 结果待 PR 复核。
- 补充核验：基于 `38a8fe7` 的独立检出中，`git submodule status` 与 `git submodule foreach --recursive true` 均因缺少映射退出 128；取消跟踪两个无映射 gitlink 后均退出 0。验证 DotRush 和 .NET 解决方案配置指向同一可解析的工作区相对路径。

## 2026-12-29 归档核对

[PR #67](https://github.com/harrickheng02/jIssWeb/pull/67) 已合并至 `master`（`bc753f4`），GitHub 检查通过 3/3。未查到独立评审通过记录，保留该项待核实。已核对规划，无需变更产品事项状态。
