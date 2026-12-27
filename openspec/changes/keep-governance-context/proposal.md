## Why

#18 治理路径还有两处上下文失效。复用详情页时，旧帖请求与确认框会在另一帖完成。举报队列处置最后一页的唯一条目后，可能停留在不存在的空页。

## What Changes

- 将帖子正文、回复、治理按钮和待确认动作固定到当前帖子及访问者，切换时丢弃失效结果。
- 举报列表缩短后回到有效页，处理举报中的删帖留在队列并刷新。

## Non-goals

不改变治理权限、删除语义、举报状态机或后端 API。不跨帖搬运未提交的表单。

## Capabilities

### Modified Capabilities

- `forum-moderation-sticky-ui` 约束帖子与治理目标的一致性。
- `forum-report-moderation-ui` 约束末页收缩和队列删除后的导航。

## Impact

仅 Vue 路由出口、帖子详情、治理面板、举报队列与回归测试。
