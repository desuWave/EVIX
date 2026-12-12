#!/usr/bin/env bash
# F9-B: classify migration candidates without copying or changing source trees.
set -Eeuo pipefail
export LC_ALL=C
export GIT_OPTIONAL_LOCKS=0
echo "=== EVIX-F9-B ==="
echo "=== MIGRATION CLASSIFICATION ==="
: "${HOME:?}" "${PREFIX:?}"
echo "=== PROJECT ROOTS ==="
for rel in EVIX EVI-ES/Eva_Neuro Projects/JAV FireURQ.Porter-Android FireURQ.Porter-MS-GitHub; do
  root="$HOME/$rel"
  if [[ ! -d "$root" ]]; then printf "ROOT=%s MISSING\n" "$rel"; continue; fi
  printf "ROOT=%s SIZE_KIB=%s\n" "$rel" "$(du -sk "$root" | cut -f1)"
  if git -C "$root" rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    printf "HEAD="; git -C "$root" rev-parse HEAD
    printf "BRANCH="; git -C "$root" rev-parse --abbrev-ref HEAD
    printf "TRACKED_CHANGES="; git -C "$root" status --porcelain --untracked-files=no | wc -l
    printf "UNTRACKED_FILES="; git -C "$root" ls-files --others --exclude-standard -z | tr -cd "\000" | wc -c
  fi
done
echo "=== EXPERIMENT GROUPS (PRESERVE) ==="
shopt -s nullglob
for family in evi-ale evi-nle evi-ise evi-refactor ms-engine-build fireurq-android ev-axml evix00 fatex-; do
  count=0; total=0
  for root in "$HOME"/"$family"*; do
    [[ -d "$root" && ! -L "$root" ]] || continue
    size=$(du -sk "$root" | cut -f1)
    total=$((total + size)); count=$((count + 1))
  done
  printf "GROUP=%s ROOTS=%s SIZE_KIB=%s POLICY=PRESERVE\n" "$family" "$count" "$total"
done
echo "=== TOOLCHAIN RELOCATION PROBES ==="
for tool in dotnet gcc gcc-15 g++ ld as ar git bash java javac d8 zipalign apksigner; do
  if ! path=$(command -v "$tool"); then printf "TOOL=%s MISSING\n" "$tool"; continue; fi
  real=$(realpath "$path")
  printf "TOOL=%s PATH=%s\n" "$tool" "$real"
  if readelf -h "$real" >/dev/null 2>&1; then
    readelf -lW "$real" | grep -F "Requesting program interpreter" || true
    readelf -dW "$real" | grep -E "NEEDED|RPATH|RUNPATH" || true
  else
    printf "FORMAT="; file -b "$real"
  fi
done
echo "=== SDK FOOTPRINT ==="
for root in "$PREFIX/lib/dotnet" "$PREFIX/lib/jvm" "$PREFIX/lib/gcc" "$PREFIX/include" "$PREFIX/var/lib/dpkg"; do
  if [[ -d "$root" ]]; then du -sk "$root"; fi
done
echo "=== OWN ANDROID TOOL CANDIDATES ==="
find "$HOME" -mindepth 1 -maxdepth 6 \( -type d \( -name ".*" -o -name storage -o -name node_modules -o -name bin -o -name obj \) -prune \) -o \( -type f \( -iname "EV.Axml.csproj" -o -iname "EV.RSC.csproj" -o -iname "EV.APT.csproj" \) -print \) | sort -u
echo "=== EVIX BASELINE ==="
git -C "$HOME/EVIX" rev-parse HEAD
echo "POLICY=NO_BLIND_PREFIX_COPY"
echo "NATIVE_RELOCATION=NOT_QUALIFIED"
echo "FILES_MIGRATED=0"
echo "PACKAGES_INSTALLED=0"
echo "F9_B_CLASSIFICATION=COMPLETE"
