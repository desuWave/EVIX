# EVIX.Android — 007F8 Qualification

## Production identity

- Package: org.evix.android
- Version: 0.2.28-host.7
- Version code: 34
- Android qualification API: 36
- Architecture: arm64-v8a
- APK bytes: 9275680
- APK size increase: 0
- Existing host identifier: 007F7

## Canonical package root correction

RuntimeProcess.java replaces packages.getAbsolutePath()
with packages.getCanonicalPath() in execute() and
startPersistent().

The native canonical-path validation remains unchanged.
Both Android hosting modes were functionally qualified.

## Android Automated Test Suite

| Suite | Qualification | Passed |
|---|---|---:|
| EATS-001 | Runtime execution | 16 |
| EATS-002 | Atomic profile rejection | 14 |
| EATS-003-R3B | Ordinary component leases | 33 |
| EATS-004 | Terminal session leases | 39 |
| EATS-005 | Protected package removal | 48 |
| EATS-006 | Concurrent runtime transactions | 41 |
| EATS-007 | Evidence consolidation | 29 |
| EATS-008-B2 | Persistent host environment | 9 |
| Total | Automated checks | 229 |

All listed final automated suites completed without
failed or skipped checks.

Intermediate diagnostic attempts are excluded.
The total includes repeated integrity and evidence
checks, not 229 independent product features.

## Persistent Android Core Session

EATS-008-B3: PASS, based on submitted execution logs.

- Direct persistent interpreter execution.
- Reduced runtime: 41 assemblies.
- Full runtime: 43 assemblies.
- All four runtime extensions functional.
- Managed child processes exited successfully.
- Base runtime restored.
- Four registered extensions verified.
- Eleven packages retained.
- Persistent interpreter token retained within the scenario.

EATS-008-B4: PASS, based on submitted host logs.

- EVIX_CLR_MANAGED_EXIT=0
- EVIX_CLR_SHUTDOWN=0x00000000
- EVIX_CLR_HOSTING=PASS
- CORE_SESSION_EXIT=0
- CORE_SESSION=CLOSED
- HOST=READY
- CORE_SESSION=INACTIVE

## Executable component identities

| Component | Bytes |
|---|---:|
| EVIX.dll | 219136 |
| Native CLR host | 18432 |
| GNU supervisor | 18328 |
| Total | 255896 |

Core SHA-256:
e4f66792088257be03eb44c9e0637adedf01d995a5d7ff73564ecace208e6940

Native CLR host SHA-256:
4dde39ef6e96ccfebdc55e7c54b3c9f9b6867747d49d0cc08fe9e162664f72bd

GNU supervisor SHA-256:
ebe3c6997fbd43b71b1633a9e9c35f01d64d7b04534d769c07f7a64080944c87

Qualified APK SHA-256:
5a3e00f3d4e34723fcfed4305e3450c76251e35b49f3ac63f84fb8fcca4afd0f

## Android evidence SHA-256

Recorded in submitted Android qualification reports.
The raw Android logs have not been transferred into
this repository.

EATS-001.log:
ba4213115544732ddcdf19b734ec8d770adbc96b4b5e52925b3ceeac42431b31

EATS-002.log:
2d17843a7d81f433d3d1d6b05a8f9580d887c92a93874a96eb3b798fe2e846a7

EATS-003-R3B.log:
1cb430e38924911108ebac474ae37b399a53251b75265ddbe9a0b4d4864d511b

EATS-004.log:
1b83aaaf9378c2f668c02ba7438b0aa53d7721ad22565400fbfe816d35ad86ee

EATS-005.log:
7604ffcd99ea144d9d040ee7d69af91615ca7c80633eb8182facd392cca4530b

EATS-006.log:
d0dc6435a26492d23e72b1f24abf6694b09d8b3c4527cb88034530a791d7a4c9

EATS-008-B2.log:
7c7772b634fb16fd9e72c9aae45fd5ace0174946fbb10258ccc69aea151206e2

## Final qualified runtime state

- Base assemblies: 39
- Registered runtime extensions: 4
- Enabled runtime extensions: 0
- Installed packages: 11
- Base runtime bytes: 12170240
- Additional runtime DLL bytes: 909824
- Final component leases: released in EATS-007

Restored registry SHA-256 observed in EATS-008-B2:
27354b169b17418f38025d0e4c752b80460d4073ad218f5f51f19b2bd8dd0cc7

## Production promotion recovery

The initial promotion stopped at Git staging.
The first recovery stopped at Markdown whitespace validation.

Both attempts restored the original production files.
The qualified executable components remained unchanged.

The final promotion force-adds only the qualified APK
and validates documentation before modifying production.

Repository ignore rules remain unchanged.

## Qualification boundaries

- No new APK version.
- No managed or native rebuild during promotion.
- No additional project.
- No additional runtime dependency.
- No AAPT or AAPT2 invocation.
- No arbitrary-load concurrency guarantee.
- Abrupt process termination and power-loss recovery
  are not fully qualified.
- Advisory leases are not a security boundary against
  arbitrary processes running under the same UID.
- Clipboard token contents were not independently submitted.
- Full Termux migration remains a separate F9 task.
