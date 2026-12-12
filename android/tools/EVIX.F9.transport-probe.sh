#!/usr/bin/env bash
# F9-C1: create a harmless transport fixture for the existing SAF importer.
set -Eeuo pipefail
export LC_ALL=C
echo '=== EVIX-F9-C1 ==='
: "${HOME:?}"
work=$(mktemp -d "$HOME/evix-f9-c1-XXXXXX")
id=${work##*/}
name="$id.txt"
dest="$HOME/storage/downloads"
[[ -d "$dest" && -w "$dest" ]] || { echo 'DOWNLOADS_ACCESS=FAIL'; exit 1; }
printf 'EVIX-F9-C1\nFixture=%s\nEncoding=UTF-8\nPayload=Micro System — Eva Neuro\n' "$id" > "$work/$name"
sha=$(sha256sum "$work/$name" | cut -d ' ' -f1)
# Exclusive creation: never overwrite a shared file.
(set -o noclobber; cat "$work/$name" > "$dest/$name")
cmp "$work/$name" "$dest/$name"
printf 'FIXTURE=%s\nBYTES=%s\nSHA256=%s\n' "$name" "$(wc -c < "$work/$name")" "$sha"
printf 'EXPORT_PATH=%s\n' "$dest/$name"
echo 'EXPORT_BYTE_IDENTITY=PASS'
echo 'PROJECT_FILES_EXPORTED=0'
echo 'IMPORT_QUALIFICATION=PENDING'
echo 'F9_C1_EXPORT=PASS'
