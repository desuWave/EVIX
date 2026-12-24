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
