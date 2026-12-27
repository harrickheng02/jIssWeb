# 任务：Report 原始响应客户端修复

- [x] 1.1 先将两份前端测试的 mock 改为真实原始 DTO/数组，运行确认按预期失败（2 files failed，**7 failed / 3 passed**）
- [x] 1.2 `clients.ts` 增加 `normalizeReportResponse` helper，四个只读 Report 客户端使用；保持 404 与 wrapped 兼容
- [x] 1.3 targeted Vitest **10/10**、前端全量 **20 files / 90 tests**、`vue-tsc` exit0、`npm run build` 成功（仅既有 chunk 提示）
- [x] 2.1 用真实 Chrome + 隔离 Compose（当前 master 重建，含 Report/Model/User/Gateway）复验：管理员登录 → `/admin/arena-dashboard` 显示注册流入今日注册 1/今日已验证 1/待验证 0/剩余 3；同时完成 #1/#29 真实 UI 黄金路径与真实 Redis 行为信号冒烟证据（见下）
- [x] 2.2 更新 frontend、reporting、identity、platform、forum 账本与模块快照，撤销已修复的“仪表盘加载失败”缺口。
- [ ] 2.3 核实原验证主机的临时栈清理。当前云实例未发现 `jissweb-ui-check`，无法证明原主机资源已清理。
- [x] 3.1 提交、推送 PR、三项 CI 全绿后合并 master
- [x] 3.2 归档本 change；更新现行规范、账本、模块地图；最终 master CI 复核并汇报

## 验证记录

### 2026-12-20 实测

- **红灯**：真实原始响应 mock 后 `npx vitest run src/api/clients.arena-dashboard.test.ts src/api/clients.arena-hall-of-turing.test.ts` → `2 failed, 7 failed | 3 passed (10)`（404 与包装兼容用例通过）；实现归一化后同命令 **10/10 passed**。
- **修复后全量**：`npx vitest run` → **20 files / 90 tests passed**；`npx vue-tsc --noEmit -p tsconfig.json` exit0；`npm run build` 成功（仅既有 >500k chunk 提示）。
- **真实 Chrome（无头，独立 profile）+ 隔离 Compose `jissweb-ui-check`（专用卷，当前代码镜像重建；模型启用行为信号重复开关与屏蔽词 reject，SMTP/CAPTCHA 临时关闭）**：32 项断言通过、Runtime exception=0、console error=0。
  - 注册页初始状态 remaining=4；关闭 Turnstile 后填写有效邮箱/密码/同意协议，按钮启用；点击注册进入 `/register/pending`，公开状态 remaining 4→3。
  - 隔离验证账号邮箱已验证并赋 admin（仅测试库操作，非产品代码）→ UI 登录成功进入首页 → `/admin/arena-dashboard` 不再“加载失败”，注册流入显示「今日注册 1 / 今日已验证 1 / 待验证 0 / 今日剩余名额 3 / 今日水位 1/4」。
  - `/admin/blocked-words` 重定向至 `/moderation/blocked-words` 且 Hub 激活「屏蔽词管理」Tab；列表加载 seed；UI 新增 `wrapupword` 成功；再次提交带大小写/空白变体显示中文「该屏蔽词已存在（不区分大小写与首尾空白）」而非裸 Axios 错误；新增后真实写接口返回 400 `BLOCKED_CONTENT`；UI 停用确认后行状态停用且真实写接口 200 放行；UI 删除确认后行消失。
  - 真实 Model.Api 使用真实 Redis：首次发帖 200；同正文带额外空白变体再次发帖 429 `DUPLICATE_CONTENT_REJECTED` 且未创建；`model:rl:dup:*` 实有 4 键（2 个 `dup:sub`、2 个 `dup:ip`，来自此前停用放行成功帖 + 本次首帖），TTL≈206–207s（窗口 120s、Redis TTL=2×窗口）。
- 真实浏览器验收还发现并锁定旧测试 mock 错形状的根因；截图与 `ui-checks.json`/`redis-proof.json` 保存在本次验证运行临时目录（不纳入仓库）。其余未做：全站所有路由的浏览器回归、真实邮件/CAPTCHA 服务。

### 2026-12-27 归档复核

- [PR #60](https://github.com/harrickheng02/jIssWeb/pull/60) 的提交 `36f230e` 已合入 `master`，合并提交为 `cdaf212`。[PR 检查](https://github.com/harrickheng02/jIssWeb/actions/runs/50624906013)和[合并后检查](https://github.com/harrickheng02/jIssWeb/actions/runs/50625093075)的 Backend、Frontend、Workflow docs 均成功。该修复未关联独立产品 Issue，未更改产品计划。
- 对照 `clients.ts` 和两份测试核对四个 GET 的原始 DTO、数组、包装响应、404 降级与 `limitWeeks`。在 `frontend` 执行 `npx vitest run src/api/clients.arena-dashboard.test.ts src/api/clients.arena-hall-of-turing.test.ts` 通过 10/10，已包含在 `npm test` 的 90/90 中。`npx vue-tsc --noEmit -p tsconfig.json` 和 `npm run build` 通过，保留既有分包大小提示。
- `dotnet build backend/src/JIssWeb.sln` 和单独构建 Report 测试项目均为 0 警告、0 错误。按 `.github/workflows/ci.yml` 的筛选条件复跑 Model 276/276、User 48/48、Report 42/42。未运行全部历史环境性测试。Chrome 与 Redis 验收引用上方 12 月 20 日记录。
- OpenSpec 1.2.0 严格校验变更与归档后的 `report-raw-response-client` 均通过。归档前后需求文本一致，`openspec list --json` 返回空列表。全库规范严格校验 68 项通过，3 项因既有 Purpose 过短未通过，详见 [平台账本](../../../../docs/modules/platform/ledger.md)。
- 归档后 `npm run workflow:check` 通过，`npm run workflow:test` 通过 7/7。
