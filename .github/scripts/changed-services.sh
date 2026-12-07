#!/usr/bin/env bash
# Finds services affected by the change, including services that depend on them.
set -euo pipefail

if [ "$EVENT" = "workflow_dispatch" ]; then
  changed=$(git ls-files)
elif [ "$EVENT" = "pull_request" ]; then
  changed=$(git diff --name-only "$BASE_SHA" "$HEAD_SHA")
elif [ "$BEFORE" = "0000000000000000000000000000000000000000" ]; then
  changed=$(git ls-files)
else
  changed=$(git diff --name-only "$BEFORE" "$GITHUB_SHA")
fi

all=$(ls services)

# Changes in shared root files affect everything
global=false
if echo "$changed" | grep -qE '^(Directory\.Build\.props|[^/]+\.slnx|Dockerfile|docker-compose\.yml|docker-compose\.ci\.yml|tests/e2e/|tests/integration/|tests/OnlineArena\.TestSupport/)'; then
  global=true
fi

selected=()
for s in $all; do
  if $global || echo "$changed" | grep -q "^services/$s/"; then
	selected+=("$s")
  fi
done

# Add services that depend on an already selected service, until nothing changes
grew=true
while $grew; do
  grew=false
  for s in $all; do
	[[ " ${selected[*]:-} " == *" $s "* ]] && continue
	for d in $(jq -r '.dependsOn[]?' "services/$s/ci.json"); do
	  if [[ " ${selected[*]:-} " == *" $d "* ]]; then
		selected+=("$s"); grew=true; break
	  fi
	done
  done
done

json=$(printf '%s\n' "${selected[@]:-}" | jq -R . | jq -sc 'map(select(length > 0))')
echo "Affected services: $json"
echo "services=$json" >> "$GITHUB_OUTPUT"
if [ "$json" != "[]" ]; then echo "any=true" >> "$GITHUB_OUTPUT"; else echo "any=false" >> "$GITHUB_OUTPUT"; fi
