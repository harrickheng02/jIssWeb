# 任务：Report 原始响应客户端修复

- [x] 1.1 先将两份前端测试的 mock 改为真实原始 DTO/数组，运行确认按预期失败（2 files failed，**7 failed / 3 passed**）
- [x] 1.2 `clients.ts` 增加 `normalizeReportResponse` helper，四个只读 Report 客户端使用；保持 404 与 wrapped 兼容
- [x] 1.3 targeted Vitest **10/10**、前端全量 **20 files / 90 tests**、`vue-tsc` exit0、`npm run build` 成功（仅既有 chunk 提示）
- [x] 2.1 用真实 Chrome + 隔离 Compose（当前 master 重建，含 Report/Model/User/Gateway）复验：管理员登录 → `/admin/arena-dashboard` 显示注册流入今日注册 1/今日已验证 1/待验证 0/剩余 3；同时完成 #1/#29 真实 UI 黄金路径与真实 Redis 行为信号冒烟证据（见下）
- [ ] 2.2 更新 frontend/reporting/identity/platform 账本与模块快照，撤销已修复的“仪表盘加载失败”缺口；用户授权的临时验证栈清理
- [ ] 3.1 提交、推送 PR、三项 CI 全绿后合并 master
- [ ] 3.2 归档本 change；更新现行规范、账本、模块地图；最终 master CI 复核并汇报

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
