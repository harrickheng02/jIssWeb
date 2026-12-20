## 关联

- **pm-plan / Issue**（若适用）：<!-- 例：Issue 11；或 pm-plan.yaml 中 title 关键词 -->
- **OpenSpec**（若适用）：<!-- 例：openspec/changes/foo/ 或 openspec/changes/archive/... -->
- **模块设计 / 实现账本**：<!-- 例：docs/modules/identity/design.md、docs/modules/identity/ledger.md -->

## 变更说明

<!-- 做了什么、为什么、范围；未合并前相关账本条目仍属「进行中」。 -->

## 规格与账本

- [ ] **规格**：相关 `SHALL` / `MUST` / `Scenario` 已对齐；规格或设计的反向修订已在同一个 change 记录，无静默偏离。
- [ ] **设计**：模块边界、数据、并发/性能约束有变化时已更新对应 `docs/modules/<module>/design.md`；无变化请写「无」。
- [ ] **账本**：受影响模块的 `docs/modules/<module>/ledger.md` 已更新（实现登记在「进行中」，未合并未归档不计已交付）；缺口/风险如实记录。
- [ ] **任务真实性**：`tasks.md` 的 `[x]` 都有实际完成证据；提交/PR/CI/合并/归档/同步未混写，未发生的不勾。

## 验证证据

<!-- 必须写实际执行的命令与结果；不能只写「已测试」。示例：
后端：`dotnet test <csproj> --filter ...` → N passed / 0 failed
前端：`cd frontend && npx vitest run ...` → N passed；`npm run build` → 通过
流程：`npm run workflow:check` → 通过；`npm run workflow:test` → 7 passed
-->

- 自动化测试 / 构建命令与结果：
- 浏览器黄金路径（UI 变更必填，或说明未验证原因）：
- 未运行 / 环境性限制 / 未覆盖风险（须同时登记到模块账本缺口）：
- 回归落点（新增/更新的测试路径或套件）：

## 合并前自检

- [ ] **范围**：变更与 Issue / spec 描述一致；无无关大改。
- [ ] **回归测试**：行为变更先写失败测试并纳入回归套件；未以临时脚本或手工验证替代自动化回归。
- [ ] **CI**：目标分支全部必需 job 已通过（后端自包含套件、前端 typecheck/Vitest/build、Workflow docs）；未运行/失败项没有写成通过。
- [ ] （可选）横切测试 / 契约说明：<!-- 无则写「无」-->

## 审阅提示（维护者）

- 需求、实现、OpenSpec、模块设计、测试、账本与任务是否一致；账本是否把未合并工作写成已交付。
- 规格缺陷是否在同一 change 反向校正，还是被静默绕过/手改现行 spec。
- 受保护分支：在必过检查失败、证据不足或账本失真时不合并。

## 合并后的收尾（仅在实际发生后执行）

- 合并进 `master` → 执行 `/opsx:archive` 同步现行 `openspec/specs/` → 模块账本由「进行中」移入「已交付」并补归档/PR/合并提交/验证证据。
- 同步 `pm-plan.yaml`、Issue 与里程碑描述，最后运行 `npm run pm:push`。
