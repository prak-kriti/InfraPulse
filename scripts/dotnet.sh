#!/usr/bin/env bash
# Runs the .NET 10 SDK inside Docker (no host install). Build output and NuGet cache live in Docker volumes,
# so bin/obj never land in the (OneDrive-synced) source tree.
# Usage: scripts/dotnet.sh build InfraPulse.slnx   |   scripts/dotnet.sh test ...
# Integration tests: INFRAPULSE_DOCKER_NETWORK=infrapulse_dev INFRAPULSE_TEST_SQL="Server=infrapulse-sql,1433;..." scripts/dotnet.sh test
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && (pwd -W 2>/dev/null || pwd))"
NET="${INFRAPULSE_DOCKER_NETWORK:-bridge}"
MSYS_NO_PATHCONV=1 docker run --rm \
  --network "$NET" \
  -v "$ROOT:/repo" \
  -v infrapulse_nuget:/root/.nuget/packages \
  -v infrapulse_artifacts:/artifacts \
  -v infrapulse_dotnet_tools:/root/.dotnet/tools \
  -e INFRAPULSE_ARTIFACTS=/artifacts \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  -e DOTNET_NOLOGO=1 \
  ${INFRAPULSE_TEST_SQL:+-e INFRAPULSE_TEST_SQL} \
  -w /repo/backend \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet "$@"
