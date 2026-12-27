#!/bin/sh
# Runs the .NET SDK in a container, so that nothing has to be installed on the machine.
# Usage: tools/dotnet.sh build   |   tools/dotnet.sh ef migrations add Name -p src/Portal
cd "$(dirname "$0")/.." && mkdir -p .cache/nuget
exec docker run --rm --name "customer-portal-dotnet-sdk-$$" -u "$(id -u):$(id -g)" \
  -v "$PWD:/repo" -v "${NUGET_CACHE:-$PWD/.cache/nuget}:/nuget" -w /repo -e HOME=/repo/.cache -e NUGET_PACKAGES=/nuget \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 \
  ${SDK_DOCKER_ARGS:-} mcr.microsoft.com/dotnet/sdk:10.0 dotnet "$@"
