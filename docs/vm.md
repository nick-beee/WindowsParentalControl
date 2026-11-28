# Test VM 102

The rules for tests on the VM are in `CLAUDE.md` ("Test VM"). This file has the setup details and the method for a console test without the user.

## Machine

- Windows 10 22H2 (19045), 8 cores, 6 GB RAM (balloon 3 GB), 64 GB disk.
- Proxmox host pve2 (`root@192.168.1.98`), VM ID 102.
- IP 192.168.1.63 from DHCP. If the address changes, update `HostName` of `winvm` in `~/.ssh/config`, or reserve the address in OPNsense.
- The VM config has a USB device Canon `04a9:1908`. pve2 does not have this device. Ignore the warning.

## Access

- SSH: `ssh winvm`. The user is `nick` (an administrator) with the key `~/.ssh/id_ed25519_winvm`. Commands run in `cmd`.
- The VM has no Git. `scripts/vm-test.sh` copies the working tree with `tar`.
- The VM has the .NET SDK 10.0.404 (runtimes 10.0.15) and the .NET SDK 8.0.428 (runtimes 8.0.34), both in `C:\Program Files\dotnet`, and Node 24.22.3 (npm 11.19.1). The snapshot `test-base` has only the .NET SDK 8.0.428.
- The guest agent runs. From pve2: `qm guest exec 102 -- <command>`.

## Snapshots

| Snapshot | Content |
|---|---|
| `test-base-net10` (2026-11-27) | `test-base` plus the .NET SDK 10.0.404 (runtimes 10.0.15, installed machine-wide with the official installer). The .NET SDK 8.0.428 stays. No Parental Control. Made with the VM stopped, no RAM state. Use this one for tests: all projects target .NET 10. |
| `test-base` (2026-11-26, recreated) | Windows, OpenSSH, .NET SDK 8.0.428, Node 24.22.3 (for the web admin build, ADR 0009), `Kid`. No Parental Control. No RAM state. It stays until #43 merges (its spike tools target `net8.0-windows`). |
| `clean-before-parental` | Windows only: no OpenSSH, no SDK, no `Kid`. After a rollback to it, SSH does not work. |

Roll back: `ssh root@192.168.1.98 "qm rollback 102 test-base-net10"`. The snapshots have no RAM state, so the VM is stopped after a rollback. Start it with `qm start 102`; SSH works again after about one minute.

Make sure that you know what a snapshot contains before you roll back to it.

## Sound

The snapshots have no sound card. To test the mute of a Suspended App, add one and do a full stop and start of the VM:

```sh
ssh root@192.168.1.98 "qm set 102 -audio0 device=ich9-intel-hda,driver=none"
```

With `driver=none` nobody hears the sound. Read the mute state of the audio session in the VM instead (for example with NAudio `AudioSessionManager`).

## Console test without the user

A session lock or a logon must happen in the console, not over RDP. You can drive the console from the Mac through pve2. The scripts for this are in `scripts/vm/` (see its README):

- **Screenshot:** `qm monitor 102` with `screendump /tmp/vm102.ppm`. Copy the file to the Mac with `scp` and convert it with `magick` to PNG.
- **Keys:** `qm sendkey 102 <key>` (for example `ctrl-alt-delete`, `ret`, `shift-a`). Type text as one `sendkey` for each character.
- **Kid logon:** the user has the password of `Kid`. Get it as a secret and send it only through `sendkey`. Do not show it or write it to a file in the repo.
- **Kid on the logon screen:** after a reboot, Windows shows the last user. To show `Kid`, set the LogonUI values in `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI` (`LastLoggedOnUser`, `LastLoggedOnSAMUser`, `LastLoggedOnDisplayName`, `LastLoggedOnUserSID`, `SelectedUserSID`) to `Kid` and its SID.
- **Programs as Kid:** a scheduled task with `/ru Kid /it` runs a program in the console session of `Kid`. Create it over SSH with `schtasks /create ... /ru Kid /it`, then start it with `schtasks /run`.
- **Admin RDP:** a `Kid` logon in the console ends the RDP session of `nick`. SSH keeps working.
- **Mouse:** `scripts/vm/qclick.py` sends an absolute click through the QMP socket of the VM (the HID tablet). Copy it to pve2 once (`scp scripts/vm/qclick.py root@192.168.1.98:/root/`), then run `ssh root@192.168.1.98 "python3 /root/qclick.py <x> <y>"` with the pixel position on the 1024×768 console (a 60 % screenshot position × 1/0.6). Add `move` to move without a click.
- **Kid logon without the secret:** if the secret card gets no answer, set a temporary password as `nick` (`net user Kid <random>`), keep it only in the scratchpad, and roll back to `test-base-net10` at the end: the rollback restores the password of the user.
- **First logon after a rollback:** Windows shows up to five privacy pages ("Let Microsoft and apps use your location", …). On each page click "No" (about 345,413 on the first page, 345,440 on the next pages) and then "Accept" (915,677). A Settings window and the first-run dialog of Open-Shell can open after it; end them as `nick` (`taskkill /f /im SystemSettings.exe`, `taskkill /f /im StartMenu.exe`).
- **Display timeout:** the snapshot turns the display off after 10 minutes; `screendump` then gives a black image. Run `powercfg /change monitor-timeout-ac 0` as `nick` after a rollback. If a screenshot shows a window that no longer exists, press `esc` once; the console then draws again.
- **Foreground:** a program that a scheduled task starts cannot take the foreground. Click its window (`qclick.py`), or run `SpikeKid click <x> <y>` / `front.ps1` as `Kid`. Check the result in the probe trace (`PARENTAL_CONTROL_TEST_PROBE_TRACE=1` in the `Environment` value of the service, VM-test build only).
- **Short unlock:** an unlock during a lock that the service applies again lasts about 1–2 seconds. To see the widget in it, run `screendump` from pve2 1.2 s after the `ret` key, not through `shot.sh`.

