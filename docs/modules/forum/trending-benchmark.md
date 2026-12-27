# 论坛趋势热榜的本地基准

[热榜接口](../../../openspec/specs/forum-content-api/spec.md)要求先筛选公开帖子，再在置顶组内按时效得分排序和分页。这里比较 `Board + State` 索引对列表计数和排序的影响。测试使用现有 Model 测试依赖，自建临时 Mongo2Go 和进程内 TestServer，不需要线上账号、生产连接或对外监听的 API。

## 复测

在仓库根目录激活 .NET 8 和 Mongo2Go 运行库。以下为 Linux Bash 示例，把 4 换成 `taskset -pc $$` 显示的可用 CPU 编号。两轮使用同一个 CPU，避免与其他任务争用。未设置环境变量时，显式选择此基准会显示跳过。

```bash
set -e
project=backend/tests/JIssWeb.Model.Api.Tests
dotnet build "$project"
for mode in baseline 1; do
  JISS_TRENDING_BENCH="$mode" DOTNET_PROCESSOR_COUNT=1 taskset -c 4 \
    dotnet test "$project" --no-build --filter FullyQualifiedName~ForumTrendingBenchmark \
    --logger 'console;verbosity=detailed'
done
dotnet test "$project" --no-build --filter FullyQualifiedName~ForumPostsTrendingTests
```

- [基准程序](../../../backend/tests/JIssWeb.Model.Api.Tests/ForumTrendingBenchmark.cs)每次启动新数据库，baseline 仅在该临时空库中移除 `board_state`，对照组 1 使用完整启动索引。插入按每批 500 条计时，剔除生成数据和刷盘时间。刷盘后通过 `collStats.indexSizes` 取索引分配量。
- 固定随机种子 901，五个板块均匀分布，500 位作者，90 天时间窗，约 1/13 为草稿。每帖含 40 段有编号和随机数的中文正文及 150 字摘要。先插入 1 万，再补 9 万。每种查询预热 2 次，串行测 9 次取中位数，计入 API 处理、MongoDB 和响应反序列化。每次按独立实现的指数衰减公式核对总数与整页 ID 顺序。
- 每组完成后另开一次数据库分析器采样。输出的两行依次是排名和计数的 `planSummary`、`docsExamined`、`keysExamined` 与耗时，采样不计入中位数。分析器仅在该临时库中打开，使用后关闭。
- [故障测试](../../../backend/tests/JIssWeb.Model.Api.Tests/ForumPostsTrendingTests.cs)针对自建 MongoDB 的第一条和第二条 aggregate 命令分别注入错误 50（MaxTimeMSExpired），覆盖计数超时、排名超时。验证 503、`success=false`、`TRENDING_TIMEOUT`，关闭故障后核对实际帖子。该方法验证错误映射与恢复，不测等待五秒的墙钟时间。

## 2026-12-27 测量

Linux x64，.NET SDK 8.0.428，Debug，Mongo2Go 4.1.0 自带 MongoDB 4.4.4，单 CPU 4。下表为一次带索引和一次基线的独立运行，中位耗时单位为毫秒。先测带索引，再测基线。两轮全部 132 次预热及计时请求都核对了匹配总数和 20 个 ID。

| 数据规模 | 范围与页码 | 匹配数 | 原索引 | 增加 board_state |
| --- | --- | ---: | ---: | ---: |
| 10,000 | 全站第 1 页 | 9,230 | 52.6 | 64.7 |
| 10,000 | 综合第 1 页 | 1,846 | 38.4 | 17.2 |
| 10,000 | 综合第 50 页 | 1,846 | 41.1 | 15.4 |
| 100,000 | 全站第 1 页 | 92,307 | 652.2 | 640.6 |
| 100,000 | 综合第 1 页 | 18,461 | 773.8 | 101.0 |
| 100,000 | 综合第 50 页 | 18,461 | 952.5 | 129.0 |

在 10 万帖中，原有板块计数和排名各用 `IXSCAN { State: 1, CreatedAtUtc: -1 }` 读取 92,307 个文档才能筛出 18,461 条。新增索引后，计数改用 `COUNT_SCAN { Board: 1, State: 1 }`，读取 18,462 个键和 0 个文档。排名用同一索引的 IXSCAN，只读 18,461 个文档。两次操作合计读取文档数下降约 90%。第 50 页仍需计算全部匹配帖的排名。

全站两组都使用 State、CreatedAtUtc 索引，计数读 0 个文档，排名读 92,307 个。没有全站提速的证据。不同组的计时有明显波动。例如 10 万帖板块首页基线的 9 次请求范围为 577.8–1504.8 ms，带索引为 98.2–229.4 ms。共享环境串行运行无法推断生产吞吐、并发尾延迟或缓存冷启动成本。标签等附加筛选还会影响执行计划。

### 写入和部署成本

- 增量插入 9 万帖的各批写入耗时之和为 4770.9 ms 和 6405.9 ms。首批 1 万帖分别为 592.8 ms 和 1431.4 ms。样本包含进程预热、调度及存储波动，不能把全部差值归因于新增索引。
- 每次插入、删除或修改板块及状态都要维护索引。平均 BSON 大小约 4166 字节时，10 万帖的新增索引分配量为 430,080 字节（420 KiB），1 万帖时为 52 KiB。实际大小受重复键比例及压缩方式影响。
- 应用按已有机制在启动时创建非唯一索引，已有大集合需预留索引构建时间、磁盘空间及 I/O 余量。本测试从空库创建，未测线上大集合建索引。回退代码不会自动删除索引。
