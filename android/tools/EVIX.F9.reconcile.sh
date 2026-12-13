#!/usr/bin/env bash
# F9-D0: reconcile current EVIX and EV.Axml identities, without modifying sources.
set -Eeuo pipefail
export LC_ALL=C GIT_OPTIONAL_LOCKS=0
repo="$HOME/EVIX"
ref=e8eda32f30ed11ea28b6191c21ec86e4d6474a9c
echo '=== EVIX-F9-D0 ==='
git -C "$repo" cat-file -e "$ref^{commit}"
printf 'LOCAL_HEAD='; git -C "$repo" rev-parse HEAD
printf 'LOCAL_BRANCH='; git -C "$repo" branch --show-current
git -C "$repo" status --short --untracked-files=no
echo '=== CORE IDENTITIES ==='
find "$repo/bin" -type f -name EVIX.dll -exec sha256sum {} + | sort
echo '=== PUBLISHED VS WORKTREE ==='
for p in Packages.cs CommandEngine.cs android/tools/EV.Axml.cs.txt android/tools/EV.RSC.cs.txt android/tools/EV.APK.cs.txt android/tools/EV.Axml.csproj.txt; do
  printf 'FILE=%s\n' "$p"
  printf 'F9_C3='; git -C "$repo" show "$ref:$p" | sha256sum
  if [[ -f "$repo/$p" ]]; then
    printf 'CURRENT='; sha256sum "$repo/$p"
    git -C "$repo" diff --no-ext-diff --stat "$ref" -- "$p"
  fi
done
echo '=== ORIGINAL LABORATORY ==='
root="$HOME/ev-axml-hderGv"
if [[ -d "$root" ]]; then
  find "$root" -maxdepth 2 -type f \( -name '*.cs' -o -name '*.csproj' \) -not -path '*/obj/*' -not -path '*/bin/*' -exec sha256sum {} + | sort
  if [[ -f "$root/Program.cs" ]]; then
    diff -u --label published --label laboratory <(git -C "$repo" show "$ref:android/tools/EV.Axml.cs.txt") "$root/Program.cs" || [[ $? == 1 ]]
  fi
  find "$root/bin" -type f -name EV.Axml.dll -exec sha256sum {} + | sort
fi
echo '=== OTHER AXML CANDIDATES ==='
find "$HOME" -maxdepth 6 \( -type d \( -name '.*' -o -name storage -o -name node_modules -o -name obj \) -prune \) -o \( -type f \( -name EV.Axml.csproj -o -name EV.Axml.dll \) -print \) | sort -u
echo '=== COMPILER CANDIDATES ==='
sdk="$PREFIX/lib/dotnet/sdk/10.0.109"
for p in "$sdk/Roslyn/bincore/csc.dll" "$sdk/Roslyn/bincore/Microsoft.CodeAnalysis.dll" "$sdk/Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll"; do
  if [[ -f "$p" ]]; then sha256sum "$p"; else printf 'MISSING=%s\n' "$p"; fi
done
echo 'F9_D0_RECONCILIATION=COMPLETE'
echo 'SOURCE_MODIFICATIONS=0'
