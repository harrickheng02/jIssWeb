# 论坛浏览器回归

从仓库根目录执行。使用 Node.js 24、.NET SDK 8、可运行 Linux 容器的本机 Docker 和 Chromium 系浏览器。CI 使用 Ubuntu runner 自带的 Google Chrome。

```bash
npm ci --prefix frontend
npm ci --prefix scripts/e2e
node --test scripts/e2e/stack.test.mjs
dotnet build backend/src/JIssWeb.sln -m:2
CHROMIUM_PATH="$(command -v chromium)" npm test --prefix scripts/e2e
```

本机只有 Google Chrome 时将 `chromium` 改为 `google-chrome`。也可在 `scripts/e2e` 内执行 `npx playwright install chromium`，之后从仓库根目录执行 `npm test --prefix scripts/e2e`，无需设置 `CHROMIUM_PATH`。离线检查 `node --test scripts/e2e/stack.test.mjs` 仅需 Node.js，不会调用 Docker 或启动应用。

## 测试数据与隔离

- 首次运行需要下载 `mongo:7.0` 和 `redis:7-alpine`。脚本拒绝远程 Docker 端点。容器只映射到本机回环地址，端口动态分配。仅操作本轮新建的容器。
- 使用编译后的七个 .NET 服务、独立内容目录、临时密钥、Vite 和无头浏览器。服务只复制受版本管理的 `appsettings.json`，不加载开发者的 `appsettings.Local.json`、仓库根 `.env` 或现有业务数据库。不要将真实凭据写入受版本管理的配置。
- 仅在这个隔离栈开启注册，关闭外部发信、验证码和智能体调度。两个合成用户通过页面注册，从测试控制台捕获一次性邮件链接。仅在临时库提升已验证作者的角色，再通过密码登录。浏览器不注入令牌。
- 正常完成、启动失败、SIGINT 和 SIGTERM 都触发回收。强制终止或 Docker 守护进程故障可能留下资源。排查时依据本轮临时目录里的 `*.cid` 确认容器归属，避免全局清理。

## 验收范围

在 320、390、768 和 1360 CSS 像素宽度下核对访客和登录用户的页头入口、可见范围和高度。作者发帖并从趋势页重进详情，读者举报成功后再次提交，核对 409 错误码、提示和保留的理由。管理员在举报队列置顶并重新展开、受理、处置。核对帖内和全局审计、下载的 CSV 与区间报表。关闭所有标签后重开受限链接时人为延迟真实 Cookie 请求 250 毫秒，验证导航等待身份恢复。

用 Enter 打开账号菜单，Tab 进入菜单后按 Escape 关闭并恢复焦点。另用触屏模拟打开和点外部关闭菜单，从帖子详情打开窄屏编辑器，检查边界后取消。选择板块并切换热门，核对请求和关键词搜索。访客点击发帖应进入登录。

在另一个 390 像素宽的标签页保存、重开和更新作者的私人草稿，再留一份尚未提交的内容。主标签退出后检查编辑框及正文已清空。读者在同一浏览器登录后，验证编辑器为空、草稿接口计数为零、公开列表只有已发布的帖子。

读者实际发表三条回复。[复审流程](./review.mjs)仅在临时库模拟分类结果，其中一条待审回复由作者编辑，重载后仍待审，自行删除后公开评论数仍为 1。其余两条进入复审队列，待审与已标记各一条。额外注入未揭露帖及其历史复审记录，验证详情和回复返回 404，管理队列不展示该帖，状态及浏览计数不变。管理员在 390 像素视口通过一条、驳回一条。核对最终计数、两个审计条目的板块、清空的中间状态及页面显示。此处不连接外部模型。

分别从个人设置和头像菜单退出。核实本标签和通知标签离开受限页、没有跨会话批量已读、刷新 Cookie 消失、服务端活动刷新会话从一个变为零、重新加载仍为访客。此回归使用本机 HTTP，无法验证生产 HTTPS、外部邮件投递、真实 CAPTCHA 或跨设备同步。
