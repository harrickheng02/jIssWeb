## ADDED Requirements

### Requirement: My reports list and progress

个人中心 SHALL 提供我的举报入口，分别展示本人不同阶段的举报，支持直接进入特定记录和返回原列表。

#### Scenario: Review my submissions

- **WHEN** 用户进入我的举报并切换筛选、翻页或刷新
- **THEN** 展示各阶段数量、举报类型、提交时间与当前状态。切换筛选回到第一页，末页收缩后回到有效页，后退恢复原筛选和页码
- **AND** 区分空结果、无效地址与加载失败，支持重试。切换账号或页面后旧结果不得覆盖当前视图

#### Scenario: Inspect one report

- **WHEN** 从列表、提交回执或通知进入单条记录
- **THEN** 可查看提交说明、已发生的处理节点和最新状态。公开的回复可直接定位到楼层。不可用的原内容不提供入口
- **AND** 编号已不可用时显示统一提示并允许返回列表，不显示上一次记录或内部错误
