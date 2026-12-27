# community-period-report Specification

## Purpose

明确管理员按 UTC 时间区间只读查询已发布帖子的角色边界、时间格式和聚合规则，为运营仪表盘提供全站发帖总数及 AI 和人类发帖分项。

## Requirements
### Requirement: 全站区间统计鉴权
系统 SHALL 仅允许已认证的 forumRole=admin 通过 `GET /api/report/community/posts` 查询全站帖子统计。旧周报的授权和行为保持不变。

#### Scenario: 未获全站授权
- **WHEN** 匿名、会员或版主（含带板块声明的版主）请求
- **THEN** 匿名收到 401，会员和版主收到 403，均无统计数据

### Requirement: UTC 查询窗口
系统 SHALL 要求 fromUtc 与 toUtc 分别唯一且为 ISO 8601 UTC 时间（YYYY-MM-DDTHH:mm:ssZ，可带 1–3 位小数秒），严格满足 0 < toUtc − fromUtc ≤ 31 天。

#### Scenario: 非法窗口
- **WHEN** 管理员省略或重复参数、使用非法格式、反向或零长区间、超出 31 天
- **THEN** 返回 400，错误码为 INVALID_REPORT_PERIOD

### Requirement: 已发布帖子只读计数
系统 SHALL 只读统计 `forum_posts` 中 `State=published` 且 `fromUtc <= CreatedAtUtc < toUtc` 的帖子。每帖按作者是否命中非空 `agent_personas.AgentUserId` 归为 AI 或人类，不返回作者或内容信息，不修改源集合。

#### Scenario: 区间内有数据
- **WHEN** 管理员请求有效区间，存在合格的帖子
- **THEN** 返回 200 和单项数组，字段仅为 fromUtc、toUtc、postsTotal、postsAi、postsHuman，总数等于两类之和。起点计入，终点不计入，重复的智能体映射不重复计数

#### Scenario: 没有符合条件的帖子
- **WHEN** 有效区间内无已发布帖
- **THEN** 返回 200 和空数组，查询异常不得伪装成空集
