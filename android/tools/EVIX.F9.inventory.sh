#!/usr/bin/env bash
# EVIX F9-A: read-only migration inventory. Run from Termux.
set -Eeuo pipefail
export LC_ALL=C
printf '=== EVIX-F9-A ===\n=== MIGRATION INVENTORY ===\n'
printf 'ARCH='; uname -m
printf 'ANDROID_API='; /system/bin/getprop ro.build.version.sdk
printf '=== TOOL AVAILABILITY ===\n'
for tool in dotnet git bash gcc gcc-15 g++ ld as ar objcopy make cmake java javac d8 zip unzip zipalign apksigner termux-clipboard-set; do
    if command -v "$tool" >/dev/null 2>&1; then
        printf 'TOOL=%s AVAILABLE\n' "$tool"
    else
        printf 'TOOL=%s MISSING\n' "$tool"
    fi
done
printf '=== DOTNET ===\n'
if command -v dotnet >/dev/null 2>&1; then
    dotnet --list-sdks
    dotnet --list-runtimes
fi
printf '=== PACKAGE INVENTORY ===\n'
if command -v dpkg-query >/dev/null 2>&1; then
    dpkg-query -W -f='${Package}\t${Version}\n' | sort
else
    printf 'PACKAGE_INVENTORY=UNAVAILABLE\n'
fi
printf '=== PROJECT INVENTORY (HOME, DEPTH 4) ===\n'
# Do not follow symlinks, enter hidden directories, or inspect credentials.
# Print only repository/project directories, not file contents or remote URLs.
find "$HOME" -mindepth 1 -maxdepth 4 \( -name .git -print -prune \) -o \( -type d \( -name '.*' -o -name storage -o -name bin -o -name obj -o -name test -o -name node_modules \) -prune \) -o \( -type f -name '*.csproj' -print \) |
while IFS= read -r item; do
    case "$item" in
        */.git) printf 'REPO=%s\n' "${item%/.git}" ;;
        *) printf 'CSPROJ=%s\n' "$item" ;;
    esac
done | sort -u
printf '=== STORAGE ===\n'
df -k "$HOME" "$PREFIX"
printf '=== EVIX LOCAL BASELINE ===\n'
git -C "$HOME/EVIX" rev-parse HEAD
if [ -z "$(git -C "$HOME/EVIX" status --porcelain)" ]; then
    printf 'EVIX_WORKTREE=CLEAN\n'
else
    printf 'EVIX_WORKTREE=MODIFIED\n'
fi
printf 'FILES_MIGRATED=0\nPACKAGES_INSTALLED=0\nTERMUX_REMOVED=NO\n'
printf 'F9_A_INVENTORY=COMPLETE\n=== COMPLETE ===\n'
