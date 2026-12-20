# 提案：反机器人 change-D 行为信号降速（forum-anti-spam-behavior-signals）

## 背景

Issue #28（父 Issue #24）要求承接已交付的 change-A 写路径校验、change-B Redis 分布式限流和 change-C 人机验证，补齐针对**新注册人类账号**与**重复正文提交**的行为信号。当前 `ForumPostRateLimitService` 对所有人类账号使用同一组 `MaxPosts` / `MaxReplies`；`DuplicateContentDetector` 只服务 AI 版主内容审核（Mongo 24 小时、同作者、标题+正文），不是写入口上的拒绝信号，也不按 IP 生效。新账号可以与老账号相同速度批量灌水，同一正文换标题后反复提交也不会在写入口被识别。

本变更是 #24 的子项 change-D，不重做既有上限与 CAPTCHA；两条新增信号必须能独立开启，并且与现有分布式限流共享后端但命名空间隔离。

## 目标

- 新增 `Forum:BehaviorSignals` 配置段，两个独立开关：`NewAccountQuotaEnabled` 与 `DuplicateContentEnabled`，默认均关闭。
- 对注册后仍在 `NewAccountAgeHours` 窗口内的人类账号，把按 `sub` 计算的有效发帖/回复上限收紧为 `min(普通上限, NewAccountMaxPosts / NewAccountMaxReplies)`；普通上限及按 IP 的计数继续生效。
- 对同一 `sub` 或同一客户端 IP，在 `DuplicateWindowSeconds` 滑动窗口内重复提交规范化正文相同的帖子/回复/草稿发布，返回 429 `DUPLICATE_CONTENT_REJECTED`，不与普通 `RATE_LIMITED` 混用。
- 授权 AI 智能体（JWT `accountType=agent`）豁免两项行为信号，仍受独立的 agent 配额管理。
- 成功写入的内容才占用重复指纹；被拒绝/校验失败不占指纹。
- 来源 IP 安全边界：`Forum:ClientIp:TrustForwardedHeaders` 默认 `false`，忽略任意客户端 `X-Forwarded-For`；仅显式启用且 Model.Api 只可经可信网关访问时，由 ForwardedHeaders 中间件只取最右一跳（`ForwardLimit=1`）。Compose 中启用并把 Model.Api 宿主端口限制为回环。

## 非目标

- 自动封禁、封号、人工审核队列（另属治理能力）
- 设备指纹、验证码改版、短信/邮箱验证
- 语义相似度判断；只比较规范化后的正文 SHA-256
- 对自编辑（PUT）计入新提交或重复正文；自编辑仍执行既有屏蔽词与频率约束
- 改变既有 `MaxPosts` / `MaxReplies` / `SearchRateLimit` / agent 倍率的语义
- 改造 AI 版主 `DuplicateContentDetector`（它继续处理标题+正文、同作者、内容审核标记）

## 方案要点

1. `User.Api` 内部状态 DTO 补充 `accountCreatedAtUtc`（来自 `users.CreatedAtUtc`），复用现有带内部密钥的状态查询与缓存；Model.Api 通过既有 `IUserSanctionClient` 读取，不直接访问用户库。
2. 新增 `IForumBehaviorSignalService`：判断当前人类账号是否仍在“新账号”窗口，判断/记录正文重复指纹。重复指纹用 `IForumRateLimitBackend` 的 `WouldExceedAsync`/`RecordAsync`，键为 `dup:sub:{sub}:{hash}` 与 `dup:ip:{ip}:{hash}`，窗口由新配置控制，Redis/进程内后端沿用既有 fail-open 与键前缀约定。
3. `ForumPostRateLimitService` 的检查接口增加 `isNewAccount` 参数，仅对 `sub` 配额取收紧后的有效上限；所有成功创建仍按原路径记录 `sub` 与 IP 计数。
4. `ForumPostsController.Create`、`CreateReply`、`ForumDraftsController.PublishDraft` 在落库前执行重复校验，落库成功后记录指纹。返回 429 独立错误码；新账号配额超限沿用 429 `RATE_LIMITED`。
5. `ForumRateLimitHttpHelpers.GetClientIp` 只取 `Connection.RemoteIpAddress`，由显式可信代理开关控制是否处理最右端单跳 XFF；同步修正既有 URL/search 限流与重复信号共享的来源 IP 边界，防止客户端伪造 XFF 绕过跨账号去重或对目标 IP 投毒。

## 影响

- **User.Api**：`ForumSanctionStatusDto` / `UserSanctionService` 状态查询补注册时间；不改变制裁语义、缓存 TTL 或鉴权。
- **Model.Api**：新增选项与服务；限流服务接口新增可选参数保持向后兼容；三个发布写路径接入重复检测；DI 与 appsettings 增加开关。
- **前端**：无新界面；`createForumPost` / `createForumReply` / `publishDraft` 统一解析 429 `DUPLICATE_CONTENT_REJECTED` 为失败 `ApiResult`，展示服务端「请勿重复提交相同内容」而不是 Axios 异常；补客户端回归断言。
- **数据/并发**：不新增 Mongo 集合；重复指纹与限流共用滑动窗口后端，非原子检查-记录，和既有频率限流一样接受有界竞态。指纹只存哈希、不存正文。