## Windows 11 VM 103

The child's PC runs Windows 11 (the user, 2026-11-28). VM 103 is the Windows 11 test target.

- Windows 11 Pro 26300.9457, German (de-DE), not activated. The ISO came from microsoft.com (SHA-256 checked against the published value); it is `pve-files:iso/Win11_26300_de-de_x64.iso` on pve2.
- q35, UEFI with Secure Boot (pre-enrolled keys), TPM 2.0 (swtpm), 6 cores, 6 GB RAM, 64 GB SATA disk, e1000e network, a sound card (`ich9-intel-hda`, `driver=none`). No VirtIO drivers and no guest agent.
- SSH: `ssh winvm11` (user `nick`, key `~/.ssh/id_ed25519_winvm`, shell `cmd`). The address comes from DHCP (192.168.1.39 on 2026-11-28). Another old device has an SSH entry for 192.168.1.39 in `~/.ssh/config`; use the alias. Reserve the address in OPNsense, or find it with `ip neigh | grep -i bc:24:11:79:9c:ae` on pve2 after a ping sweep.
- Accounts: `nick` (administrator) and `Kid` (standard user, signed in once). The passwords are in a local file of the user, not in the repo.
- Snapshot `w11-base`: OpenSSH, .NET SDK 10.0.404, Node 24.22.3, the privacy pages off by policy, no automatic restart while a user is signed in. No Parental Control. Roll back with `qm rollback 103 w11-base`.
- RAM: pve2 has 31 GB, and the other VMs use most of it. Run only one test VM at a time: stop VM 102 before you start VM 103, and the reverse.
- The console is 1280×800: `VMID=103 python3 /root/qclick.py <x> <y> 1280 800`, and `qm sendkey 103 …`, `screendump` through `qm monitor 103`.
- Keyboard: the layout is German. `qm sendkey` sends US key codes, so `y` and `z` are swapped. Swap them when you type a password with `typekeys.py`.
- The scripts use VM 102 by default. For VM 103, set `WINVM=winvm11` for `scripts/vm-test.sh`, `scripts/vm/kid-run.sh` and `scripts/vm/spike.sh`. Set `VMID=103` for `scripts/vm/shot.sh` and `scripts/vm/qclick.py`. Example: `WINVM=winvm11 scripts/vm-test.sh`.

## Service on the VM

- The service log is in `C:\ProgramData\ParentalControl\logs\` (the newest file).
- The database is in `C:\ProgramData\ParentalControl\`.
- Test hook for the suspend fallback: set `PARENTAL_CONTROL_TEST_SUSPEND_FAIL=<exe file name>` in the `Environment` value of the service key, then restart the service. Remove the value after the test.
- Test hook for the Storage Lockdown: set `PARENTAL_CONTROL_TEST_WRITE_FAIL=C:\ProgramData\pc-write-fail.flag` in the `Environment` value of the service key, then restart the service. While that file exists, each database write fails and each read works. Create the file as `nick` to start the failure, delete it to end it. Remove the value after the test. The writes fail with `SQLITE_READONLY`, so event 1015 gives the cause "the database is read-only or access is denied", not "the disk is full" (`harden-storage-lockdown`, design D1).
- Test hook for a non-disk failure (only in a build with `-p:VmTest=true`, as `scripts/vm/guest/deploy.ps1` makes it): set `PARENTAL_CONTROL_TEST_CHECK_FAIL=C:\ProgramData\pc-check-fail.flag` in the `Environment` value of the service key, then restart the service. While that file exists, the limit check of each unlocked session throws an `InvalidOperationException`. After 3 failed ticks, event 1015 names the operation "limit check" and "an internal error of the service, not a database error". Remove the value after the test.

## Test switches of the probe

- `PARENTAL_CONTROL_TEST_PROBE_ARGS=gap=<s>` (VM-test build): the probe waits s more seconds after each 10th sample. Keep s at 18 or less: the watchdog of the service ends a probe after 30 s without a line, and a gap over a probe end gives no `PROBE_GAP` (design S15).
- A framework-dependent test program cannot be renamed: the apphost looks for a dll with its own name. Publish a copy with `-p:AssemblyName=<name>` instead (for example `msedgewebview2` for the scenario of #48).

## Time zone and disk tests

These are the VM steps of the change `harden-clock-and-disk` (group 6 of its tasks).

- Change the time zone as `Kid` (a standard user has `SeTimeZonePrivilege`): `tzutil /s "Tokyo Standard Time"`. Show the current zone with `tzutil /g`. Set it back as `nick` with `tzutil /s "W. Europe Standard Time"`.
- Read the registry values: `reg query HKLM\SOFTWARE\ParentalControl`. It shows `ControlTimeZone` and `LastSystemTimeZone`.
- Read the Windows events of the service: `powershell -NoProfile -Command "Get-WinEvent -FilterHashtable @{LogName='Application'; Id=1015,1016,1017,1018} -MaxEvents 20 | Format-List TimeCreated,Id,Message"`.
- Fill the disk as `Kid`: read the free bytes with `fsutil volume diskfree C:`, then `fsutil file createnew %USERPROFILE%\fill.bin <free bytes>`. Free it as `nick`: `del C:\Users\Kid\fill.bin`.
- Do not fill the disk of a snapshot. Roll back to `test-base-net10` after the tests.
