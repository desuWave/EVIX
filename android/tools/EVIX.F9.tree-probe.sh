#!/usr/bin/env bash
# F9-C2: data-only EPKG format 2 transport fixture.
set -Eeuo pipefail
export LC_ALL=C
umask 077
work=$(mktemp -d "$HOME/evix-f9-c2-XXXXXX")
id="f9-c2-$(basename "$work" | tr '[:upper:]' '[:lower:]' | cut -c 12-)"
name="$id.epkg"
dest="$HOME/storage/downloads"
[[ -d "$dest" && -w "$dest" ]]
mkdir -p "$work/files/src" "$work/files/data"
printf 'EVIX F9-C2 structured transport\n' > "$work/files/README.txt"
printf 'namespace Transport; public static class Probe { public const int Value = 989; }\n' > "$work/files/src/Probe.cs"
printf '\000\001\177\200\377' > "$work/files/data/binary.dat"
: > "$work/files/data/empty.dat"
cd "$work"
paths=(README.txt data/binary.dat data/empty.dat src/Probe.cs)
total=0
for p in "${paths[@]}"; do
  size=$(wc -c < "files/$p" | tr -d '[:space:]')
  sha=$(sha256sum "files/$p" | cut -d ' ' -f1)
  total=$((total+size))
  jq -cn --arg p "$p" --arg s "$sha" --argjson n "$size" '{Path:$p,Size:$n,Sha256:$s}'
done > records.jsonl
jq -cs '.' records.jsonl | tr -d '\n' > inventory.json
digest=$(sha256sum inventory.json | cut -d ' ' -f1)
jq -cn --arg id "$id" --arg digest "$digest" --argjson size "$total" --slurpfile files inventory.json '{Format:2,Id:$id,Version:"1.0.0",Size:$size,Sha256:$digest,Dependencies:null,Files:$files[0]}' > manifest.json
zip -q "$name" manifest.json files/README.txt files/data/binary.dat files/data/empty.dat files/src/Probe.cs
unzip -tq "$name"
(set -o noclobber; cat "$name" > "$dest/$name")
cmp "$name" "$dest/$name"
echo '=== EVIX-F9-C2 ==='
printf 'PACKAGE_ID=%s\nARCHIVE=%s\nARCHIVE_SHA256=%s\nINVENTORY_SHA256=%s\nPAYLOAD_BYTES=%s\n' "$id" "$name" "$(sha256sum "$name" | cut -d ' ' -f1)" "$digest" "$total"
cat records.jsonl
printf 'EVIX_INSTALL=core epkg install imports/%s\nEVIX_VERIFY=core epkg verify %s\nEVIX_PATH=core epkg path %s\n' "$name" "$id" "$id"
echo 'EXPORT=PASS'
echo 'IMPORT_AND_INSTALL=PENDING'
