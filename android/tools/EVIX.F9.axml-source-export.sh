#!/usr/bin/env bash
# F9-C3: migrate the pinned published EV.Axml/EV.RSC/EV.APT source set.
set -Eeuo pipefail
export LC_ALL=C
umask 077
repo="$HOME/EVIX"
baseline=e8eda32f30ed11ea28b6191c21ec86e4d6474a9c
localroot="$HOME/ev-axml-hderGv"
dest="$HOME/storage/downloads"
[[ -d "$dest" && -w "$dest" ]]
git -C "$repo" cat-file -e "$baseline^{commit}"
work=$(mktemp -d "$HOME/evix-f9-c3-XXXXXX")
id="f9-c3-axml-$(basename "$work" | tr '[:upper:]' '[:lower:]' | cut -c 12-)"
name="$id.epkg"
mkdir -p "$work/files"
cd "$work"
echo '=== EVIX-F9-C3 ==='
echo "SOURCE_COMMIT=$baseline"
for pair in 'EV.Axml.cs.txt:Program.cs' 'EV.Axml.csproj.txt:EV.Axml.csproj' 'EV.RSC.cs.txt:EV.RSC.cs' 'EV.APK.cs.txt:EV.APK.cs'; do
  src=${pair%%:*}
  target=${pair#*:}
  git -C "$repo" show "$baseline:android/tools/$src" > "files/$target"
  if [[ -f "$localroot/$target" ]]; then
    if cmp -s "files/$target" "$localroot/$target"; then state=IDENTICAL; else state=DIFFERENT; fi
  else state=NOT_FOUND; fi
  printf 'LOCAL_COMPARISON=%s %s\n' "$target" "$state"
done
git -C "$repo" show "$baseline:LICENSE" > files/LICENSE
printf 'Repository: desuWave/EVIX\nCommit: %s\nScope: published EV.Axml, EV.RSC and EV.APK source templates\n' "$baseline" > files/PROVENANCE.txt
paths=(EV.APK.cs EV.Axml.csproj EV.RSC.cs LICENSE PROVENANCE.txt Program.cs)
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
printf 'PACKAGE_ID=%s\nARCHIVE=%s\nARCHIVE_SHA256=%s\nINVENTORY_SHA256=%s\nPAYLOAD_BYTES=%s\n' "$id" "$name" "$(sha256sum "$name" | cut -d ' ' -f1)" "$digest" "$total"
cat records.jsonl
printf 'EVIX_INSTALL=core epkg install imports/%s\nEVIX_VERIFY=core epkg verify %s\nEVIX_PATH=core epkg path %s\n' "$name" "$id" "$id"
echo 'SOURCE_EXPORT=PASS'
echo 'LOCAL_PROJECT_MODIFIED=NO'
echo 'COMPILATION=NOT_TESTED'
echo 'IMPORT_AND_INSTALL=PENDING'
