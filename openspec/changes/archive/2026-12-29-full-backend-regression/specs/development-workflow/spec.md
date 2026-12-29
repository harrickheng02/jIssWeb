## ADDED Requirements

### Requirement: Complete backend regression gate

后端 CI SHALL 保留现有检查名并与本地共用测试入口，无筛选执行 Model.Api、User.Api、Report.Api、Accounting.Api 和 Frontend.Bff 的完整测试项目。门禁 MUST 包括 Redis 集成测试，依赖下载 MUST 使用受验证的传输与来源校验。

#### Scenario: Healthy backend runner

- **WHEN** runner 可用且依赖校验通过
- **THEN** 五个项目均 SHALL 实际运行测试并输出各自结果，包括依赖 Docker 的 Redis 集成用例

#### Scenario: Missing infrastructure or invalid result

- **WHEN** Docker 不可用、依赖校验失败、任一项目未发现测试或测试失败
- **THEN** 后端检查 MUST 失败，不得以部分项目通过作为整体成功的证据
