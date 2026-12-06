#!/usr/bin/env bash
# Runs Node 24 / npm / Angular CLI inside Docker. node_modules lives in a Docker volume (not in OneDrive).
# Usage: scripts/node.sh npm ci | scripts/node.sh npx ng build | scripts/node.sh npx ng test --watch=false
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && (pwd -W 2>/dev/null || pwd))"
docker image inspect infrapulse/node-dev >/dev/null 2>&1 || MSYS_NO_PATHCONV=1 docker build -q -t infrapulse/node-dev -f "$ROOT/tools/node-dev.Dockerfile" "$ROOT/tools" >/dev/null
MSYS_NO_PATHCONV=1 docker run --rm ${INFRAPULSE_NODE_PORTS:-} \
  --network "${INFRAPULSE_DOCKER_NETWORK:-bridge}" \
  -v "$ROOT:/repo" \
  -v infrapulse_node_modules:/repo/frontend/node_modules \
  -v infrapulse_npm_cache:/root/.npm \
  ${API_PROXY_TARGET:+-e API_PROXY_TARGET} \
  -w /repo/frontend \
  infrapulse/node-dev "$@"
