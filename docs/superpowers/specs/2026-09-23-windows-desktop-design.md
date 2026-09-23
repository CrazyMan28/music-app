# Windows Desktop Target Design

## Goal

Make the repository produce a native Windows desktop application without loading AndroidX Compose common stubs. The Android application remains unchanged and continues to build as an APK.

## Root cause

The repository is currently an Android-only Gradle project. It has no JVM/desktop target, and its Compose dependencies are AndroidX artifacts. The reported `Implemented only in JetBrains fork.` exception is AndroidX's intentional common-source stub being executed outside an Android implementation. The existing workflow only builds Android, so it cannot detect a Windows launch failure.

## Design

Add an independent `desktopApp` JVM module using JetBrains Compose Multiplatform and JetBrains Compose Material 3 artifacts. Its entry point opens a native Compose window and uses a small platform-neutral search state model. The Windows module does not depend on the Android module, AndroidX, WorkManager, Media3, or MediaPipe; this keeps the platform boundary explicit and prevents the failing AndroidX common stub from entering the Windows runtime.

The desktop UI provides a working launch surface with a query field, submit action, empty-query validation, and submitted-query feedback. Android functionality remains in `:app`; feature parity can be extended later by extracting shared domain code, but it is outside this bug fix.

## CI acceptance criteria

1. Existing Android unit tests and APK build continue to pass.
2. `:desktopApp:jvmTest` passes on GitHub Actions.
3. Windows GitHub Actions packages a native MSI and EXE from the desktop module.
4. No local SDK, JDK, Gradle, or dependency installation is performed; CI owns the toolchain.
