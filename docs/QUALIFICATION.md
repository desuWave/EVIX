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
