#!/usr/bin/env bash
# F9-D3A-R2: export three exact pilot runtime extensions.
set -Eeuo pipefail
export LC_ALL=C
umask 077
runtime="$PREFIX/lib/dotnet/shared/Microsoft.NETCore.App/10.0.9"
dest="$HOME/storage/downloads"
[[ -d "$dest" && -w "$dest" ]]
cd "$runtime"
sha256sum -c <<'EOF'
827ac84cb52b5d098a184e4189182d78c62e477f7ab3cff3800d0a1caf250240  System.Collections.Immutable.dll
6a185a5ebce9abefb1de9abb58fe9e40932460193b2b5db21cea1682209e9621  System.Reflection.Metadata.dll
98514d6b30838607df098b727fb3dbe2963181a3cb795f778b12738b9620e3f2  System.Runtime.Numerics.dll
EOF
work=$(mktemp -d "$HOME/evix-f9-d3r2-XXXXXX")
id="f9-roslyn-runtime-$(printf '%s' "${work##*-}" | tr '[:upper:]' '[:lower:]')"
name="$id.epkg"
mkdir "$work/files"
paths=(System.Collections.Immutable.dll System.Reflection.Metadata.dll System.Runtime.Numerics.dll)
sizes=(241152 493568 135168)
for i in "${!paths[@]}"; do
 p="${paths[i]}"
 [[ "$(stat -c %s "$p")" == "${sizes[i]}" ]]
 cp "$p" "$work/files/$p"
 cmp "$p" "$work/files/$p"
done
cd "$work"
total=0
for p in "${paths[@]}"; do
 size=$(stat -c %s "files/$p")
 sha=$(sha256sum "files/$p" | cut -d ' ' -f1)
 total=$((total+size))
 jq -cn --arg p "$p" --arg s "$sha" --argjson n "$size" '{Path:$p,Size:$n,Sha256:$s}'
done > records.jsonl
jq -cs '.' records.jsonl | tr -d '\n' > inventory.json
digest=$(sha256sum inventory.json | cut -d ' ' -f1)
jq -cn --arg id "$id" --arg digest "$digest" --argjson size "$total" --slurpfile files inventory.json '{Format:2,Id:$id,Version:"1.0.0",Size:$size,Sha256:$digest,Dependencies:null,Files:$files[0]}' > manifest.json
entries=(manifest.json)
for p in "${paths[@]}"; do entries+=("files/$p"); done
zip -q "$name" "${entries[@]}"
unzip -tq "$name"
(set -o noclobber; cat "$name" > "$dest/$name")
cmp "$name" "$dest/$name"
echo '=== EVIX-F9-D3A-R2 ==='
cat records.jsonl
printf 'PACKAGE_ID=%s\nARCHIVE=%s\nARCHIVE_SHA256=%s\nINVENTORY_SHA256=%s\nPAYLOAD_BYTES=%s\n' "$id" "$name" "$(sha256sum "$name" | cut -d ' ' -f1)" "$digest" "$total"
echo '=== EVIX INSTALL AND REGISTER (INITIALLY DISABLED) ==='
printf 'core epkg install imports/%s && epkg verify %s' "$name" "$id"
for p in "${paths[@]}"; do printf ' && runtime register %s %s' "$id" "$p"; done
printf ' && runtime verify-extensions && runtime extensions\n'
echo '=== EVIX PROFILE TEST (GLOBAL, RESTORE EMPTY PROFILE AFTER TEST) ==='
echo 'core runtime profile System.Collections.Immutable System.Reflection.Metadata System.Runtime.Numerics && runtime extensions && epkg exec f9-d3-csc-r1-ghkqsi csc.dll -version'
echo '=== EVIX RESTORE (SEPARATE COMMAND EVEN IF TEST FAILS) ==='
echo 'core runtime profile && runtime extensions'
echo 'EXPORT=PASS'
echo 'ANDROID_PROFILE_TEST=PENDING'
