# Windows Desktop Target Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Add a native Compose Multiplatform Windows target that launches without the AndroidX common-stub exception and is built by GitHub Actions.

**Architecture:** Keep `:app` as the Android-only product. Add an isolated `:desktopApp` JVM module using JetBrains Compose Multiplatform 1.12.1 and JetBrains Material 3. The desktop module owns its launch UI and pure Kotlin search state, so AndroidX artifacts never enter its runtime.

**Tech Stack:** Kotlin 2.3.21, JetBrains Compose Multiplatform 1.12.1, Compose Desktop, Compose Material 3, Gradle, GitHub Actions Windows runner.

**Spec:** `docs/superpowers/specs/2026-09-23-windows-desktop-design.md`

## Global Constraints

- Preserve the existing Android module and Android workflow behavior.
- Do not add AndroidX, WorkManager, Media3, or MediaPipe dependencies to `desktopApp`.
- Use GitHub Actions for Windows build verification; do not install project dependencies locally.
- Package Windows MSI and EXE artifacts.

## Review Focus

- Blank or whitespace-only query: submit must not create a result and must expose validation feedback.
- Repeated submit: the latest trimmed query must replace the prior submitted query.
- Desktop dependency boundary: `desktopApp` must not resolve AndroidX Compose artifacts.
- Windows packaging: the CI job must upload both native installer outputs.
- Android regression: existing Android tests and APK build must remain in the workflow.

### Task 1: Desktop state and regression tests

**Files:**
- Create: `desktopApp/src/jvmMain/kotlin/com/crazyman28/musicapp/desktop/DesktopSearchState.kt`
- Create: `desktopApp/src/jvmTest/kotlin/com/crazyman28/musicapp/desktop/DesktopSearchStateTest.kt`

- [ ] Write tests for blank-query rejection, trimming, and latest-query replacement.
- [ ] Run them in GitHub Actions and confirm the missing implementation fails.
- [ ] Implement the minimal immutable state transition.
- [ ] Re-run the desktop unit tests and confirm they pass.

### Task 2: Compose Multiplatform Windows module

**Files:**
- Modify: `settings.gradle.kts`
- Modify: `gradle/libs.versions.toml`
- Create: `desktopApp/build.gradle.kts`
- Create: `desktopApp/src/jvmMain/kotlin/com/crazyman28/musicapp/desktop/Main.kt`

- [ ] Add the Kotlin JVM and Compose Multiplatform plugin aliases.
- [ ] Include `desktopApp` in the root build.
- [ ] Configure Compose Desktop native distributions for MSI and EXE.
- [ ] Implement the desktop window using the tested state transitions and JetBrains Compose dependencies only.
- [ ] Run desktop tests and package tasks in GitHub Actions.

### Task 3: CI and documentation

**Files:**
- Modify: `.github/workflows/build-and-release.yml`
- Modify: `README.md`

- [ ] Add a Windows runner job that runs desktop tests and packages MSI/EXE.
- [ ] Upload both Windows artifacts.
- [ ] Document that Android and Windows are separate targets and link the CI artifacts.
- [ ] Run the full Android and Windows workflow on `main` and inspect every job result.

### Task 4: Final verification and delivery

- [ ] Review the complete diff and dependency boundary.
- [ ] Commit the fix on `main`.
- [ ] Push `main` to `origin`.
- [ ] Wait for the pushed commit's GitHub Actions checks to complete successfully.
