#!/usr/bin/env bash
# F9-D4-R2: preserve and export the previously reconciled EV.Axml revision.
set -Eeuo pipefail
export LC_ALL=C
umask 077
repo="$HOME/EVIX"
src="$HOME/ev-axml-hderGv"
dest="$HOME/storage/downloads"
echo '=== EVIX-F9-D4-R2 SOURCE RECONCILIATION ==='
[[ -d "$src" && -d "$dest" && -w "$dest" ]]
cd "$src"
find . -maxdepth 1 -type f -printf '%f\n' | sort
sha256sum Program.cs ApkReader.cs ResourceCompiler.cs EV.Axml.csproj
if ! sha256sum -c <<'EOF'
2fd56d983ae5f35bcb6797f4ea3059ced7d99a494f47944909b19415c52935dc  Program.cs
6d4232ae07951f092ed29936c21d4582456fba395ce2563b5dc142fefa3e8e60  ApkReader.cs
7401ad246cc2082c15a2e22b1f499cd2581cd2cb2bedcd3e013757e6ee661ccc  ResourceCompiler.cs
031da6a6f6d810b9f23ffe7818f3acefb7b0ff54b0eb8c6752735ad58d254904  EV.Axml.csproj
EOF
then
  echo 'SOURCE_IDENTITY=CHANGED'
  echo 'EXPORT=BLOCKED'
  exit 1
fi
echo 'SOURCE_IDENTITY=PASS'
work=$(mktemp -d "$HOME/evix-f9-d4-r2-XXXXXX")
id="f9-axml-r2-$(printf '%s' "${work##*-}" | tr '[:upper:]' '[:lower:]')"
name="$id.epkg"
mkdir "$work/files"
cp Program.cs EV.Axml.csproj "$work/files/"
cp ApkReader.cs "$work/files/EV.APK.cs"
cp ResourceCompiler.cs "$work/files/EV.RSC.cs"
cd "$work"
sha256sum -c <<'EOF'
2fd56d983ae5f35bcb6797f4ea3059ced7d99a494f47944909b19415c52935dc  files/Program.cs
6d4232ae07951f092ed29936c21d4582456fba395ce2563b5dc142fefa3e8e60  files/EV.APK.cs
7401ad246cc2082c15a2e22b1f499cd2581cd2cb2bedcd3e013757e6ee661ccc  files/EV.RSC.cs
031da6a6f6d810b9f23ffe7818f3acefb7b0ff54b0eb8c6752735ad58d254904  files/EV.Axml.csproj
EOF
git -C "$repo" show e8eda32f30ed11ea28b6191c21ec86e4d6474a9c:LICENSE > files/LICENSE
printf '%s\n' 'EVIX-F9-D4-R2' 'Source: local EV.Axml snapshot reconciled in F9-D0/D1' "Source directory: $src" 'Published ancestor: e8eda32f30ed11ea28b6191c21ec86e4d6474a9c' 'ApkReader.cs -> EV.APK.cs' 'ResourceCompiler.cs -> EV.RSC.cs' 'Original files unchanged; source hashes verified.' > files/PROVENANCE
mapfile -t paths < <(find files -maxdepth 1 -type f -printf '%f\n' | sort)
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
cat records.jsonl
printf 'PACKAGE_ID=%s\nARCHIVE=%s\nARCHIVE_SHA256=%s\nINVENTORY_SHA256=%s\nPAYLOAD_BYTES=%s\n' "$id" "$name" "$(sha256sum "$name" | cut -d ' ' -f1)" "$digest" "$total"
printf 'core epkg install imports/%s && epkg verify %s\n' "$name" "$id"
echo 'EXPORT=PASS'
echo 'ANDROID_COMPILATION=PENDING'
