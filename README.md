# EVIX

**Micro System — Compact Extensible Computing Environment**

EVIX is an Android-oriented computational environment
designed around compactness, extensibility and practical
execution independence.

The project is being developed as an independent computing
environment for human users and future autonomous AI systems,
including Eva Neuro (EVI).

## Current development state

EVIX.Android 0.2.28-host.7

Qualified development milestone: 007F8.

| Metric | Value |
|---|---:|
| Managed core | 219136 bytes |
| Native CLR host | 18432 bytes |
| GNU process supervisor | 18328 bytes |
| Combined execution components | 255896 bytes |
| Android APK | 9275680 bytes |
| Base managed runtime | 39 assemblies |
| Optional runtime extensions | 4 |
| Verified installed packages | 11 |
| Automated qualification checks | 229 |

The combined execution component size excludes the managed
runtime, Android Java host and APK resources.

## Architecture

- C# managed command interpreter.
- Native CoreCLR hosting.
- GNU GCC native execution components.
- EPKG application and component packages.
- Zero-copy runtime extension activation.
- Atomic runtime profile transactions.
- Component leases and protected package removal.
- Persistent and one-shot Android Core sessions.
- Terminal sessions and process supervision.
- Android Storage Access Framework integration.
- Independent APK and binary resource tooling.

## Micro System

The project aims to minimize unnecessary code, dependencies,
build artifacts and infrastructure while retaining practically
required functionality.

Compactness is evaluated through measurable implementation
results rather than source-code size alone.

## Development roadmap

- F8: Qualified runtime infrastructure.
- F9: Migration of selected Termux resources and tools.
- F10: Independent development environment.

EVIX does not yet provide a complete replacement for Termux.

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Micro System](docs/MICRO-SYSTEM.md)
- [Qualification](docs/QUALIFICATION.md)
- [Roadmap](docs/ROADMAP.md)
- [Security](SECURITY.md)
- [Third-party notices](THIRD-PARTY-NOTICES.md)

## License

EVIX-owned source code is licensed under the [MIT License](LICENSE).

Third-party components retain their original licenses,
copyright notices and applicable distribution conditions.
