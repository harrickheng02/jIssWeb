## ADDED Requirements

### Requirement: Administrator period summary

运营仪表盘 SHALL 仅向管理员展示已发布帖子的日期统计入口。查询 SHALL 保留周报，按上海自然日包含首尾日期，最多 31 天。

#### Scenario: Administrator queries dates

- **WHEN** 管理员选择有效日期并提交查询
- **THEN** 客户端 SHALL 请求从首日零点到末日次日零点的 UTC 左闭右开区间，显示总量、AI 和人类的数量及占比

#### Scenario: Empty result, failure or invalid dates

- **WHEN** 无数据、查询失败或区间非法
- **THEN** 客户端 SHALL 区分空集与错误，非法区间不得发起请求，修改日期后不得展示旧统计
