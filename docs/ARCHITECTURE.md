# EVIX architecture

## Android host

The Java Android host manages the user interface,
managed runtime initialization and Core session lifecycle.

Both persistent and one-shot hosting modes have been
functionally qualified.

## Managed execution core

The C# core provides command interpretation, pipelines,
package management, runtime profiles and terminal control.

## Native execution

The native CLR host loads the qualified .NET runtime.

The GNU process supervisor provides process execution
and terminal supervision.

## Runtime profiles

The qualified base runtime contains 39 managed assemblies.

Optional assemblies are registered through EPKG packages.

The qualified profiles contain 39, 41 or 43 assemblies.

Profile changes affect future managed launches rather than
replacing the runtime of an already executing application.

## Component leases

Active processes retain advisory leases on required packages.

Terminal sessions retain their leases until explicitly closed,
including after their managed application has exited.

Package removal is rejected while a required lease is held.

These advisory leases do not constitute a security boundary
against arbitrary processes running under the same UID.

## Package storage

Runtime extensions are resolved from package storage without
copying them into the base managed runtime for each launch.

The Android host supplies a canonical package root path.

## Independent Android tooling

EV.Axml, EV.RSC and EV.APK support Android binary manifest,
resource and APK processing.

The qualified APK development workflow avoids AAPT and AAPT2.
