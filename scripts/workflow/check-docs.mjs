#!/usr/bin/env node
/**
 * 文档驱动开发流程的结构校验器。
 * 只检查可机械验证的事实（文件成对、必需章节、相对链接、active change 登记），
 * 不尝试代替人工/Agent 判断账本叙述是否真实。
 */
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const REQUIRED_DESIGN_HEADINGS = [
  "目标与非目标",
  "模块边界与公共接口",
  "数据与一致性",
  "并发与性能约束",
  "规格与账本",
];

const REQUIRED_LEDGER_HEADINGS = [
  "当前状态",
  "已交付",
  "进行中",
  "缺口与风险",
  "更新记录",
];

const REQUIRED_FILES = [
  "docs/development/WORKFLOW.md",
  "docs/development/templates/module-design.md",
  "docs/development/templates/module-ledger.md",
  "docs/modules/README.md",
];

function walkFiles(dir, extension) {
  if (!fs.existsSync(dir)) return [];
  const out = [];
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) out.push(...walkFiles(full, extension));
    else if (entry.isFile() && entry.name.endsWith(extension)) out.push(full);
  }
  return out;
}

function markdownLinks(text) {
  const links = [];
  const pattern = /!?\[[^\]]*\]\(([^)\s]+)(?:\s+"[^"]*")?\)/g;
  for (const match of text.matchAll(pattern)) links.push(match[1]);
  return links;
}

