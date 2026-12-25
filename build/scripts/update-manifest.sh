#!/usr/bin/env bash
set -euo pipefail

hashes='{}'
for runtime in "$1-x64" "$1-arm64"; do
  zip="packages/sourcegit_${VERSION}.${runtime}.zip"
  unzip -tq "$zip"
  if [[ "$runtime" == win-* ]]; then
    unzip -Z1 "$zip" | grep -Fx "SourceGit/SourceGit.Updater.exe"
  else
    unzip -Z1 "$zip" | grep -Fx "SourceGit.app/Contents/MacOS/SourceGit.Updater"
  fi
  digest=$(sha256sum "$zip" | cut -d' ' -f1)
  hashes=$(jq --arg key "$runtime" --arg value "$digest" '.[$key]=$value' <<< "$hashes")
done
jq -n --arg tag "$TAG" --arg date "$(date -u +%FT%TZ)" --argjson hashes "$hashes" \
  --rawfile body 改动.md '{tag_name:$tag, published_at:$date, hashes:$hashes, body:$body}' > "packages/$2"
