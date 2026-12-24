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

# EVIX qualification

## Qualified milestone

EVIX.Android 007F8.

| Suite | Passed |
|---|---:|
| EATS-001 | 16 |
| EATS-002 | 14 |
| EATS-003-R3B | 33 |
| EATS-004 | 39 |
| EATS-005 | 48 |
| EATS-006 | 41 |
| EATS-007 | 29 |
| EATS-008-B2 | 9 |
| Total | 229 |

Additional persistent execution and clean shutdown
qualification: EATS-008-B3 and EATS-008-B4.

The numerical total includes integrity and evidence checks.
It does not represent 229 independent product features.

Intermediate unsuccessful diagnostic attempts are excluded
from the final successful suite count.

## Production baseline

Commit:
2ddaf6bedb412b31b2845f3effc6dfe2d0c1c9a9

Qualified APK SHA-256:
5a3e00f3d4e34723fcfed4305e3450c76251e35b49f3ac63f84fb8fcca4afd0f

Detailed qualification records are available in android/tools/.

## Qualification boundaries

- Arbitrary-load concurrency is not guaranteed.
- Abrupt termination and power-loss recovery are not fully qualified.
- Full independence from Termux has not yet been achieved.
- Raw Android test logs remain outside the Git repository.