function escapeRegex(value) {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

function hasHeading(text, heading) {
  const escaped = escapeRegex(heading);
  return new RegExp(`^##\\s+${escaped}\\s*$`, "m").test(text);
}

// 按账本模板读取二级章节，保留子标题，不把围栏里的示例当成登记。
function currentWork(text) {
  const lines = [];
  let inProgress = false;
  let fence = null;
  for (const line of text.split(/\r?\n/)) {
    if (fence) {
      if (fence.test(line)) fence = null;
      continue;
    }
    const marker = line.match(/^ {0,3}(`{3,}|~{3,})/)?.[1];
    if (marker) {
      fence = new RegExp(`^ {0,3}${marker[0]}{${marker.length},}\\s*$`);
    } else if (/^#{1,2}\s/.test(line)) {
      inProgress = /^##\s+进行中\s*$/.test(line);
    } else if (inProgress) {
      lines.push(line);
    }
  }
  return lines.join("\n");
}

function toPosix(value) {
  return value.split(path.sep).join("/");
}

function linkTarget(rootDir, sourceFile, rawLink) {
  if (/^(https?:|mailto:|tel:|data:)/i.test(rawLink)) return null;
  if (rawLink.startsWith("#")) return null;
  let decoded;
  try {
    decoded = decodeURIComponent(rawLink.replace(/^<|>$/g, ""));
  } catch {
    decoded = rawLink.replace(/^<|>$/g, "");
  }
  const withoutFragment = decoded.split("#")[0].split("?")[0];
  if (!withoutFragment) return null;
  return path.resolve(path.dirname(sourceFile), withoutFragment);
}

/**
 * @param {string} [rootDir]
 * @returns {{ok: boolean, errors: string[], stats: {modules: number, activeChanges: number, linksChecked: number}}}
 */
export function checkWorkflow(rootDir = process.cwd()) {
  const root = path.resolve(rootDir);
  const errors = [];
  const rel = (file) => toPosix(path.relative(root, file));
  let linksChecked = 0;

  for (const file of REQUIRED_FILES) {
    if (!fs.existsSync(path.join(root, file))) errors.push(`缺少流程文件：${file}`);
  }

  const docsRoot = path.join(root, "docs");
  const modulesRoot = path.join(docsRoot, "modules");
  const developmentRoot = path.join(docsRoot, "development");
  const templatesRoot = path.join(developmentRoot, "templates");
  const indexFile = path.join(modulesRoot, "README.md");

  const moduleDirs = fs.existsSync(modulesRoot)
    ? fs
        .readdirSync(modulesRoot, { withFileTypes: true })
        .filter((entry) => entry.isDirectory() && !entry.name.startsWith("."))
        .map((entry) => entry.name)
        .sort()
    : [];

  if (moduleDirs.length === 0) errors.push("docs/modules 下没有已登记模块");

  const indexLinks = fs.existsSync(indexFile)
    ? new Set(
        markdownLinks(fs.readFileSync(indexFile, "utf8"))
          .filter((link) => !/^(https?:|mailto:|tel:|#)/i.test(link))
          .map((link) => toPosix(path.normalize(decodeURIComponent(link.split("#")[0])))),
      )
    : new Set();

  const currentSections = [];

  for (const moduleName of moduleDirs) {
    const moduleDir = path.join(modulesRoot, moduleName);
    const designFile = path.join(moduleDir, "design.md");
    const ledgerFile = path.join(moduleDir, "ledger.md");

    for (const file of [designFile, ledgerFile]) {
      if (!fs.existsSync(file)) errors.push(`模块 ${moduleName} 缺少 ${path.basename(file)}`);
    }
    for (const [kind, file] of [
      ["design.md", `${moduleName}/design.md`],
      ["ledger.md", `${moduleName}/ledger.md`],
    ]) {
      if (!indexLinks.has(file)) {
        errors.push(`docs/modules/README.md 未链接 ${moduleName} 的 ${kind}`);
      }
    }
    if (!fs.existsSync(designFile) || !fs.existsSync(ledgerFile)) continue;

    const designText = fs.readFileSync(designFile, "utf8");
    const ledgerText = fs.readFileSync(ledgerFile, "utf8");
    currentSections.push(currentWork(ledgerText));

    for (const heading of REQUIRED_DESIGN_HEADINGS) {
      if (!hasHeading(designText, heading)) {
        errors.push(`${rel(designFile)} 缺少必需章节：## ${heading}`);
      }
    }
    for (const heading of REQUIRED_LEDGER_HEADINGS) {
      if (!hasHeading(ledgerText, heading)) {
        errors.push(`${rel(ledgerFile)} 缺少必需章节：## ${heading}`);
      }
    }

    const designTargets = markdownLinks(designText)
      .map((link) => linkTarget(root, designFile, link))
      .filter(Boolean);
    if (!designTargets.some((target) => path.resolve(target) === path.resolve(ledgerFile))) {
      errors.push(`${rel(designFile)} 未链接配对账本 ledger.md`);
    }
    const specPrefix = path.join(root, "openspec", "specs") + path.sep;
    if (!designTargets.some((target) => target.startsWith(specPrefix) && fs.existsSync(target))) {
      errors.push(`${rel(designFile)} 未链接任何存在的 openspec/specs 行为契约`);
    }

    const ledgerTargets = markdownLinks(ledgerText)
      .map((link) => linkTarget(root, ledgerFile, link))
      .filter(Boolean);
    if (!ledgerTargets.some((target) => path.resolve(target) === path.resolve(designFile))) {
      errors.push(`${rel(ledgerFile)} 未反向链接设计规格 design.md`);
    }
  }

  const markdownFiles = [
    ...walkFiles(developmentRoot, ".md").filter(
      (file) => !file.startsWith(templatesRoot + path.sep),
    ),
    ...walkFiles(modulesRoot, ".md"),
  ];
  for (const file of markdownFiles) {
    const text = fs.readFileSync(file, "utf8");
    for (const rawLink of markdownLinks(text)) {
      const target = linkTarget(root, file, rawLink);
      if (!target) continue;
      linksChecked += 1;
      if (!target.startsWith(root + path.sep)) {
        errors.push(`${rel(file)} 相对链接跳出仓库：${rawLink}`);
      } else if (!fs.existsSync(target)) {
        errors.push(`${rel(file)} 的相对链接不存在：${rawLink}`);
      }
    }
  }

  const changesRoot = path.join(root, "openspec", "changes");
  const activeChanges = fs.existsSync(changesRoot)
    ? fs
        .readdirSync(changesRoot, { withFileTypes: true })
        .filter(
          (entry) =>
            entry.isDirectory() && entry.name !== "archive" && !entry.name.startsWith("."),
        )
        .map((entry) => entry.name)
        .sort()
    : [];

  for (const change of activeChanges) {
    const escaped = escapeRegex(change);
    const name = new RegExp(`(?<![\\w-])${escaped}(?![\\w-])`);
    if (!currentSections.some(section => name.test(section))) {
      errors.push(`active change 未在任一模块账本登记：${change}（请在“进行中”章节填写完整名称）`);
    }
  }

  return {
    ok: errors.length === 0,
    errors,
    stats: { modules: moduleDirs.length, activeChanges: activeChanges.length, linksChecked },
  };
}

const entryPath = process.argv[1] ? path.resolve(process.argv[1]) : "";
if (entryPath === fileURLToPath(import.meta.url)) {
  const result = checkWorkflow(process.cwd());
  if (!result.ok) {
    console.error(`流程文档校验失败（${result.errors.length} 项）：`);
    for (const error of result.errors) console.error(`- ${error}`);
    process.exitCode = 1;
  } else {
    console.log(
      `流程文档校验通过：${result.stats.modules} 个模块成对、${result.stats.activeChanges} 个 active change 已入账、${result.stats.linksChecked} 条相对链接可解析。`,
    );
  }
}
