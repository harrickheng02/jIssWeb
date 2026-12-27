## Why

用户从个人设置退出时只调用本地清理，头像菜单通过 BFF 撤销时缺少 User.Api 要求的 Bearer 身份。已开始的静默恢复或 401 重试也可能在退出后恢复页面状态。真实浏览器、Cookie、授权服务和 Redis 的联合验证尚缺。

## What Changes

- 两个退出入口共用撤销流程，清理当前标签和其他标签的登录态，退出受限页面。
- 限制过期的静默恢复、401 重试和个人摘要回写，使退出或更换账号后不会显示上一会话的数据。
- 用临时 MongoDB 和 Redis、正式应用代码及 Chromium 复测注册、验证、登录、发帖、治理、统计和退出。

## Non-goals

不调整注册政策、JWT 生命周期、角色权限、Cookie 路径或对外路由。不接入真实邮件网关，不连接现有业务数据库。

## Capabilities

### Modified Capabilities

- `bff-cookie-session` 增加前端显式退出与旧会话隔离场景。

## Impact

前端登录态、受限路由、请求拦截器、两个退出按钮及 CI 的浏览器任务。BFF 保留无 Cookie 幂等行为，对有 Cookie 但未确认撤销的请求改为 502。User.Api 的鉴权契约不变。
