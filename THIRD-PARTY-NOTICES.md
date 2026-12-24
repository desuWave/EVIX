# EVIX — Third-party notices

The MIT license selected for EVIX applies to its own
source code. Third-party components retain their
respective licenses and copyright notices.

## .NET Runtime 10.0.9

The qualified Android APK includes 39 managed assemblies
and four native libraries originating from the Termux
distribution of Microsoft.NETCore.App 10.0.9.

Package: dotnet-runtime-10.0
Maintainer: @truboxl

Upstream:
https://github.com/dotnet/runtime

License documents:

- licenses/dotnet-LICENSE.txt
- licenses/dotnet-ThirdPartyNotices.txt

The managed assemblies are byte-identical to their
installed distribution counterparts.

The following native libraries were modified during
packaging by removing their ELF RPATH or RUNPATH:

- libcoreclr.so
- libSystem.Security.Cryptography.Native.OpenSsl.so

## OpenSSL 3.6.3

Origin: Termux openssl package, version 1:3.6.3.

Upstream:
https://www.openssl.org/

License: Apache License, Version 2.0.

EVIX packaging removes ELF RPATH or RUNPATH and
renames the distributed files as follows:

- libcrypto.so.3 becomes libevix_crypto.so
- libssl.so.3 becomes libevix_ssl.so

The original ELF SONAME values are retained.

Collected license document:

- licenses/openssl-package-copyright.txt

## zlib 1.3.2

Origin: Termux zlib package, version 1.3.2.

Upstream:
https://www.zlib.net/

EVIX packaging removes ELF RPATH or RUNPATH and
renames libz.so.1 to libevix_z.so.

The original ELF SONAME is retained.

License document:

- licenses/zlib-package-copyright.txt

## GNU development tools

EVIX native components are compiled using GNU GCC.

Qualified compiler version: 15.3.0.

GCC itself is not included in the qualified APK.

Applicable GCC runtime library licensing and
exceptions remain subject to their original terms.

Collected compiler license document:

- licenses/gcc-15-package-copyright.txt

## Historical binary provenance

All three historical EVIX Android APKs were compared
against the qualified production APK.

All 138 comparisons of third-party binary components
matched.

No third-party executable component was rebuilt during
the publication audit.

This document is a publication-preparation draft.
Additional applicable upstream notices and distribution
requirements must be resolved before public release.

## Additional collected license documents

- licenses/gcc-COPYING.RUNTIME.txt
- licenses/openssl-3.6.3-LICENSE.txt
- licenses/ndk-sysroot-gcc-compact-copyright.txt

The GCC and NDK documents are retained as development
toolchain licensing references.

Their inclusion does not imply that the complete GCC
or Android NDK distributions are embedded in EVIX.

## 007F9 EVS integration

All 39 managed runtime assemblies and nine packaged native libraries were preserved byte-for-byte relative to the preceding 007F9 APK. No native component was rebuilt and no new third-party runtime dependency was introduced by this integration. Existing notices remain applicable. Source publication and binary distribution are separate licensing considerations; this does not establish a complete binary redistribution audit.
