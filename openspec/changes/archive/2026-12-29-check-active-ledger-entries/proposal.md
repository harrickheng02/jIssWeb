## Why

主线已合并 14 个变更，模块地图仍显示没有进行中的工作。旧校验器搜索整份账本，归档路径或更新记录里的同名文本也能让漏登的变更通过检查。

## What Changes

校验每个活动变更是否以完整名称出现在至少一个模块的“进行中”章节。模块地图改为指向实时清单和主责账本。

## Non-goals

不从 Git 推断交付状态，不判断评审、CI 或账本正文的真实性，不要求固定表格格式。

## Capabilities

### Modified Capabilities

- development-workflow

## Impact

沿用现有文档检查命令和 CI 任务。无产品接口变化。
