## ADDED Requirements

### Requirement: CI handles transient container image pull failures before test execution

后端和浏览器 CI SHALL 在测试之前准备本任务所需的容器镜像。临时拉取失败可有限重试，测试本身 MUST NOT 因此被重试、筛选或跳过。

#### Scenario: Image is cached or temporarily unavailable

- **WHEN** 镜像已存在或下载遇到暂时性网络或上游故障
- **THEN** 已存在的镜像 SHALL 直接使用，缺失镜像的临时拉取错误 SHALL 在准备步骤超时内最多尝试三次

#### Scenario: Permanent error or retry limit reached

- **WHEN** 镜像下载被拒绝、镜像不存在或临时故障持续到重试上限
- **THEN** 准备步骤 SHALL 失败并阻止该 job 继续执行，日志 MUST NOT 输出含签名或凭据的原始诊断
