## ADDED Requirements

### Requirement: Header actions reuse the current forum features

页头 SHALL 连接已有的发帖、板块和热门能力，允许从其他路由前往首页后执行同一操作。

#### Scenario: Compose from the header

- **WHEN** 用户从页头发帖
- **THEN** 访客 SHALL 前往登录，已登录用户 SHALL 直接打开现有编辑器
- **AND** 重复点击 MUST NOT 清空当前输入或导致发布和保存并发提交

#### Scenario: Boards or hot feed

- **WHEN** 用户在页头选择板块或热门
- **THEN** 页面 SHALL 展示可操作的板块分类或选中热门筛选，窄屏也可直接操作
- **AND** 在首页内点击热门时 SHALL 保留已有筛选，搜索排序继续优先

#### Scenario: Boards are still loading

- **WHEN** the user opens the composer before the first valid board list arrives
- **THEN** the form SHALL keep typed input and allow board loading to be retried
- **AND** the UI MUST NOT send a guessed board identifier or let late popular tag results replace newer results

#### Scenario: Canceled navigation or superseded search

- **WHEN** 前往首页的动作被取消，或用户在搜索防抖完成前离开当前页
- **THEN** 失效操作 MUST NOT 在以后重新导航或打开表单，首页提交搜索时 SHALL 保留现有标签

#### Scenario: A different navigation wins the race

- **WHEN** a slow header navigation is superseded by a regular home visit, or the author session changes during a pending compose action
- **THEN** the superseded action MUST NOT open an editor, expand boards or change the feed sort
- **AND** a token renewal within the same session SHALL keep a valid pending compose action

### Requirement: Account entry supports keyboard and touch

访客和登录用户 SHALL 可以用键盘、触屏或鼠标进入账号功能。登录菜单 SHALL 保留鼠标悬停并可通过点击或键盘激活保持展开。

#### Scenario: Access and dismiss the account menu

- **WHEN** 用户以 Enter、空格或点击激活账号按钮
- **THEN** 已登录用户 SHALL 能将焦点移入展开的菜单，访客 SHALL 进入登录页
- **AND** Escape SHALL 关闭当前账号菜单并在焦点位于菜单内时回到触发按钮，移至菜单外或点击外部也可关闭
