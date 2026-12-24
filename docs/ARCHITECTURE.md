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

## Host 007F9 and EVS v1

The accepted host is 0.2.28-host.9, versionCode 39, package org.evix.android.

    script verify FILE
    script run FILE

EVS parses the entire file before execution. Limits: initial size 1 MiB, 4,096 physical lines, 65,536 characters per decoded line, strict UTF-8 with optional initial BOM. Blank lines and full-line comments are ignored. One command stage per line is permitted; pipelines and multi-command jobs are rejected. At most one nonempty @finally section is allowed. Recursive scripts and selected interactive, process-control and clipboard commands are rejected. The script command itself cannot be piped or redirected.

Verification does not validate every argument or resource. Body execution stops on first failure; all cleanup commands are attempted during ordinary execution. The body failure takes precedence over cleanup failure, otherwise the first cleanup failure determines the result. File or syntax failure returns 2. EVS is not a sandbox.

## Interspace

Persistent scene data in application HOME supports hierarchical transforms, profiles, mesh geometry, materials, UV textures, orthographic and perspective software rendering, temporal evaluation, live views and capture.

Command families: create, nest, transform, orient, clear, remove, save, apply, list, profiles, compose, matrix, mesh, material, unmesh, geometry, uv, texture, texel, untexture, textureinfo, render, lit, clock, motion, time, at, stream, view, live, unlive, liveinfo, capture.

    space stream WIDTH HEIGHT START STEP COUNT [CAMERA]
    present WIDTH HEIGHT START STEP COUNT [CAMERA]

Frame transport uses EVIX_RGBA_BASE64_V1. The host consumes the stream for Android presentation. This is not a claim of hardware-accelerated rendering.

## Android transport and APK management

SAF import does not overwrite existing destinations. It records sizes and SHA-256 digests. HOME and knowledge export are supported; full restoration is not qualified.

Host commands include import, import verify, export home, export knowledge, html, present, apk status, apk permit, apk permit request, apk preflight FILE, apk install FILE, apk install-status, apk sessions and apk cancel ID.

Internal APK preflight requires exact signer continuity, matching package identity, compatible minimum SDK and strictly greater versionCode. The system installer successfully updated 007F9 at unchanged versionCode 39; the internal policy remains unchanged.

The build uses Java, D8, EV.Axml, EV.RSC, ZIP, alignment and apksigner. Qualified native components can be reused. Byte-identical rebuilds in other environments are not guaranteed.
