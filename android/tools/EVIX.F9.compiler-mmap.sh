#!/usr/bin/env bash
# F9-D3A-R3: export only the proven missing pilot extension.
set -Eeuo pipefail
export LC_ALL=C
umask 077
runtime="$PREFIX/lib/dotnet/shared/Microsoft.NETCore.App/10.0.9"
dest="$HOME/storage/downloads"
p=System.IO.MemoryMappedFiles.dll
sha=2c4169597ebd8e2146d455ad5adc338e9abebb2845119b85ef08e914395807f2
[[ -d "$dest" && -w "$dest" ]]
cd "$runtime"
printf '%s  %s\n' "$sha" "$p" | sha256sum -c
[[ "$(stat -c %s "$p")" == 39936 ]]
work=$(mktemp -d "$HOME/evix-f9-d3r3-XXXXXX")
id="f9-roslyn-mmap-$(printf '%s' "${work##*-}" | tr '[:upper:]' '[:lower:]')"
name="$id.epkg"
mkdir "$work/files"
cp "$p" "$work/files/$p"
cmp "$p" "$work/files/$p"
cd "$work"
jq -cn --arg p "$p" --arg s "$sha" '[{Path:$p,Size:39936,Sha256:$s}]' | tr -d '\n' > inventory.json
digest=$(sha256sum inventory.json | cut -d ' ' -f1)
jq -cn --arg id "$id" --arg digest "$digest" --slurpfile files inventory.json '{Format:2,Id:$id,Version:"1.0.0",Size:39936,Sha256:$digest,Dependencies:null,Files:$files[0]}' > manifest.json
zip -q "$name" manifest.json "files/$p"
unzip -tq "$name"
(set -o noclobber; cat "$name" > "$dest/$name")
cmp "$name" "$dest/$name"
echo '=== EVIX-F9-D3A-R3 ==='
printf 'PACKAGE_ID=%s\nARCHIVE=%s\nARCHIVE_SHA256=%s\nINVENTORY_SHA256=%s\nPAYLOAD_BYTES=39936\n' "$id" "$name" "$(sha256sum "$name" | cut -d ' ' -f1)" "$digest"
echo '=== REGISTER ==='
printf 'core epkg install imports/%s && epkg verify %s && runtime register %s %s && runtime verify-extensions && runtime extensions\n' "$name" "$id" "$id" "$p"
echo '=== PROFILE AND STARTUP ==='
echo 'core runtime profile System.Collections.Immutable System.Reflection.Metadata System.Runtime.Numerics System.IO.MemoryMappedFiles && epkg exec f9-d3-csc-r1-ghkqsi csc.dll -version'
echo '=== RESTORE EMPTY PROFILE EVEN IF TEST FAILS ==='
echo 'core runtime profile && runtime extensions'
echo 'EXPORT=PASS'
echo 'ANDROID_PROFILE_TEST=PENDING'
