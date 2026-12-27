## ADDED Requirements

### Requirement: Post detail and moderation actions belong to the current visit

帖子详情 SHALL 仅展示当前帖子与当前访问者的正文、回复、治理目标和待提交表单。切换访问者或帖子后，原访问的异步结果 MUST NOT 覆盖当前状态。

#### Scenario: A previous post or reply request finishes after navigation

- **WHEN** 用户切换帖子后，原帖的正文或回复请求才成功或失败
- **THEN** 当前页面 SHALL 保留当前帖子的加载、正文、回复与治理状态，不得因旧请求发出多余的回复查询、提示错误或滚动

#### Scenario: Old dialog confirmed after switching context

- **WHEN** 帖子、回复的删除确认尚未完成，用户切换帖子或账号
- **THEN** 旧确认 MUST NOT 对当前或原内容发起删除，已经发送的旧删除结果 MUST NOT 将当前页面带回首页

#### Scenario: Only the reply anchor changes

- **WHEN** 同一帖子仅改变回复定位参数
- **THEN** 页面 SHALL 保留当前草稿与已加载内容并执行回复定位
