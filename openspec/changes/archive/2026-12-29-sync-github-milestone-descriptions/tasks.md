## 1. 设计和实现

- [x] 1.1 核对两端 CLI、现行规范和平台缺口，登记进行中并提出双端契约。
- [x] 1.2 先运行离线回归，记录失败情形。
- [x] 1.3 实现 GitHub 差异更新并复测，保留 Gitee 兼容。
- [x] 1.4 change-review，核对设计、delta、测试和平台账本，记录反向修订。
- [x] 1.5 执行严格规范验证、工作流检查和回归套件。
- [x] 1.6 在 workflow-docs 增加规划同步离线回归，检查脚本路径、权限和失败传播。

## 2. 交付

- [x] 2.1 提交变更 `9cefafd`。
- [x] 2.2 创建 PR。
- [x] 2.3 确认必需 CI 通过。
- [x] 2.4 合并至 master。
- [x] 2.5 归档并同步 github-pm-sync 现行规范，同时校准旧标题和占位 Purpose。
- [x] 2.6 平台账本移入已交付并补证据。
- [x] 2.7 核实 pm-plan 和 Issue 同步范围。本工程工具变更无独立产品条目。

## 验证记录

- 2026-12-27 在基线 `38a8fe7` 上先运行 `node --test scripts/github-sync/milestones.test.mjs`，3 通过、9 失败。混合计划仅发出 Issue PATCH，缺少里程碑 PATCH。仅含里程碑的计划还访问了标签接口。
- 复核时增加后续分页失败、错误引用和创建缺少编号的回归，并加入异常描述反例。首次扩展运行 14/15，拒绝异常远端描述后 15/15。
- `npm ci --prefix scripts/github-sync --offline --no-fund --no-audit` 使用缓存安装锁定依赖。Node 24.22.3 下 `node --test scripts/github-sync/milestones.test.mjs` 15 通过，0 失败、0 跳过。逐文件 `node --check` 通过，纯 JS 脚本无构建步骤。
- `openspec validate sync-github-milestone-descriptions --strict --no-interactive`、`npm run workflow:check` 通过，`npm run workflow:test` 7/7。
- change-review 核对双端认证、预览、里程碑、Issue、标签及无看板依赖场景。CLI 仅负责计划和差异判定，HTTP 客户端只暴露描述更新，Gitee 没有新增写入。分页与部分失败决策见 design.md。未触达远端或改产品数据。无应用服务或 UI 变更，本地未跑前后端和浏览器。
- 整合 `8be5b09` 和 `24ddac2` 后，在 Linux x64 仓库根目录用 `env -i` 仅提供 PATH、HOME 和 npm 本地缓存选项，执行 `npm run pm:ci` 及 `node --test scripts/github-sync/milestones.test.mjs`。15/15 通过，未读取真实令牌或访问托管平台。
- `actionlint .github/workflows/ci.yml` 1.7.9 校验通过。文档门禁原有 `npm run workflow:check`、`npm run workflow:test` 和 `node --test scripts/workflow/test-backend.test.mjs` 分别通过、7/7、3/3。`openspec validate --all --strict --no-interactive` 75/75。远端 Actions 结果待 PR 验证。

## 2026-12-29 归档核对

[PR #68](https://github.com/harrickheng02/jIssWeb/pull/68) 已合并至 `master`（`eb43c83`），GitHub 检查通过 3/3。已核对规划，无需变更产品事项状态。
