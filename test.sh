#!/bin/sh
# Runs the .NET tests against a throwaway PostgreSQL. Needs Docker and nothing else. Arguments go to "dotnet test".
set -e
cd "$(dirname "$0")"
db=customer-portal-dotnet-testdb-$$
net=customer-portal-dotnet-test-$$
trap 'docker rm -f "$db" >/dev/null 2>&1; docker network rm "$net" >/dev/null 2>&1' EXIT
trap 'exit 130' INT TERM
docker network create "$net" >/dev/null
docker run -d --name "$db" --network "$net" --tmpfs /var/lib/postgresql/data -e POSTGRES_PASSWORD=tests-only postgres:17 \
  -c fsync=off -c max_connections=600 >/dev/null
until docker exec "$db" pg_isready -q -h 127.0.0.1 -U postgres; do sleep 0.3; done
SDK_DOCKER_ARGS="--network $net -e TEST_DATABASE=Host=$db;Username=postgres;Password=tests-only" \
  tools/dotnet.sh test tests/Portal.Tests "$@"
