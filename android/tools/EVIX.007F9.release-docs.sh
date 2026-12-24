#!/usr/bin/env bash
set -Eeuo pipefail
umask 077
cd "$HOME/EVIX"
work="$HOME/evix-007f9-evs-package-4Iv4nk"
sha256sum -c "$work/IO-989-ACCEPTED.txt.sha256"
test "$(git branch --show-current)" = main
git diff --cached --quiet
sha256sum -c <<'HASH'
a804ba75ad8f37d9039429b77f62aef79341dd3ea8f06ed3c60fc83ca6256875  CommandEngine.cs
9aa9e481a60d95fb7a712d75b537f39d110df524e46f46e167affe8a4bb0fb4b  Packages.cs
1b4ed717e6e1087ab7706b88b5599430a81c1bd1ff03f7fe12b5bfc8520f478d  RuntimeExtensions.cs
e149488a39c65f672b3d5ce8a53658d204008ada0587ae6f1d9c52f8820ebedd  android/MainActivity.java
2107f37627048b94544a7232afa8260780716c7aaf6ad9ee161df53bdb4bcda7  bin/Release/net10.0/EVIX.dll
HASH
backup=$(mktemp -d "$HOME/evix-007f9-docs-backup-XXXXXX")
tar -czf "$backup/documentation.tar.gz" README.md CONTRIBUTORS.md SECURITY.md THIRD-PARTY-NOTICES.md .gitignore docs android/tools/*.md
gzip -t "$backup/documentation.tar.gz"
sha256sum "$backup/documentation.tar.gz" > "$backup/documentation.tar.gz.sha256"
echo "DOCUMENTATION_BACKUP=$backup"
# Refuse to overwrite independent documentation changes.
git diff --quiet HEAD -- README.md CONTRIBUTORS.md SECURITY.md THIRD-PARTY-NOTICES.md .gitignore docs
test ! -e android/tools/EVIX.Android.007F9.qualification.md
cat > README.md <<'EOF'
# EVIX

**Micro System — Compact Extensible Computing Environment**

EVIX is an Android-oriented computational environment designed for compactness, extensibility and practical execution independence. It provides infrastructure for human users and is intended to support future autonomous AI systems, including Eva Neuro (EVI).

## Current qualified baseline

EVIX.Android 0.2.28-host.9 — Host 007F9.

| Metric | Value |
|---|---:|
| Android versionCode | 39 |
| APK | 9,320,736 bytes |
| Managed core | 283,648 bytes |
| Native CLR host | 18,432 bytes |
| GNU process supervisor | 18,328 bytes |
| Combined execution components | 320,408 bytes |
| Base managed runtime | 39 assemblies |
| Registered runtime extensions | 4 |
| Verified installed packages | 15 |
| Minimum / target Android API | 26 / 36 |
| Qualified ABI | arm64-v8a |

Combined execution components exclude the runtime, Java host and APK resources. EVS integration added 2,560 bytes to the managed core without increasing the final APK size.

## Functionality

- C# command interpreter, pipelines, native CoreCLR hosting, persistent and one-shot sessions.
- GNU process supervision and terminal sessions.
- EPKG packages, zero-copy runtime extensions, atomic profiles and component leases.
- Android SAF import and export, local HTML overlays and APK management.
- EVS v1 script verification and execution.
- Persistent Interspace hierarchy, geometry, transforms, materials, textures, temporal evaluation and software rendering.
- Android frame presentation and independent binary manifest/resource tooling without AAPT2.

## Quick start

In the Android host:

    core help
    core epkg list
    core space list
    present selftest

Import a UTF-8 EVS file using the host import command. Example contents:

    echo EVIX_BEGIN
    version
    epkg list
    runtime verify-extensions
    space list
    @finally
    echo EVIX_COMPLETE

Then execute:

    core script verify imports/example.evs
    core script run imports/example.evs

EVS stops the body on failure and attempts all finalization commands during ordinary managed execution. Forced termination is not covered.

## Qualification and roadmap

The EVS-integrated 007F9 passed 49 comparative core tests, preserved 55 APK components and was deployed on Android with its existing application UID. All 15 packages and four extensions passed integrity verification. EVS normal execution, failure semantics and syntax prevalidation passed.

F9 migration is active; independent EV.Axml R2 functional qualification is next. F10 is a development scope, not a new Android host. EVIX is not yet a complete replacement for Termux.

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Micro System and IO-989](docs/MICRO-SYSTEM.md)
- [Qualification](docs/QUALIFICATION.md)
- [007F9 qualification record](android/tools/EVIX.Android.007F9.qualification.md)
- [Roadmap](docs/ROADMAP.md)
- [Development history](docs/DEVELOPMENT-HISTORY.md)
- [Security](SECURITY.md)
- [Third-party notices](THIRD-PARTY-NOTICES.md)

## Contributors

- **Once N (Once)** — Project Founder & Development Coordinator.
- **Janna (chan989/jnhen)** — AI Development Collaborator, based on ChatGPT by OpenAI.

The project acknowledges human-directed development, AI-generated source code and practical qualification. See [Contributors](CONTRIBUTORS.md).

## License

EVIX-owned source code is licensed under the [MIT License](LICENSE). Third-party components retain their original licenses, copyright notices and applicable distribution conditions.
EOF
cat >> docs/ARCHITECTURE.md <<'EOF'

## Host 007F9 and EVS v1

The accepted host is 0.2.28-host.9, versionCode 39, package org.evix.android.

    script verify FILE
    script run FILE

EVS parses the entire file before execution. Limits: initial size 1 MiB, 4,096 physical lines, 65,536 characters per decoded line, strict UTF-8 with optional initial BOM. Blank lines and full-line comments are ignored. One command stage per line is permitted; pipelines and multi-command jobs are rejected. At most one nonempty @finally section is allowed. Recursive scripts and selected interactive, process-control and clipboard commands are rejected. The script command itself cannot be piped or redirected.

Verification does not validate every argument or resource. Body execution stops on first failure; all cleanup commands are attempted during ordinary execution. The body failure takes precedence over cleanup failure, otherwise the first cleanup failure determines the result. File or syntax failure returns 2. EVS is not a sandbox.

## Interspace

Persistent scene data in application HOME supports hierarchical transforms, profiles, mesh geometry, materials, UV textures, orthographic and perspective software rendering, temporal evaluation, live views and capture.

Command families: create, nest, transform, orient, clear, remove, save, apply, list, profiles, compose, matrix, mesh, material, unmesh, geometry, uv, texture, texel, untexture, textureinfo, render, lit, clock, motion, time, at, stream, view, live, unlive, liveinfo, capture.

    space stream WIDTH HEIGHT START STEP COUNT [CAMERA]
    present WIDTH HEIGHT START STEP COUNT [CAMERA]

Frame transport uses EVIX_RGBA_BASE64_V1. The host consumes the stream for Android presentation. This is not a claim of hardware-accelerated rendering.

## Android transport and APK management

SAF import does not overwrite existing destinations. It records sizes and SHA-256 digests. HOME and knowledge export are supported; full restoration is not qualified.

Host commands include import, import verify, export home, export knowledge, html, present, apk status, apk permit, apk permit request, apk preflight FILE, apk install FILE, apk install-status, apk sessions and apk cancel ID.

Internal APK preflight requires exact signer continuity, matching package identity, compatible minimum SDK and strictly greater versionCode. The system installer successfully updated 007F9 at unchanged versionCode 39; the internal policy remains unchanged.

The build uses Java, D8, EV.Axml, EV.RSC, ZIP, alignment and apksigner. Qualified native components can be reused. Byte-identical rebuilds in other environments are not guaranteed.
EOF
cat >> docs/MICRO-SYSTEM.md <<'EOF'

## IO-989

Preserve a qualified reference, isolate a candidate, measure practical improvements and regression behavior, reject demonstrated regressions and accept within the verified scope. Retain backups until sufficient qualification.

| Component | Prior 007F9 | Accepted 007F9 |
|---|---:|---:|
| Managed core | 281,088 B | 283,648 B |
| Native CLR host | 18,432 B | 18,432 B |
| Native PTY | 18,328 B | 18,328 B |
| APK | 9,320,736 B | 9,320,736 B |

EVS adds qualified functionality with zero final APK growth. This does not imply arbitrary future features will have zero size cost.
EOF
# Preserve the previous qualification document as historical evidence in place.
tmp=$(mktemp)
cat > "$tmp" <<'EOF'
# Current EVIX qualification — 007F9

Host 0.2.28-host.9, versionCode 39. IO-989 accepted within the recorded scope.

| Check | Result |
|---|---|
| Comparative core tests | 49/49 |
| Reconstructed host instruction records | 11,403/11,403 |
| Preserved APK components | 55/55 |
| Installed packages | 15/15 |
| Runtime extensions | 4/4 |
| Imported files | 22/22 |
| Android deployment | PASS |
| EVS normal execution, body and cleanup failure, syntax prevalidation | PASS |
| Presentation RGBA/ARGB self-test | PASS |

APK SHA-256: 6018bf3a6f190a0daf8cafed2748c746d08b79c84a7b3990fe7a40943d18f11f

Core SHA-256: 2107f37627048b94544a7232afa8260780716c7aaf6ad9ee161df53bdb4bcda7

See [007F9 qualification](../android/tools/EVIX.Android.007F9.qualification.md). Host instruction equivalence was checked before updating embedded core verification constants. Historical Java formatting was not reproduced exactly. Forced termination, full restoration and arbitrary workloads remain unqualified. EV.Axml R2 functional qualification is pending. Raw logs remain private.

---

## Historical 007F8 record

EOF
cat docs/QUALIFICATION.md >> "$tmp"
cat "$tmp" > docs/QUALIFICATION.md
cat > docs/ROADMAP.md <<'EOF'
# EVIX development roadmap

## F8 — Runtime infrastructure

Qualified historical milestone: extended runtime, atomic profiles, component leases, protected removal, concurrent transactions and persistent sessions.

## F9 — Termux migration

Active. Host 007F9, 0.2.28-host.9.

| Stage | Status |
|---|---|
| F9-A inventory | Qualified |
| F9-B classification | Qualified |
| F9-C1 file transport | Qualified |
| F9-C2 structured transport | Qualified |
| F9-C3 component source transport | Qualified |
| F9-D0 reconciliation | Qualified |
| F9-D1/D2 compiler preparation | Qualified |
| F9-D3 independent C# compilation | Qualified |
| F9-D4-R1 EV.Axml and APK fixtures | Qualified |
| F9-D4-R2 reconciled EV.Axml | Functional qualification pending |
| F9-E real project migration | Pending |
| F9-F independent qualification | Pending |

Existing resources remain available until replacements are qualified. EVS and Interspace integration is accepted within its tested scope. Next: qualify the independently compiled EV.Axml R2, package it inside EVIX and continue migration.

## F10 — Independent development environment

Future objectives: independent source workflows, compilers, build tools, package distribution and infrastructure for autonomous AI systems.

F10 denotes development scope, not authorization for a replacement Android host. Host 007F9 remains the authorized baseline. Full Termux independence and autonomous development are not yet established.
EOF
cat >> docs/DEVELOPMENT-HISTORY.md <<'EOF'

## Qualified milestone 007F9 — December 2026

EVS and Interspace development lines were reconciled. The merged core passed 49 comparative tests. Reconstructed Android host instructions and normalized disassembly matched the reference before core integrity constants were updated. The APK preserved 55 components and remained 9,320,736 bytes.

System installation at unchanged versionCode 39 preserved application UID and package environment. All 15 packages and four runtime extensions passed integrity verification. EVS normal execution, failure handling and syntax prevalidation passed. IO-989 accepted the candidate within the recorded scope. Independent EV.Axml R2 functional qualification remains pending.
EOF
cat >> SECURITY.md <<'EOF'

## EVS, APK management and backups

EVS is not a sandbox. Execute only trusted scripts; allowed commands can change application-owned data. Finalization is not guaranteed after forced termination or power loss.

EV.APT structural validation is not cryptographic signature verification; the qualified build uses apksigner. Android controls installation authorization. HOME exports can contain private data. Never publish recovery archives, signing keys, SSH keys, credentials or private logs. Archive integrity is not proof of full restoration.
EOF
cat >> THIRD-PARTY-NOTICES.md <<'EOF'

## 007F9 EVS integration

All 39 managed runtime assemblies and nine packaged native libraries were preserved byte-for-byte relative to the preceding 007F9 APK. No native component was rebuilt and no new third-party runtime dependency was introduced by this integration. Existing notices remain applicable. Source publication and binary distribution are separate licensing considerations; this does not establish a complete binary redistribution audit.
EOF
cat >> CONTRIBUTORS.md <<'EOF'

## 007F9 integration

Once coordinated integration, ran build and device qualification procedures, supplied evidence and directed publication. Janna contributed engineering code, reconciliation procedures, analysis and documentation. No autonomous source-code authorship by Eva Neuro is claimed for this milestone.
EOF
cat > android/tools/EVIX.Android.007F9.qualification.md <<'EOF'
# EVIX.Android — 007F9 Qualification

December 2026. Host 0.2.28-host.9, versionCode 39, org.evix.android. Qualified device API 36, arm64-v8a.

| Component | Bytes |
|---|---:|
| APK | 9,320,736 |
| Core | 283,648 |
| Native CLR | 18,432 |
| Native PTY | 18,328 |
| DEX | 130,712 |

APK SHA-256: 6018bf3a6f190a0daf8cafed2748c746d08b79c84a7b3990fe7a40943d18f11f

Core SHA-256: 2107f37627048b94544a7232afa8260780716c7aaf6ad9ee161df53bdb4bcda7

Native PTY SHA-256: ebe3c6997fbd43b71b1633a9e9c35f01d64d7b04534d769c07f7a64080944c87

Previous APK SHA-256: 98c293fc48be89a9f186e51257f52f1de1888f533f4210376a471de5a142747e

| Check | Result |
|---|---|
| Core comparisons | 49/49 |
| Host reconstruction instruction records | 11,403/11,403 |
| Normalized disassembly | Identical |
| Preserved APK components | 55/55 |
| APK size growth | 0 bytes |
| Native rebuilds / new permissions | 0 / 0 |
| APK v2/v3 signature and signer continuity | PASS |
| Android deployment and UID preservation | PASS |
| Package integrity | 15/15 |
| Runtime extension integrity | 4/4 |
| Import integrity | 22/22 |
| EVS normal execution | PASS |
| EVS body and finalization failure | PASS |
| EVS syntax prevalidation | PASS |
| Presentation pixel conversion | PASS |

Body failure stopped remaining body commands; cleanup ran. Cleanup failure did not prevent subsequent cleanup commands. Invalid multi-command lines were rejected before execution. The system installer accepted unchanged versionCode 39; internal preflight still requires a higher code.

Host comparison preceded core hash and size changes. Remaining reconstruction differences were source-line debug metadata and derived checksums. Historical source formatting was not reproduced exactly.

Evidence: SYNC-006-R1 backup; 009–013 core qualification; 017–023 host reconstruction; 024–026 packaging; 027 deployment; 028–030-R1 EVS and package qualification; 031 acceptance; 033 source synchronization.

Previous baseline and backups retained. Full restore, forced termination and arbitrary workloads are not qualified. Raw logs remain private. Next: F9-D4-R2.
EOF
cat >> .gitignore <<'EOF'

# Private development and recovery artifacts
*.bak
*.tar.gz
*.tar.gz.zip
*.p12
*.jks
*.keystore
*.pem
*.key
.env
.env.*
EOF
git diff --check
git diff --stat
git status --short
echo DOCUMENTATION_UPDATE=PASS
echo COMMIT_CREATED=NO
echo PUSH_PERFORMED=NO
