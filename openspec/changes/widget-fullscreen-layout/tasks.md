# Tasks

## 1. Domain: pure decision

- [x] 1.1 Add `FullscreenLayoutTracker`, `ForegroundView`, `TrackedWindowView`, `FullscreenDecision`, `FullscreenStep` and `FullscreenLeaveReason` in `src/ParentalControl.Domain/Widget/` (design D1 to D5). Verify with xUnit tests in `tests/ParentalControl.Domain.Tests/Widget/`: a fullscreen foreground window gives `Enter`; a shell class or a window that does not cover its monitor gives no `Enter`; a foreign foreground window gives `HoldStart` and then `None` until 20 seconds; the return of the Fullscreen Window ends the hold; a hold of 20 seconds gives `Leave` with `HoldTimeout`; a closed, hidden, minimized, cloaked or not covering Fullscreen Window gives `Leave` with that reason; a changed process id counts as closed; a new fullscreen window gives `Retarget` and ends the hold; a foreground handle 0 changes nothing.
- [x] 1.2 Add the reason texts and `CleanForLog` (design D5, D6). Verify with xUnit tests: control characters are removed, a long name is cut to 64 characters, an empty name gives "?".

## 2. Agent

- [x] 2.1 In `FullscreenDetector`, add `ReadForeground` and `ReadTracked` with the WinAPI calls of the design (`IsWindow`, `GetWindowThreadProcessId`, `IsWindowVisible`, `IsIconic`, `DwmGetWindowAttribute` with `DWMWA_CLOAKED`, `GetWindowRect`, `MonitorFromWindow`, `GetMonitorInfoW`). Verify: `dotnet build -p:EnableWindowsTargeting=true` passes.
- [x] 2.2 In `WidgetWindow`, use the tracker in `CheckFullscreen`, write the log lines of D6, fix the preview (D7) and run one check in the constructor. Verify: the build passes and a source test confirms that the agent never calls `GetWindowText`.
- [x] 2.3 Add the argument `fullscreen=on` to `TestGame` (D8) and describe it in `scripts/vm/README.md`. Verify: the build of `TestGame` passes.
- [x] 2.4 Add the terms Fullscreen Layout, Fullscreen Window and Fullscreen Hold to `GLOSSARY.md`.

## 3. Verification

- [x] 3.1 On the Mac: `dotnet build -p:EnableWindowsTargeting=true` passes, `dotnet test tests/ParentalControl.Domain.Tests` passes, and `openspec validate --all --strict` passes.
- [x] 3.2 Run `scripts/vm-test.sh` on a test VM. Expect: `ALL ASSERTIONS PASSED`.
  - Done: `WINVM=winvm11 scripts/vm-test.sh` on VM 103, 2026-12-03: `ALL ASSERTIONS PASSED`, Domain tests 2331 of 2331.
- [x] 3.3 On VM 103 (Windows 11, snapshot `w11-base`, VM 102 stopped, `Kid` restricted, `Kid` signed in on the Proxmox console, not RDP):
  1. Install the build of this branch with `deploy.ps1`. Expect: the widget shows the big layout.
  2. As `Kid`, start `TestGame fullscreen=on sound=off` and bring it to the front. Expect: within 2 seconds the widget is the pill in the corner; the agent log of `Kid` has one "enters the Fullscreen Layout" line with the class and the process `TestGame`.
  3. As `Kid`, bring another window to the front for about 5 seconds and then bring the game back. Expect: the widget stays the pill (screenshots during the change); the agent log has one "hold" line with the class and the process of the other window and no "leaves" line.
  4. Bring another window to the front and keep it there for 30 seconds. Expect: the widget restores the big layout 20 to 22 seconds after the change; the log has a "leaves" line with "hold timeout". Bring the game back. Expect: the pill again.
  5. Minimize the game. Expect: within 2 seconds the big widget at its earlier position; a "leaves" line with "minimized".
  6. Restore the game and close it. Expect: the pill and then the big widget; a "leaves" line with "closed".
  7. Expect in all steps: no lock, no suspension and no closed program (service log).
  Record the run in `docs/test-runs/`.
    - **Result 3.3 (VM 103, 2026-12-03, branch at 72816df): PASS.** Each step passed. The Start menu (`Windows.UI.Core.CoreWindow`, `SearchHost`), a virtual desktop ("cloaked") and an agent start during the game passed too. A second run checked the preview during the game: it ended in the Fullscreen Layout, and after the game the widget returned to its position from before the game. Record: `docs/test-runs/2026-12-03-widget-fullscreen-layout-vm103.md`.

## Workflow follow-up

- Open the PR against `main` of the fork with a reference to #141. Merge it when CI is green.
- Archive the change in a separate small PR.
- The child's PC gets the fix only with the next release. This change cuts no release.
