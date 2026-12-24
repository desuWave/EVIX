#!/usr/bin/env bash
set -Eeuo pipefail
umask 077
cd "$HOME/EVIX"
echo "=== EVIX-007F9-SYNC-035-R2 ==="
test "$(git branch --show-current)" = main
git fetch origin main
test "$(git rev-parse HEAD)" = "$(git rev-parse origin/main)"
test "$(git rev-parse HEAD)" = 2dcac341d682e8ba01f102861db7cddd294e7900
sha256sum -c "$HOME/evix-007f9-evs-package-4Iv4nk/IO-989-ACCEPTED.txt.sha256"
sha256sum -c <<'HASH'
a804ba75ad8f37d9039429b77f62aef79341dd3ea8f06ed3c60fc83ca6256875  CommandEngine.cs
9aa9e481a60d95fb7a712d75b537f39d110df524e46f46e167affe8a4bb0fb4b  Packages.cs
1b4ed717e6e1087ab7706b88b5599430a81c1bd1ff03f7fe12b5bfc8520f478d  RuntimeExtensions.cs
b4c5f6f2e199394a37ea9601e7c19d203435f1e434ddd8d87e80bdc37f390e63  android/AndroidManifest.xml
e149488a39c65f672b3d5ce8a53658d204008ada0587ae6f1d9c52f8820ebedd  android/MainActivity.java
073877dc64a5d32a59357a52020ab5025d7c113cd4fdcffb4d333ef0443518d0  android/RuntimeProcess.java
f1478b0217752b60f84b8e18a385479cd41948430976c1f3badac4a71820ff2b  android/HtmlOverlay.java
91f98ebcecfe8f5c940c2ce2e58087fa586375d12ccdc8d52741d7c79717a9dd  android/SafExport.java
0c5927b30c52eb9a34edd5d54f9e3246282a48cd80ecb8773798e2defaca4275  android/build.sh
7a97d6c77d3759caa47e6052b0b8ee63abac62da98cb02ff06b4178cdf4df335  android/runtime-pack.sh
8c2b9207f9f4c300606b7a18978229a41244262f929f7ff4427cf9f929cd9163  android/evix-clr.c
2107f37627048b94544a7232afa8260780716c7aaf6ad9ee161df53bdb4bcda7  bin/Release/net10.0/EVIX.dll
HASH
bash -n android/build.sh
bash -n android/runtime-pack.sh
git diff --check
files=(.gitignore CONTRIBUTORS.md CommandEngine.cs Packages.cs README.md RuntimeExtensions.cs SECURITY.md THIRD-PARTY-NOTICES.md android/AndroidManifest.xml android/MainActivity.java android/RuntimeProcess.java android/build.sh android/evix-clr.c bin/Release/net10.0/EVIX.dll docs/ARCHITECTURE.md docs/DEVELOPMENT-HISTORY.md docs/MICRO-SYSTEM.md docs/QUALIFICATION.md docs/ROADMAP.md android/HtmlOverlay.java android/SafExport.java android/tools/EVIX.Android.007F9.qualification.md)
audit=$(mktemp -d "$HOME/evix-release-audit-XXXXXX")
printf '%s\n' "${files[@]}" | LC_ALL=C sort > "$audit/expected"
{ git diff --name-only HEAD; git ls-files --others --exclude-standard; } | LC_ALL=C sort -u > "$audit/actual"
diff -u "$audit/expected" "$audit/actual"
echo "RELEASE_ALLOWLIST=PASS"
for f in "${files[@]}"; do test -s "$f"; done
grep -Fq '0.2.28-host.9' README.md
grep -Fq '9,320,736' README.md
grep -Fq '6018bf3a6f190a0daf8cafed2748c746d08b79c84a7b3990fe7a40943d18f11f' docs/QUALIFICATION.md
grep -Fq '49/49' android/tools/EVIX.Android.007F9.qualification.md
git ls-files --error-unmatch bin/Release/net10.0/EVIX.dll >/dev/null
# Resume after a partially successful git add, without clearing the index.
git diff --cached --name-only | LC_ALL=C sort > "$audit/already-staged"
test -z "$(comm -23 "$audit/already-staged" "$audit/expected")"
for f in "${files[@]}"; do
    if [[ "$f" == bin/Release/net10.0/EVIX.dll ]]; then
        git add -f -- "$f"
    else
        git add -- "$f"
    fi
done
git diff --cached --name-only | LC_ALL=C sort > "$audit/staged"
diff -u "$audit/expected" "$audit/staged"
git diff --cached --check
# Exact, hash-pinned exception for the PEM format validator.
git show :Packages.cs > "$audit/Packages.cs"
printf '%s  %s\n' 9aa9e481a60d95fb7a712d75b537f39d110df524e46f46e167affe8a4bb0fb4b "$audit/Packages.cs" | sha256sum -c
pattern='-----BEGIN ([A-Z0-9 ]+ )?PRIVATE KEY-----|github_pat_[A-Za-z0-9_]{20,}|gh[pousr]_[A-Za-z0-9]{30,}'
matches=$(grep -nEo -- "$pattern" "$audit/Packages.cs")
test "$matches" = '2211:-----BEGIN PRIVATE KEY-----'
echo "PACKAGES_PEM_FORMAT_MARKER=EXPECTED"
for f in "${files[@]}"; do
    [[ "$f" == Packages.cs || "$f" == bin/Release/net10.0/EVIX.dll ]] && continue
    if git grep --cached -Il -E -- "$pattern" "$f"; then
        echo "CREDENTIAL_MARKER_FOUND=$f"
        exit 1
    else
        rc=$?
        test "$rc" -eq 1
    fi
done
echo "CREDENTIAL_MARKER_CHECK=PASS"
git diff --cached --stat
git config --get user.name >/dev/null
git config --get user.email >/dev/null
git commit -m "EVIX: integrate qualified 007F9 EVS and Interspace baseline" -m "Preserve Android host.9 and versionCode 39; synchronize qualified core and host, update documentation and record IO-989 acceptance."
commit=$(git rev-parse HEAD)
echo "COMMIT_CREATED=$commit"
git push origin HEAD:refs/heads/main
remote=$(git ls-remote --exit-code origin refs/heads/main | cut -f1)
test "$remote" = "$commit"
git status --short
echo "REMOTE_MAIN=$remote"
echo "PUSH_PERFORMED=YES"
echo "REMOTE_COMMIT_VERIFIED=PASS"
echo "HOST_BUILD=007F9"
echo "=== COMPLETE ==="
