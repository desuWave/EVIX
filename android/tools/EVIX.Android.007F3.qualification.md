# EVIX Android Host 007F3 Qualification

## Identity

- EVIX version: 0.2.28
- Host version: 0.2.28-host.7
- Host build: 007F3
- Android package: org.evix.android
- Android versionCode: 34
- Device Android API: 36
- ABI: arm64-v8a
- Application UID observed: 10515
- Baseline commit: d754a18

## Artifact inventory

| Component | Bytes |
|---|---:|
| APK | 9247008 |
| Managed Core | 168960 |
| Legacy embedded PTY | 7408 |
| GNU native PTY | 18328 |
| Direct managed host | 18360 |
| Java DEX | 72416 |
| RGB launcher icon | 3141 |
| Resource table | 600 |
| EV.Axml | 33280 |

APK growth compared with 007E2: 4096 bytes.

The packaged Runtime contains 39 managed assemblies,
7 native runtime libraries, one native managed host,
and one native PTY supervisor.

All 48 packaged runtime and native components
were verified unchanged against 007E2.

## SHA-256

APK:

1e0658882fc6fb5113a77dceed76364155fe86589dc6d84d6cc62051f7e94177

Managed Core:

69c5fe61cd1600436de159565e5cedc55d643f329c515dc3680e208985376748

Legacy PTY:

07dc53685ec1633aa5774fc5375070065063eb7e4c47642d95482f7ad66c111d

RGB icon:

12921f107fda1350da4072cb1d9d47c5d4d777ef8cf49fa505d2560695138fec

## Build qualification

- C# compilation: PASS, zero warnings and errors.
- Java compilation: PASS, compatibility warnings.
- D8 compilation: PASS.
- Core shell regression: PASS.
- Process regression: PASS.
- Binary pipeline regression: PASS.
- 64 MiB concurrent pipeline identity: PASS.
- TerminalScreen regression: 63/63.
- ECP negative regression: 6/6.
- EV.Axml manifest generation: PASS.
- EV.RSC RGB generation and validation: PASS.
- Legacy RGBA validation: PASS.
- Resource table identity: PASS.
- Android manifest identity: PASS.
- APK signature v2/v3: PASS.
- Signing certificate identity: PASS.
- APK alignment: PASS.

## Android managed application qualification

The direct-007f3 EPKG component contained:

- EV.Axml.dll
- EV.Axml.runtimeconfig.json
- entrypoint.txt

Package format: 2.
Package contents: 33391 bytes.
Package SHA-256:

6fc2f05c104fa606afd20be1c9fed5b4197ddeb888f2e6a17b80474028e10c4f

Observed device results:

- EPKG packdir: PASS.
- EPKG install: PASS.
- EPKG verify: PASS.
- EPKG exec managed DLL: PASS.
- EPKG launch managed entrypoint: PASS.
- EV.APT analysis of installed APK: PASS.
- Installed RGB resource validation: PASS.
- EPKG open managed entrypoint: PASS.
- Child terminal exit code: 0.
- TerminalScreen output: PASS.
- Session closure: PASS.
- Component removal after tsclose: PASS.
- Persistent Core shutdown: PASS.
- Embedded Core integrity: PASS.

The managed application executed without an intermediate
shell adapter and without manually supplied host or
Runtime directory arguments.

## ECP qualification

Observed successful one-shot Android operations:

- UTF-8 text pipeline.
- File input redirection.
- File pipeline.
- EPKG list pipeline.
- EPKG verify pipeline.

Expected failures:

- Missing clipboard input: exit code 1.
- State-changing terminal command in pipeline: exit code 2.

Persistent operations completed without reported errors:

- Direct text argument.
- EPKG list pipeline.
- TerminalScreen pipeline.
- Terminal cell pipeline.

The ECP bridge uses local Unix domain sockets,
peer UID validation, strict UTF-8 and a 262144-byte limit.

Successful responses confirm that the Android bridge
accepted clipboard requests.

Exact pasted clipboard content, standalone alias
execution and the visual appearance of the launcher
icon remain pending independent verification.

## Known limitations

- Managed runtime configuration presence is verified,
  but full configuration interpretation and dependency
  resolution are not implemented.
- General application and runtime extension import
  is not implemented.
- ECP is an EVIX builtin, not a standalone executable.
- ECP requires the active Android interface.
- Same-UID components are not isolated by the clipboard
  protocol.
- Persistent command exit statuses are not automatically
  printed after every command.
- EV.APT internal APK signature verification is not
  implemented; build signatures were verified externally.
- General compatibility with arbitrary managed
  applications has not been established.

## Integration policy

Promote the exact Android-tested APK and managed Core.
Do not rebuild the tested artifacts during promotion.
Retain existing package identity, version and certificate.

No new csproj.
No new Runtime DLL.
No AAPT or AAPT2.
No Clang.
No new APK version.
