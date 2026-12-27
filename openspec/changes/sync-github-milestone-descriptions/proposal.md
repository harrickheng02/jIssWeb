## 为什么

平台账本记录了合并后手动修改 GitHub 里程碑描述的步骤。现行 github-pm-sync 规范也只说明了 Gitee，无法指导 GitHub 推送或复查。

## 变更

- 明确双后端选择、鉴权、预览、标签及 Issue 关联规则。
- 对 GitHub 已有同名里程碑，仅同步显式提供且有差异的描述。仅含里程碑的 GitHub 计划跳过标签和 Issue。
- 在 platform 的 design.md 说明写入边界，在 ledger.md 登记进度，以离线 CLI 测试验证。

## 非目标

保留 Gitee 行为与既有 Issue 字段规则，不改里程碑状态、标题、日期或删除策略。不修改产品规划数据、服务 API 或前端 UI。
