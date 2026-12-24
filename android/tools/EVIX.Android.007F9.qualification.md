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
