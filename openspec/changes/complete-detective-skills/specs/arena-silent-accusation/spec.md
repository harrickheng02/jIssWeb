## ADDED Requirements

### Requirement: Explicit action after a scan

从讨论详情扫描后，用户 SHALL 可自行决定是否打开现有匿名标记确认框。扫描本身 MUST NOT 提交指认或暴露对象类型、是否已被标记或判断结果。

#### Scenario: Target or session changes during confirmation

- **WHEN** 用户取消标记、关闭技能弹窗、切换作者或切换登录会话
- **THEN** 原确认操作不得给新对象或新会话提交指认，迟到的结果不得在新页面提示

#### Scenario: Neutral acknowledgment

- **WHEN** 同一会话确认标记本次扫描的作者
- **THEN** 每次确认最多发送一次，页面仅显示中性提示，不更新公开内容或发送指认通知
