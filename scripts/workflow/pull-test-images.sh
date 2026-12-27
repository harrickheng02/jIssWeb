#!/usr/bin/env bash
# CI only. A failing test must never be retried by this script.
set -euo pipefail

case "${1:-}" in
  # Testcontainers.Redis 4.4.0 uses RedisBuilder and Testcontainers' ResourceReaper.
  # On upgrade check both net8.0 DLLs with strings -el, then update these tags and the offline test.
  backend) images=(testcontainers/ryuk:0.9.0 redis:7.0) ;;
  browser) images=(mongo:7.0 redis:7-alpine) ;; # scripts/e2e/stack.mjs
  *) echo 'Expected backend or browser' >&2; exit 2 ;;
esac

http='(^|[[:space:]:])(408|429|500|502|503|504)([^0-9]|$)'
network='timeout|timed out|deadline exceeded|connection reset|unexpected eof|temporary failure in name resolution'
for image in "${images[@]}"; do
  if docker image inspect "$image" >/dev/null 2>&1; then continue; fi

  for attempt in 1 2 3; do
    echo "Pulling $image ($attempt/3)" >&2
    # Registry diagnostics may include signed URLs. Log only the image and failure class.
    if output=$(timeout --kill-after=5s 90s docker pull --quiet "$image" 2>&1); then
      break
    else
      status=$?
    fi
    if [[ $output =~ $http ]]; then
      reason="HTTP ${BASH_REMATCH[2]}"
    elif (( status == 124 )) || [[ ${output,,} =~ $network ]]; then
      reason='network error or timeout'
    else
      echo "Pull failed for $image (exit $status)" >&2
      exit "$status"
    fi
    echo "Pull failed for $image ($reason)" >&2
    if (( attempt == 3 )); then exit "$status"; fi
    sleep "$((5 * attempt))"
  done
done
