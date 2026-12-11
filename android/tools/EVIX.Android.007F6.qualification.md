# EVIX Android Host 007F6 Qualification

## Identity

- EVIX version: 0.2.28
- Android Host build: 007F6
- Host version: 0.2.28-host.7
- Android package: org.evix.android
- Android versionCode: 34
- Android API observed: 36
- ABI: arm64-v8a
- Application UID observed: 10515
- Qualification date: 2026-12-11
- Previous production commit: dafb723

## Artifact inventory

| Component | Bytes |
|---|---:|
| APK | 9267488 |
| Managed Core | 219136 |
| Native CLR Host | 18432 |
| Native PTY Supervisor | 18328 |
| Combined Core and native executables | 255896 |
| Base managed Runtime | 12170240 |

APK growth compared with 007F3: 20480 bytes.

The packaged Runtime retains 39 managed assemblies
and seven native Runtime libraries.

All four optional Runtime extensions remain external
to the base APK.

## Qualified artifact SHA-256

APK:

1716c763f39a581b32e065100b4d073446061a54aceb521ef6e581e859dae2b7

Managed Core:

e4f66792088257be03eb44c9e0637adedf01d995a5d7ff73564ecace208e6940

Native CLR Host:

4dde39ef6e96ccfebdc55e7c54b3c9f9b6867747d49d0cc08fe9e162664f72bd

Native PTY Supervisor:

ebe3c6997fbd43b71b1633a9e9c35f01d64d7b04534d769c07f7a64080944c87

Signing certificate:

4f11a26799341f799d281f5004260e5c62e1d321053d3e81f955cda4efc5e3aa

## Runtime extension architecture

The qualified pilot catalog contains:

- System.Runtime.Numerics.dll
- System.Collections.Immutable.dll
- System.Reflection.Metadata.dll
- System.IO.MemoryMappedFiles.dll

Total optional managed extension size: 909824 bytes.

Runtime profiles qualified in the Termux control environment:

| Profile | Base DLLs | Extensions | TPA count |
|---|---:|---:|---:|
| Base | 39 | 0 | 39 |
| Reduced | 39 | 2 | 41 |
| Full | 39 | 4 | 43 |

Extensions are activated from their installed package
locations without creating Runtime snapshots.

Profile changes affect future managed launches.

Existing ordinary processes retain their component leases
until completion.

Terminal sessions retain their component leases until
explicit session closure, including after child exit.

## F6 control-environment qualification

- EV.MDR assembly metadata inspection: PASS.
- Runtime dependency identity resolution: PASS.
- Multiple Zero-Copy Runtime activation: PASS.
- Functional extension qualification: 4/4.
- Atomic Runtime profile transactions: PASS.
- Optimized concurrent operations: 36/36.
- Invalid registry observations: 0/174.
- Observed optimized lock timeouts: 0.
- Final inherited qualifications: 7/7.
- Final command tests: 27/27.
- Final atomic rejection tests: 5/5.
- Ordinary active lease removal rejections: 15/15.
- Terminal active lease removal rejections: 20/20.
- Terminal exclusive lock rejections: 20/20.
- Ordinary direct lock checks: 20/20.
- Ordinary lease release: 5/5.
- Terminal lease release: 5/5.
- Binary pipeline regression: PASS.
- Concurrent 64 MiB binary identity: PASS.
- Registry restoration: byte-identical.
- Base Runtime integrity: 39/39.

These results apply to the qualified pilot components
and the tested control-environment scenarios.

## Transaction-scoped integrity verification

Full-profile Base Runtime verification passes: 5 -> 1.

SHA-256 operations on base assemblies: 195 -> 39.

Reduced-profile SHA-256 operations: 117 -> 39.

Full-profile Base Runtime hashing workload reduction: 80%.

This is not a claim of 80% total execution-time reduction.

The optimization does not use a persistent integrity cache.

Diagnostic instrumented builds are not included
in the production APK.

## Packaging qualification

- Qualified Core identity: PASS.
- Qualified Native Host identity: PASS.
- Qualified GNU Supervisor identity: PASS.
- Unchanged managed Runtime components: 39/39.
- Unchanged native Runtime libraries: 7/7.
- Android manifest and resource identity: PASS.
- EV.Axml manifest generation: PASS.
- EV.RSC resource validation: PASS.
- EV.APT APK reader validation: PASS.
- APK signature v2/v3: PASS.
- Signing certificate identity: PASS.
- APK alignment: PASS.

APK signatures were verified externally with apksigner.

EV.APT internal APK signature verification remains
unimplemented.

## Android smoke qualification

The original 007F6 APK was installed over 007F3.

Observed device results:

- Android Host initialization: PASS.
- Native CLR initialization: PASS.
- Base Runtime SHA-256 integrity: 39/39.
- Runtime command availability: PASS.
- ECP command execution: exit 0.
- Existing installed packages preserved: 2/2.

The initial APK reported EMBEDDED_CORE_INTEGRITY=FAIL
because four legacy Java reference values remained.

Actual embedded component hashes matched the
qualified production components.

The four obsolete reference values were corrected.

Only the Java Host and DEX were rebuilt for the correction.
All 56 other unsigned payload entries remained identical.

The corrected APK was installed over the original 007F6.

Observed corrected-device results:

- HOST_BUILD=007F6.
- CORE_BYTES=219136.
- NATIVE_BYTES=18328.
- EMBEDDED_CORE_INTEGRITY=PASS.
- RUNTIME_BASE_INVENTORY=PASS.
- RUNTIME_BASE_VALID=39.
- RUNTIME_BASE_INVALID=0.
- RUNTIME_UNEXPECTED_DLLS=0.
- PROFILE_EXTENSION_COUNT=0.
- PROFILE_CHANGED=0.
- PROFILE_DEPENDENCY_CLOSURE=PASS.
- RUNTIME_PROFILE_TRANSACTION=PASS.
- CORE_HOST_EXECUTION=PASS.
- CORE_COMMAND_STATUS=SUCCESS.

All three corrected-device smoke commands completed
with exit code 0.

Preserved packages:

- managed-007f2
- supervised-007f2

## Remaining qualifications

- Android SAF import: pending F7.
- Native Android execution of optional extensions: pending F8.
- Android extended process and lease lifecycle: pending F8.
- Migration of applications and resources from Termux: pending F9.
- General managed application compatibility: not established.
- Arbitrary Runtime extensions outside the pilot: not qualified.
- Power-loss durability: not qualified.
- Exact Android clipboard content: not independently confirmed.

RuntimeProcess.prepare currently rewrites embedded Runtime
files and recreates native links when preparing execution.

Its behavior during overlapping Android processes requires
additional review before broader concurrent qualification.

## Integration policy

Promote the exact qualified components and corrected APK.

Do not recompile the tested artifacts during promotion.

Retain the existing project, package identity,
versionCode, versionName and signing certificate.

No new csproj.
No new packaged Runtime DLL.
No AAPT or AAPT2.
No Clang.
No new APK version.

The production promotion does not imply completion
of F7, F8 or F9.
