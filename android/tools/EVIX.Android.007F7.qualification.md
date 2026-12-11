# EVIX Android Host 007F7 Qualification

## Production identity

- Qualification date: 2026-12-11
- Previous production commit: 9b763ae
- EVIX version: 0.2.28
- Android Host build: 007F7
- Host version: 0.2.28-host.7
- Android package: org.evix.android
- Android versionCode: 34
- Observed Android API: 36
- ABI: arm64-v8a

## Artifact inventory

| Component | Bytes |
|---|---:|
| F6 production APK | 9267488 |
| F7 qualified APK | 9275680 |
| APK growth | 8192 |
| Managed Core | 219136 |
| Native CLR Host | 18432 |
| Native PTY Supervisor | 18328 |
| Base managed Runtime | 12170240 |

APK growth relative to F6: approximately 0.0884 percent.

The managed Core and native executables remain unchanged.
The base Runtime retains 39 managed assemblies.
All four optional Runtime extensions remain external.

## Qualified artifact SHA-256

APK:

0524d4f4d13f8ebba442eb794c35016d6ce65b9a9a6cf4a4e3a1771fe810d234

Managed Core:

e4f66792088257be03eb44c9e0637adedf01d995a5d7ff73564ecace208e6940

Native CLR Host:

4dde39ef6e96ccfebdc55e7c54b3c9f9b6867747d49d0cc08fe9e162664f72bd

Native Supervisor:

ebe3c6997fbd43b71b1633a9e9c35f01d64d7b04534d769c07f7a64080944c87

Signing certificate:

4f11a26799341f799d281f5004260e5c62e1d321053d3e81f955cda4efc5e3aa

## SAF import architecture

Android Storage Access Framework provides user-selected
document URIs to the EVIX Android Host.

The Host copies documents into private application storage:

    HOME/imports

Temporary staging files are created under:

    HOME/.saf-stage

Import properties:

- Single and multiple document selection.
- Maximum 32 files per selection.
- Maximum individual file size: 1073741824 bytes.
- Streaming buffer: 65536 bytes.
- SHA-256 calculated during copying.
- Declared document size checked when available.
- Completed staging file published through Files.move.
- Replacement of existing files is not requested.
- Independent file verification through import verify.
- Unicode filename support with a 240-byte UTF-8 limit.
- No automatic installation or execution.
- No additional Android storage permissions.
- No persistent URI grants requested.
- No AndroidX dependency.

Commands:

    import
    import list
    import verify
    import help
    man import

## Publication recovery

The first Android implementation attempted publication
through Os.link.

The actual device returned EACCES.

The exact operating-system enforcement cause was not
established.

Publication was changed to Files.move without requesting
REPLACE_EXISTING or ATOMIC_MOVE.

The corrected implementation passed practical imports
and rejected a duplicate destination.

Strict atomicity against arbitrary concurrent same-UID
processes and power-loss durability are not established.

## Filename qualification

The original ASCII-only policy rejected legitimate names
containing parentheses and square brackets.

The replacement policy accepts supported Unicode names
while rejecting unsafe path components and selected
control and formatting characters.

JVM filename tests: 32/32.

- Accepted cases: 12/12.
- Rejected cases: 20/20.
- Bad Apple filename cases: 4/4.

Android Unicode fixtures imported: 5/5.

The managed Core successfully opened files containing:

- Cyrillic names.
- Japanese names.
- Japanese names with an emoji.

All three managed Unicode read commands exited with code 0.

## Android import qualification

Controlled original files: 4/4.
Unicode fixtures: 5/5.
Real MP3 file: 1/1.
External EPKG archive: 1/1.

Final imported files: 11.
Final independently hashed bytes: 9879338.
Independent hash operations completed: 11/11.
Verification failures: 0.
Verification skips: 0.

Nine synthetic data fixtures matched their external
reference hashes.

The external EPKG archive matched its external
reference hash.

The MP3 hash calculated during import matched both the
independent Android Host verification and the separately
executed managed application.

The original external MP3 was not independently hashed
before import.

## Bad Apple qualification resource

Filename:

    bad apple - zun (21 06 23).mp3

Bytes: 8761525.

SHA-256:

4d01e88844099d22a954cab673f36e4922f6d95cc1ea1b0cc40fe01497df7095

The MP3 is an external qualification resource.
It is not included in the EVIX repository or APK.

Audio decoding and playback were not tested.

## External managed application

Application: EVIX.BadAppleProbe
Version: 1.0.0
Managed assembly size: 6144 bytes.

EPKG ID:

    bad-apple-probe-007f7

EPKG archive size: 3390 bytes.
Installed payload size: 6304 bytes.
Package format: 2.
Package file count: 3.

Archive SHA-256:

9b1d5a434111bbef4d6e16f0c509144f8e04d2e1e2687449cd123735a0acbe80

Package inventory SHA-256:

987e5d873940b509cd775dd0490dc58f995d9782ef468c8000c65dc5d2fc243a

The application was compiled externally using the existing
Roslyn compiler, without creating an additional csproj.

Its source is preserved as:

    android/tools/EVIX.BadAppleProbe.cs.txt

The txt suffix prevents implicit compilation into the
production EVIX project.

Control-environment positive and negative tests passed.

## Native Android application qualification

Observed sequence:

1. SAF import of external EPKG: PASS.
2. Independent archive SHA-256: PASS.
3. EPKG installation: PASS.
4. Installed package verification: PASS.
5. Native managed launch: PASS.
6. Argument delivery: PASS.
7. Access to imported MP3: PASS.
8. Correct reference hash test: PASS.
9. Incorrect reference hash rejection: PASS.
10. Repeated correct reference hash test: PASS.

Observed application exit sequence:

    0 -> 1 -> 0

The nested CLR host and outer controller propagated
the application exit codes correctly.

All three launches used 39 base managed assemblies
and zero optional Runtime extensions.

CLR hosting completed successfully in all three launches.

Termux did not act as the controller of these Android
application execution tests.

The installed application ran from the private EVIX
package store under the Android application UID.

## Preserved production state

Embedded Core integrity: PASS.

Base Runtime inventory:

- Expected: 39.
- Valid: 39.
- Invalid: 0.
- Unexpected DLLs: 0.

Previously installed packages preserved:

- managed-007f2
- supervised-007f2

New installed package:

- bad-apple-probe-007f7

Final installed package count: 3.

## Packaging and promotion

Only Android Host Java and DEX changed during F7.

All 56 non-DEX, non-signature APK entries remain
byte-identical to F6.

APK signature v2/v3 and signing certificate verified
using external apksigner.

APK alignment and EV.APT structural validation passed.

EV.APT internal APK signature verification remains
unimplemented.

Production promotion uses the exact qualified APK,
without recompilation.

## Remaining limitations

- Import of directory trees is not implemented.
- Maximum-size import limits are not fully qualified.
- Provider interruption and process-death recovery
  are not fully qualified.
- Persistent import reference-hash registry is absent.
- import verify reports current hashes for comparison.
- Strict same-UID adversarial isolation is not provided.
- Power-loss durability is not qualified.
- Full optional Runtime activation on Android is
  pending F8.
- General managed application compatibility is not
  established by a single successful application.
- Independent compilation inside EVIX is not yet
  established.
- Complete migration from Termux is pending F9.

## Result

Android SAF import: qualified for tested scenarios.
Unicode filename support: qualified for tested scenarios.
Independent imported-file hashing: qualified.
External EPKG import and installation: qualified.
External managed application execution: qualified.
Application exit-code propagation: qualified.

F7 promotion does not imply completion of F8 or F9.
