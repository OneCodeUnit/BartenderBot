#!/usr/bin/env bash
docker run --rm --network none --read-only --tmpfs /tmp --cap-drop ALL \
  --security-opt no-new-privileges:true --mount type=volume,target=/app/data \
  --entrypoint /bin/sh application:ci -ec '
    test "$(id -u)" -ne 0
    touch /app/data/write-check
    status=0
    output=$(timeout 10s dotnet BartenderBot.dll 2>&1) || status=$?
    echo "$output"
    test "$status" -eq 1
    echo "$output" | grep -q DISCORD_TOKEN
  '
