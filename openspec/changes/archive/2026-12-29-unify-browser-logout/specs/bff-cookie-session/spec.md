## ADDED Requirements

### Requirement: Explicit browser sign-out ends the current session consistently

前端 SHALL 对头像菜单和个人设置的显式退出使用相同的 BFF 撤销流程。退出后 MUST 清除本地登录状态并通知同源标签页，受限视图 SHALL 不再展示该账号内容。

#### Scenario: Signed-in member or administrator signs out

- **WHEN** 已登录用户从任一入口退出且服务正常
- **THEN** 前端 SHALL 用当前 Bearer、同源 Cookie 和 X-BFF-Source 调用 BFF 的撤销接口
- **AND** 浏览器 SHALL 不再持有该刷新 Cookie，服务端对应的刷新会话 SHALL 已撤销

#### Scenario: Previous request finishes after session change

- **WHEN** 退出或切换账号后，前一会话的恢复请求、401 重试或个人资料请求返回
- **THEN** 迟到的结果 MUST NOT 重新登录、清空新账户、用新账户重试旧请求或展示上个账户的个人信息

#### Scenario: Revoke cannot reach the service

- **WHEN** 浏览器请求撤销失败
- **THEN** 客户端 SHALL 仍清理本地状态并告知用户未确认服务端撤销

#### Scenario: Protected link opened after closing the last tab

- **WHEN** 用户关闭所有标签后打开受限链接，没有标签内令牌，但有登录提示与有效 Cookie
- **THEN** 路由 SHALL 等待首次静默恢复，再依据恢复的身份和权限判断去向

#### Scenario: Establishing a session after verification or reset

- **WHEN** 邮箱验证或密码重置成功，建立 Cookie 会话失败，或处理期间用户退出或切换了账号
- **THEN** 前端 MUST NOT 用迟到的凭据登录，并 SHALL 提示用户自动登录未完成

## MODIFIED Requirements

### Requirement: BFF 提供 Cookie Session 撤销端点

BFF SHALL 提供 `POST /api/bff/auth/revoke` 端点，从 Cookie 读取 Refresh Token，转发当前 Bearer 给 User API 撤销，并清除 Cookie。

#### Scenario: 登出成功

- **WHEN** 客户端携带 Refresh Token Cookie、当前 Bearer 及 `X-BFF-Source: web` 发起撤销，且 User API 返回成功的 HTTP 状态和 `success: true`
- **THEN** BFF SHALL 清除 Cookie 并返回 `{ success: true, data: "revoked" }`

#### Scenario: 无 Cookie 时幂等清除

- **WHEN** 客户端 POST `/api/bff/auth/revoke` 但 Cookie 中无 Refresh Token
- **THEN** BFF SHALL 直接返回 `{ success: true }`，不调用 User API（幂等）

#### Scenario: 上游未确认撤销

- **WHEN** 带刷新 Cookie 的撤销请求无法得到 User API 的成功确认，包含连接故障、非成功 HTTP 状态和无效或失败的响应体
- **THEN** BFF SHALL 清除 Cookie 并返回 HTTP 502 及 `REVOKE_UNCONFIRMED`
- **AND** BFF MUST NOT 在响应中回显上游内容或凭据
