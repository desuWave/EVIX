#!/usr/bin/env bash
# F9-D3B-R1: add observed compilation dependency, retaining startup baseline.
set -Eeuo pipefail
export LC_ALL=C
umask 077
lab="$HOME/evix-f9-d2-VrA4X2"
runtime="$PREFIX/lib/dotnet/shared/Microsoft.NETCore.App/10.0.9"
dest="$HOME/storage/downloads"
[[ -d "$dest" && -w "$dest" ]]
cd "$lab"
sha256sum -c <<'EOF'
a157b39493d8dee7fefafd93e71c56a7d89ce47dbed7af01d3f5ccf06ee0267e  compiler/Microsoft.CodeAnalysis.CSharp.dll
8c9daebf0e8f281d4043b0663dbe0d3d34f2f7e30ac6e7d4b9b0e836775e7a8a  compiler/Microsoft.CodeAnalysis.dll
1efbddef7289cffa05e027551ed9ddec2b798a94c85fa9220c3927db08e4bf50  compiler/csc.deps.json
1fc98da71c0042df83065726abcb7ed9904e9017838242a9ef08ce5139c251e5  compiler/csc.dll
b401ddcc7a015937d345b42c2daffeff82d75b878d483582725d12fd52919038  compiler/csc.runtimeconfig.json
57a09b18571e4574a86b1205ae2ff113046562e5cf1024769f82eceb023ba9ab  Probe.cs
EOF
work=$(mktemp -d "$HOME/evix-f9-d3b1-XXXXXX")
id="f9-d3b-csc-r1-$(printf '%s' "${work##*-}" | tr '[:upper:]' '[:lower:]')"
name="$id.epkg"
mkdir "$work/files"
cp compiler/* Probe.cs "$work/files/"
cp "$runtime/System.Text.Encoding.CodePages.dll" "$work/files/"
cmp "$runtime/System.Text.Encoding.CodePages.dll" "$work/files/System.Text.Encoding.CodePages.dll"
cp "$runtime/System.Threading.Tasks.Parallel.dll" "$work/files/"
cmp "$runtime/System.Threading.Tasks.Parallel.dll" "$work/files/System.Threading.Tasks.Parallel.dll"
printf '%s  %s\n' 6a84ee3fd414e68c0b94b6d23376f8e15acecc222e10017e3c47fabe64fe9370 "$work/files/System.Text.Encoding.CodePages.dll" | sha256sum -c
cd "$work"
paths=(Microsoft.CodeAnalysis.CSharp.dll Microsoft.CodeAnalysis.dll Probe.cs System.Text.Encoding.CodePages.dll System.Threading.Tasks.Parallel.dll csc.deps.json csc.dll csc.runtimeconfig.json)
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
entries=(manifest.json)
for p in "${paths[@]}"; do entries+=("files/$p"); done
zip -q "$name" "${entries[@]}"
unzip -tq "$name"
(set -o noclobber; cat "$name" > "$dest/$name")
cmp "$name" "$dest/$name"
echo '=== EVIX-F9-D3B-R1 ==='
cat records.jsonl
printf 'PACKAGE_ID=%s\nARCHIVE=%s\nARCHIVE_SHA256=%s\nINVENTORY_SHA256=%s\nPAYLOAD_BYTES=%s\n' "$id" "$name" "$(sha256sum "$name" | cut -d ' ' -f1)" "$digest" "$total"
printf 'core epkg install imports/%s && epkg verify %s\n' "$name" "$id"
printf 'core mkdir f9-d3b-r1 && runtime profile System.Collections.Immutable System.Reflection.Metadata System.Runtime.Numerics System.IO.MemoryMappedFiles && epkg exec %s csc.dll -nologo -noconfig -nostdlib -target:exe -deterministic+ -out:/data/data/org.evix.android/files/home/f9-d3b-r1/Probe.dll -r:/data/user/0/org.evix.android/files/evruntime/System.Private.CoreLib.dll -r:/data/user/0/org.evix.android/files/evruntime/System.Runtime.dll -r:/data/user/0/org.evix.android/files/evruntime/System.Console.dll Probe.cs && ls f9-d3b-r1\n' "$id"
echo 'core runtime profile && runtime extensions'
echo 'EXPORT=PASS'
echo 'PREVIOUS_PACKAGE_RETAINED=YES'
echo 'COMPILER_EXECUTION=PENDING'
