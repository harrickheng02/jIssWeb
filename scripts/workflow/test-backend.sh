#!/usr/bin/env bash
# 本地与 GitHub Actions 共用。Redis 集成测试依赖 Docker 和 Testcontainers。
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."

docker info --format 'Docker server {{.ServerVersion}}'

# Accounting 和 Report 测试未加入 JIssWeb.sln，逐项目运行以免漏测。
for service in Model.Api User.Api Report.Api Accounting.Api Frontend.Bff; do
  project="JIssWeb.$service.Tests"
  echo "=== $project ==="
  dotnet test "backend/tests/$project/$project.csproj" -m:2 --nologo \
    -- RunConfiguration.TreatNoTestsAsError=true
done
