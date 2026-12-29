## ADDED Requirements

### Requirement: A compact header keeps core navigation visible

默认字号下，论坛顶栏 SHALL 在窄屏保留核心入口并尽量为内容留出空间。未读徽标 MUST NOT 覆盖发帖按钮。

#### Scenario: Mobile header for guests and members

- **WHEN** 用户在 320 或 390 CSS 像素宽度访问论坛
- **THEN** 页头 SHALL 在两排内完整显示品牌、首页、板块、热门、搜索、发帖、登录或账号入口，且仅登录时出现通知
- **AND** 顶栏 MUST NOT 水平溢出

#### Scenario: Wider navigation

- **WHEN** 用户在 768 或 1360 CSS 像素宽度访问论坛
- **THEN** 顶栏 SHALL 保留单排布局和相应身份入口
