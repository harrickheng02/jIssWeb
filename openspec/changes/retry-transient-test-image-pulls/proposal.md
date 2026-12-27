## Why

主线 CI 52053828048 首次执行时 Docker Hub 授权返回 HTTP 502，导致 Redis 集成夹具无法拉取 Ryuk。相同提交只重跑后端即可通过。临时镜像下载失败不应重复运行所有测试。

## What Changes

后端与浏览器两条 CI 路径先核实各自依赖的镜像。仅对缺失镜像的临时下载错误有限重试。脚本失败则保留门禁失败，不打印可能携带签名 URL 的原始响应。

## Non-goals

不改变镜像版本、仓库访问权限、Docker 守护进程、测试入口、筛选条件或现有检查名。不对测试失败重试。

## Capabilities

### Modified Capabilities

- `development-workflow` 约束 CI 对镜像下载瞬时故障的处理。

## Impact

GitHub Actions 中两个测试 job 的准备步骤、离线脚本测试与平台说明。
