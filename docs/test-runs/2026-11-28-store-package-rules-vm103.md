# store-package-rules on VM 103 (2026-11-28)

This run checks the change `store-package-rules` (issue #75) on Windows 11. The task list of the change has the same results with each detail (`openspec/changes/archive/2026-11-28-store-package-rules/tasks.md`, group 4).

Result: all checks pass. Notepad, Windows Terminal and the Widgets board count nothing on Windows 11, a game below `C:\Games\` still counts as Games, and the upgrade adds the default Package Rules one time. The run found no violation of the hard rule.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 103 on pve2, Windows 11 Pro 26300.9457, de-DE, snapshot `w11-base` |
| Builds | `main` 394140d (the previous version), then the branch `feat/windows11-package-rules` at 348931f; both with `deploy.ps1` (VmTest build) |
| Probe | `PARENTAL_CONTROL_TEST_PROBE_TRACE=1`; the Probe Locks are off (Shadow Mode) |
| Restricted User | `Kid`, 300 minutes, Breaks off, folder rule `C:\Games\` → Games |
| After the run | VM rolled back to `w11-base` and stopped (22:36:55) |

## Results

| Check | Time | Result |
|---|---|---|
| Tests (`WINVM=winvm11 scripts/vm-test.sh`) | 22:21–22:23 | PASS: `ALL ASSERTIONS PASSED`, the new console checks pass, Domain tests 1661 of 1661 |
| Family names (`Get-AppxPackage`, as `nick` and as `Kid`) | 22:26 | PASS: the 7 names of design D5 exist below `C:\Program Files\WindowsApps\`, with the exes `Notepad.exe`, `WindowsTerminal.exe`, `WidgetBoard.exe`, `CalculatorApp.exe`, `SnippingTool.exe`, `Time.exe`, `mspaint.exe` |
| Upgrade from `main` | 22:19–22:25 | PASS: 30 old rules keep their ids and values, 7 default Package Rules added (ids 31–37), two restarts add nothing, a deleted default (Calculator) stays deleted |
| Notepad in front | 22:27:20–22:27:55 | PASS: `counted=[]` |
| Windows Terminal (cmd) in front | 22:28:15–22:28:50 | PASS: `counted=[]` |
| Widgets board in front | 22:29:08–22:29:32 | PASS: `counted=[]`; no Category Usage after the three apps |
| Calculator without its rule | 22:30:14 | PASS: `CalculatorApp.exe=Unknown/Focus` |
| Test game below `C:\Games\` | 22:30:47–22:32:02 | PASS: `TestGame.exe=Games/Foreground`, Games 1 minute |
| Admin API: blocked Package Rule, Package Rule with a path | 22:32:35, 22:32:40 | PASS: HTTP 400 for both |
| Web admin: list, change, add, delete | 22:33–22:34 | PASS: "Store-App" label, no block switch, the Widgets rule changed to Unknown (the next use counted Unknown) and back, a rule added and deleted |
| Blocked file rule `Notepad.exe` | 22:35:01 | PASS: the Store Notepad closed as a Blocked Start, event `PROGRAM_BLOCKED` |
| Developer Mode as `Kid` | 22:35:39, 22:36:41 | PASS: off; `reg add` and a SetValue-only open both refused |

## Findings

- The Proxmox config of VM 103 points `ide0` to `pve-files:iso/w11-unattend.iso`, which does not exist. `qm start 103` fails with "volume ... does not exist". `qm set 103 --ide0 none,media=cdrom` fixed it for this run. The rollback restores the old config, so the next start fails again. Fix the snapshot config or put the ISO back.
- The key `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock` has a conditional ACE that gives KEY_WRITE to INTERACTIVE users on a single-session SKU (`(XA;CI;KW;;;IU;(!(WIN://ISMULTISESSIONSKU)))`). On VM 103 it did not give `Kid` write access. Repeat the Developer Mode check on the child's PC (task 9.1).
- `scripts/vm-test.sh` copies each untracked file, also an untracked agent worktree below `.claude/worktrees/`. This run used a clean worktree of the branch.
