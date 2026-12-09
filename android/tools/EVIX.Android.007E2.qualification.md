# EVIX.Android 007E2 Qualification

## Identity

- Host version: 0.2.28-host.7
- Host build: 007E2
- Android API: 36
- ABI: arm64-v8a
- APK bytes: 9242912
- APK SHA-256: 953d6b8ebb4ffade35c22ed5550f8fa011269a9ebf108be67bed1ce24d913d67
- Original Core bytes: 164864
- Original PTY asset bytes: 7408
- GNU PTY bytes: 18328
- Managed runtime assemblies: 39
- Native runtime libraries: 7
- Native CoreCLR host: 1
- Native GNU PTY launcher: 1
- Android application UID during qualification: 10515

## Android native PTY qualification

- Managed GNU PTY launcher execution: PASS
- Native launcher usage exit code 2: PASS
- PTY allocation: PASS
- PTY isatty: PASS
- PTY resize: PASS
- Master to slave transfer: PASS
- Slave to master transfer: PASS
- Child stdin/stdout/stderr terminal descriptors: PASS
- Child UID identity: PASS
- One-shot PTY exit code 23: PASS
- TerminalScreen regression: PASS
- TerminalScreen individual checks: 63/63

## Persistent terminal session qualification

- Session creation: PASS
- Session identifier validation: PASS
- Interactive child command execution: PASS
- Base64 output transport: PASS
- Output loss during recorded reads: 0
- Child UID identity: PASS
- Live resize from 24x80 to 40x120: PASS
- Child stty size confirmation: PASS
- Structured screen retrieval: PASS
- Individual cell retrieval: PASS
- Session close: PASS
- Empty session list after close: PASS
- Persistent terminal exit code reporting: UNCONFIRMED

Observed terminal process PID: 29325.
Observed EVIX session ID: 1.

## EPKG and Core integration

- One-shot package creation: PASS
- One-shot package installation: PASS
- Persistent package verification: PASS
- Persistent package path resolution: PASS
- Persistent package removal: PASS
- One-shot empty package list after removal: PASS
- Shared EPKG storage: PASS
- Plain exit routing: PASS
- CoreCLR shutdown: PASS
- Return to Android host: PASS
- EV.APT resource regression: PASS
- Original Core integrity: PASS

## Runtime footprint

- Previous APK bytes: 9238718
- Qualified APK bytes: 9242912
- APK delta bytes: 4194
- Runtime bytes: 22462000

## Remaining limitations

- Managed execution of private native ELF files
  in the Termux control environment was denied.
- The installed Android nativeLibraryDir placement
  was qualified successfully.
- Java graphical terminal rendering is not implemented.
- Persistent terminal exit code display requires
  a separate verification.
- Managed EPKG application hosting is not qualified.
- Runtime Import is not implemented.
- Signed and remote EPKG operations require
  separate Android qualification.

## Build constraints

- Original Core rebuild: NO
- Additional csproj: NO
- AAPT/AAPT2 resource compilation: NO
- Clang build: NO
- Root requirement: NO
- Android security policy modification: NO
- APK version change: NO
- Candidate rebuilt during qualification commit: NO
