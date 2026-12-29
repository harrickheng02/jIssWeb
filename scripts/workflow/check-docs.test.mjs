import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import test from "node:test";

import { checkWorkflow } from "./check-docs.mjs";

const DESIGN = [
  "# alpha 设计规格",
  "",
  "> 实现账本：[ledger.md](./ledger.md)",
  "",
  "## 目标与非目标",
  "",
  "- 目标：示例。",
  "",
  "## 模块边界与公共接口",
  "",
  "- [alpha 行为规范](../../../openspec/specs/alpha/spec.md)",
  "",
  "## 数据与一致性",
  "",
  "- 示例不变量。",
  "",
  "## 并发与性能约束",
  "",
  "- 未定义独立数值 SLO。",
  "",
  "## 规格与账本",
  "",
  "- 见账本。",
  "",
].join("\n");

const LEDGER = [
  "# alpha 实现账本",
  "",
  "> 设计规格：[design.md](./design.md)",
  "",
  "## 当前状态",
  "",
  "- 进行中：change-one。",
  "",
  "## 已交付",
  "",
  "无。",
  "",
  "## 进行中",
  "",
  "- `change-one` 尚未合并。",
  "",
  "## 缺口与风险",
  "",
  "无。",
  "",
  "## 更新记录",
  "",
  "- 2026-12-20：建档。",
  "",
].join("\n");

function write(root, relativePath, content) {
  const target = path.join(root, relativePath);
  fs.mkdirSync(path.dirname(target), { recursive: true });
  fs.writeFileSync(target, content, "utf8");
}

function fixture(t) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "jissweb-workflow-"));
  t.after(() => fs.rmSync(root, { recursive: true, force: true }));
  write(root, "docs/development/WORKFLOW.md", "# 流程\n");
  write(root, "docs/development/templates/module-design.md", "# 模板\n");
  write(root, "docs/development/templates/module-ledger.md", "# 模板\n");
  write(
    root,
    "docs/modules/README.md",
    "# 模块\n\n| 模块 | 设计规格 | 实现账本 |\n| --- | --- | --- |\n| alpha | [design](./alpha/design.md) | [ledger](./alpha/ledger.md) |\n",
  );
  write(root, "docs/modules/alpha/design.md", DESIGN);
  write(root, "docs/modules/alpha/ledger.md", LEDGER);
  write(root, "openspec/specs/alpha/spec.md", "# alpha\n");
  write(root, "openspec/changes/change-one/tasks.md", "# tasks\n");
  return root;
}

test("合规的成对模块与 active change 登记通过", (t) => {
  const result = checkWorkflow(fixture(t));
  assert.equal(result.ok, true, result.errors.join("\n"));
  assert.deepEqual(result.stats, { modules: 1, activeChanges: 1, linksChecked: 5 });
});

test("模块缺少 ledger.md 时失败", (t) => {
  const root = fixture(t);
  fs.rmSync(path.join(root, "docs/modules/alpha/ledger.md"));
  const result = checkWorkflow(root);
  assert.equal(result.ok, false);
  assert.ok(result.errors.some((error) => error.includes("缺少 ledger.md")));
});

test("设计规格缺少必需章节时失败", (t) => {
  const root = fixture(t);
  write(root, "docs/modules/alpha/design.md", DESIGN.replace("## 并发与性能约束", "## 其它"));
  const result = checkWorkflow(root);
  assert.equal(result.ok, false);
  assert.ok(result.errors.some((error) => error.includes("缺少必需章节：## 并发与性能约束")));
});

test("实现账本缺少必需章节时失败", (t) => {
  const root = fixture(t);
  write(root, "docs/modules/alpha/ledger.md", LEDGER.replace("## 更新记录", "## 备注"));
  const result = checkWorkflow(root);
  assert.equal(result.ok, false);
  assert.ok(result.errors.some((error) => error.includes("缺少必需章节：## 更新记录")));
});

test("本地相对链接断链时失败", (t) => {
  const root = fixture(t);
  write(root, "docs/modules/alpha/ledger.md", `${LEDGER}\n[失效链接](./no-such-file.md)\n`);
  const result = checkWorkflow(root);
  assert.equal(result.ok, false);
  assert.ok(result.errors.some((error) => error.includes("相对链接不存在：./no-such-file.md")));
});

test("active change 未登记到任何账本时失败", (t) => {
  const root = fixture(t);
  write(root, "openspec/changes/unregistered/tasks.md", "# tasks\n");
  const result = checkWorkflow(root);
  assert.equal(result.ok, false);
  assert.ok(result.errors.some((error) => error.includes("active change 未在任一模块账本登记：unregistered")));
});

for (const [description, entry] of [
  ["仅存在于当前状态和历史记录", "无。"],
  ["较长变更名包含当前名称", "- change-one-more 与 another-change-one"],
  ["围栏代码中的示例", "~~~md\n## 进行中\n- change-one\n~~~"],
]) {
  test(`进行中漏登时失败：${description}`, (t) => {
    const root = fixture(t);
    const ledger = LEDGER.replace("- `change-one` 尚未合并。", entry)
      .replace("建档。", "上次已归档 change-one。");
    write(root, "docs/modules/alpha/ledger.md", ledger);
    const { errors } = checkWorkflow(root);
    assert.ok(errors.some(error => error.includes("进行中") && error.includes("change-one")));
  });
}

test("进行中子标题下的完整变更路径可以登记，兼容 CRLF", (t) => {
  const root = fixture(t);
  const ledger = LEDGER.replace("- 进行中：change-one。", "- 进行中见下。")
    .replace("- `change-one` 尚未合并。", "### 验证\n\n[任务](../../../openspec/changes/change-one/tasks.md)")
    .replaceAll("\n", "\r\n");
  write(root, "docs/modules/alpha/ledger.md", ledger);
  const result = checkWorkflow(root);
  assert.equal(result.ok, true, result.errors.join("\n"));
});

test("模块地图漏掉模块链接时失败", (t) => {
  const root = fixture(t);
  write(root, "docs/modules/README.md", "# 模块\n");
  const result = checkWorkflow(root);
  assert.equal(result.ok, false);
  assert.ok(result.errors.some((error) => error.includes("未链接 alpha 的 design.md")));
  assert.ok(result.errors.some((error) => error.includes("未链接 alpha 的 ledger.md")));
});
