## Why

#6 的普通列表已支持时间序和简单热度，但空值未写清。#9 需要另一种可配置算法，让新近获得互动的帖子有机会排在老热门帖之前，仍能使用现有 Feed 和侧栏的分页合同。

## What Changes

- Model.Api 的 GET /api/forum/posts 接受 sort=trending，在置顶分组内按互动和时间衰减排序，保留 latest/hot，明确空值回退与搜索、精选的优先级。
- 修改 forum-content-api 和 forum-post-featured-feed 的增量规范、forum 设计与账本。前端消费由独立变更交付。

## 非目标

不改报表（#6 另一子项）、User、BFF、鉴权和响应结构，不新增用户画像、模型训练、曝光采集、写入或后台任务。
