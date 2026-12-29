# Glossary

## User Sign-In (Logon)
A Windows interactive session logon event (`OnUserLogon`) initiated when a user authenticates at the Windows logon screen and enters a new interactive desktop session. Does not include workstation unlock events.

## User Sign-Out (Logoff)
A Windows interactive session termination event (`OnUserLogoff`) initiated when a user explicitly signs out of Windows, closes all running applications, and destroys the active session. Does not include workstation lock events.

## Restricted User
A managed Windows user account subject to daily screen time quotas, scheduled curfew boundaries, and forced session locks enforced by Parental Control Service.

## Admin / Unrestricted User
A Windows user account with administrative privileges or unrestricted status that bypasses quota and curfew enforcement. Monitored optionally for unauthorized access alerts.

## Session Telegram Notification
An automated push message sent to the administrator's Telegram chat upon user sign-in or sign-out, containing identity, timestamp, machine name, and screen time status.
## Admin Access Verification
An interactive Telegram security alert dispatched when an unrestricted or administrator user signs in. Contains machine name, timestamp, and an immediate remote lock action (`LOCK_SESSION:<id>`) allowing the administrator to instantly lock the workstation if the logon was unauthorized.

## Interactive Session Prompt
An administrative message dispatched into an active user session requiring user acknowledgement (confirmation or decline with an optional explanatory reason) within a defined countdown window.

## Prompt Turnaround Duration
The elapsed duration between the initial presentation of an Interactive Session Prompt on the user screen and the receipt of the user response or expiration timeout.

## Offline Notification Queue
A persistent local storage repository retaining system alerts and session lifecycle notifications during periods of host network unavailability, preserving original event occurrence timestamps until network connectivity is restored.


## App Category
A kind of program that a limit applies to. The set is fixed: Games, Video, Social, Study, Creative, System, Unknown and Browser. An exe that no App Rule matches is in Unknown. System is never counted and never suspended. Browser has the 15 default browser rules and is Blocked by default. Each category has a Category Mode (column `app_categories.mode`).

## App Rule
A rule that maps an exe to one App Category. It matches the exact exe file name, a folder prefix of the full exe path on a whole folder boundary, or the Package Family Name of a Store package (a Package Rule). The match ignores letter case. A file-name rule wins over a Package Rule, a Package Rule wins over each folder rule, and the longest folder wins over a shorter one. A rule can carry an App Limit. Each rule has a Rule Exception. The PC stores the category in the column `app_rules.app_category`, and its Legacy Shape in the old column `app_rules.category`. With the change `app-definitions` (proposed), an App Rule is one match of an App, and the App gives the category, the App Limit and the Rule Exception.

## Package Family Name
The name of a Store package without its version: `<Name>_<PublisherId>`, for example `Microsoft.WindowsNotepad_8wekyb3d8bbwe`. Name has 3 to 50 characters of `A-Z`, `a-z`, `0-9`, `.` and `-`. PublisherId has 13 characters of `a-z` and `0-9`; it is a hash of the publisher name in the signing certificate of the package. The service reads it only from the name of a package folder below the real `%ProgramFiles%\WindowsApps\` folder (`<Name>_<Version>_<Arch>_<ResourceId>_<PublisherId>`, ResourceId often empty), never from data of the child.

## Package Rule
An App Rule that matches a Store package by its Package Family Name, for each version of the package. It matches an exe only if the exe is at least one folder below a package folder of that family in the real `%ProgramFiles%\WindowsApps\` folder. It never matches a bare file name or another folder. A Package Rule can have each Rule Exception, and a Blocked category blocks the Store exes of its Package Rules. The default Package Rules put the Windows 11 inbox apps Notepad, Windows Terminal, the Widgets board, Calculator, Snipping Tool and Clock in System, and Paint in Creative. The service writes them one time per install; a default that the parent deletes stays deleted.

## App Limit
An optional weekday and weekend minute value on an App Rule. It replaces the Category Limit for the exes of that rule, but it compares against the same Category Usage. Example: Games 120 minutes and Minecraft 180 minutes. Then the other games stop when all games together reach 120 minutes, and Minecraft stops when all games together reach 180 minutes. With the change `app-definitions` (proposed), the App Limit is on an App and applies to each exe of each rule of the App, with the same meaning.

## Category Usage
The whole minutes that a Restricted User spends with an exe of one App Category as a Counted Process on one day. The Session Probe samples give the time, under the gap rule. System and a locked session add no time. No data of the Session Agent adds time.

## App Usage
The minutes of a Restricted User for one exe name and App Name on one day, and for each hour of that day (the App Activity). The Session Probe samples give the time, the same samples as the Category Usage; no data of the Session Agent adds time. Each row keeps the last full exe path and the last window title. Two exes with the same file name and different App Names get separate rows. The App Usage changes no limit; the window title never leaves the PC.

## App Name
The display name of a counted exe, from its Store package (the display name in the package manifest), its game library folder (the first folder below `steamapps\common`, `Epic Games`, `Riot Games` or `XboxGames`) or its version information (the ProductName, then the FileDescription), in this order. A row without one shows the exe name. It is cosmetic and untrusted text: the admin pages show it only as text and always with the exe name, and it never matches an App Rule or changes a category, a limit, a Break, a Category Break or a block. It is not the App Label of an App, which the parent sets.

## Category Limit
The daily limit of an App Category: the weekend value on Saturday and Sunday, the weekday value on the other days, plus today's Bonus Minutes. A category can have no limit.

## Suspended App
A process of a Restricted User that the service suspends (`NtSuspendProcess`) for one of three reasons: its exe has no time left under its App Limit or Category Limit, its exe is a Blocked Program and the process is not a Blocked Start, or its App Category is in a Category Break. The process stays open and its audio is muted. The service records it with the reason. It resumes it when no reason applies any more (time is available again, the block ends, or the Category Break ends), when the service stops, or when its session ends (sign-out, restart, shutdown or Forced Logoff), so that it can answer the end-session query of Windows. The service never closes or kills it.

## Pending Suspension
A process that the service suspends 10 seconds later. In this time the Session Agent minimizes the windows of the process while it still runs, because the window of a suspended process cannot be minimized. The service suspends the process at the end of the 10 seconds, also if the agent does not answer. It drops a Pending Suspension without a suspension if the exe has time left again, is not a Blocked Program and is not in a Category Break, the process ended, a Session End Hold of the session started, or a Session End Guard covers the process. Each suspension starts as a Pending Suspension, also a suspension because of a block. A Blocked Start is closed and has no Pending Suspension.

## Session End Hold
A short time (60 seconds) after the service resumed the Suspended Apps of a session because the session ends. During the hold the service suspends no process of that session, also no process of a Blocked Program. The hold ends when the session ends (a confirmed hold) or when its time is over while the session still exists (an unconfirmed hold). An unconfirmed hold writes an event and alerts the parent at most once per day. The child controls the Session Agent that sends the request, so the service grants at most one unconfirmed hold per Restricted User in 15 minutes. A refused request starts a Session End Guard.

## Session End Guard
A short time (60 seconds) after the service refused a Session End Hold. The Session Agent already resumed the Suspended Apps for the end of the session, and the service does not suspend these processes again during the guard. A guard covers only an eligible process: a recorded process that the service suspended, or saw suspended while no guard covered it, and did not resume itself since. A covered process is not eligible until the service suspends it again or sees it suspended again. Without an eligible process no guard starts. A guard does not resume a process and does not stop a new suspension. It ends when the session ends or when its time is over; then the covered processes are suspended again. A guard that ends by its time while the session still exists is unconfirmed. A guard that starts after an unconfirmed guard of the user in 15 minutes is repeated: the service writes an event and alerts the parent at most once per day. A guard never locks the session, and it does not count against the limit of holds.

## Lock Deferral
A time (75 seconds) after the Session Agent reported that the session of a Restricted User ends, or before a Forced Logoff. During the deferral the service does not apply the Enforced Workstation Lock of a limit, a Break, a Schedule Window end or a suspension fallback to that session, because a lock in the first seconds of a sign-out makes Windows end a program before it can ask to save. A lock that becomes due in this time is owed: at the end, if the session still exists, the service checks the session again at once and locks it if a lock is still due. The deferral ends when the session ends or when its time is over. A request during a deferral does not extend it. The child controls the Session Agent that sends the request, so after a deferral that owed a lock and ended while the session still existed, the user gets no deferral for 15 minutes; a Forced Logoff is never refused. The delayed lock of the parent from the admin page waits for the end of the deferral; the lock from Telegram does not wait. The deferral uses a monotonic time, not the wall clock.

## Blocked Program
An exe whose selected App Rule has the Effective Block. The rule precedence of App Rules decides the block, so a file rule without the Effective Block allows an exe below a blocked folder, and a blocked file rule also blocks a Store exe of a package that a Package Rule puts in System. An exe below the Windows folder, an exe below the Parental Control install folder and the Trusted WebView2 Runtime are never a Blocked Program. Each other `msedgewebview2.exe` can be a Blocked Program. The rule keeps its App Category and App Limit; they apply again when the parent removes the block.

## Blocked Start
A process of a Blocked Program that started after the block took effect and after the service started, and that the service detects within 10 seconds after its creation. The service closes a Blocked Start at once. This is the only close of a program of a Restricted User. A process of a Blocked Program that is not a Blocked Start becomes a Suspended App.

## Trusted WebView2 Runtime
An exe with the file name `msedgewebview2.exe` below `Microsoft\EdgeWebView\Application\` in the Program Files (x86) folder or the Program Files folder. These are the folders of the Evergreen WebView2 Runtime, and only administrators can change them. The system never suspends it and a block never acts on it, and it counts as the program that started it. Each other `msedgewebview2.exe` is an ordinary exe, for example a copy of the child, a Fixed Version runtime of an app, or a per-user runtime. It counts as itself. The system suspends it when its category is exhausted, and a block can close it at its start. A blocked file rule for `msedgewebview2.exe` is still refused, because it matches the Trusted WebView2 Runtime too.

## Resume Lock
The Enforced Workstation Lock of each session of a Restricted User after 3 Child Resumes of that user in 10 minutes, of one exe or of different exes. A Child Resume is a check in which the service finds that a Suspended App ran again while its exe still has no time left, is still a Blocked Program, or is still in a Category Break: the check sees it running again, or suspended again after a run, and its user-mode CPU time grew by at least 50 ms since the service last saw it suspended. Without that growth, or if the CPU time cannot be read, it is no Child Resume. A resume by the service itself, or for the end of a session under a Session End Hold or a Session End Guard, is not a Child Resume. One check counts at most one Child Resume per user, and a check less than 30 seconds after the last counted one does not count. The service locks the session again after each unlock and each sign-in. The lock ends on the next day of the Control Time Zone, after new Bonus Minutes, or when no resumed exe has a reason to stay suspended. A Lock Deferral delays it. Each start writes an event, and the parent gets at most one alert per day. It never closes, kills or suspends a program. The service stores the Resume Lock, so a restart of the service or of Windows does not end it. The count of Child Resumes is not stored.

## Language Preset
A named set of default child texts: "de" (German) or "en" (English). A new install uses "de". The preset sets the language of the service messages, the Session Agent and the child request page. It does not change the language of the admin UIs or of the Telegram texts for the parent, which are German. A preset switch replaces only the texts that the parent did not edit. The Indonesian preset "id" is removed: at the start, an install with "id" changes to "de" with the rule of a preset switch.

## Admin Session
The signed-in state of the parent in the Remote Admin Interface. It is a token with an issue time and a session epoch. It is valid for 12 hours. A logout, a restart of the service, or a new session epoch (a new TOTP secret or "Sign out all web sessions" in the Admin app) ends it. Each route below `/api/admin/` except the login and the logout requires a valid Admin Session.

## Untrusted Data Folder
A data folder (`C:\ProgramData\ParentalControl`) or an item in it that an account other than SYSTEM or the Administrators group owns or can change, for example a folder that the Restricted User made before the install. The service never uses its content. At the start it renames the folder to `ParentalControl.untrusted-<guid>` and starts with a new database. If the rename fails, the service leaves the folder alone and uses a Relocated Data Folder. A link as the data folder is not moved; the service deletes the link itself.

## Relocated Data Folder
A new data folder `C:\ProgramData\ParentalControl-<32 random hex digits>` that the service creates, with its final owner and rules, when it cannot make the configured data folder safe. The service stores its path in the admin-only registry value `HKLM\SOFTWARE\ParentalControl\DataFolderPath`, and each component reads the data folder from there. It starts with a new database.

## Data Folder Lockdown
The state of the service while no data folder works. The service does not stop: it applies the Enforced Workstation Lock to each active session of a user who is not an administrator, and it tries the data folder step again every minute. It never closes or kills a program.

## Break Rule
The rule of one Restricted User for the whole session: on or off, N minutes of use (10 to 240) and M minutes of break (5 to 120). N is the longest block of use: with a daily allowance, the Break Plan makes the blocks shorter and of the same length. Only Bonus Minutes make a block longer than N (change `bonus-into-current-block`). A Restricted User without a stored rule has the default rule: on, 45 minutes of use, 10 minutes of break. An Administrator or an unrestricted user has no Break.

## Break Plan
The division of the remaining time of a day into the smallest number k of blocks of at most N minutes, all of the same length (at most 1 minute of difference), with a Break between two blocks (change `even-break-pacing`). For the session, the time is the remaining Allowance Time without the Bonus Minutes of the cycle; if the blocks and the Breaks do not fit before the Schedule Window end, the window caps it. For a Category Break Rule, the time is the remaining Category Limit without the Bonus Minutes of the cycle. The Bonus Minutes go into the current block and add no block and no Break (change `bonus-into-current-block`). Without a daily allowance below 1440 minutes (or without a Category Limit), there is no plan and the blocks are N minutes. The last block ends with the day, so no Break comes after it.

## Break Point
The Continuous Use (or the Category Play Time) at which the next Break of the current cycle starts: the block length of the Break Plan, or N without a plan, plus the Bonus Minutes of the cycle. The service stores it for the cycle and computes it again only when the allowance, the Schedule Window end, the day or the rule changes. New Bonus Minutes move it later by their minutes, also after a warning; then the warnings come again (change `bonus-into-current-block`). Else it never moves a Break for which a warning went out, and a new Break Point is at least 5 minutes ahead. The service stores the Bonus Minutes of the day that a Break Point already has, so each bonus moves it one time only.

## Continuous Use
The whole minutes of use of a Restricted User since the last Rest or Break. The service counts the same unlocked session minutes that it adds to the Allowance Time. It never uses data from the Session Agent for this count.

## Rest
A time without use: the session is locked or disconnected, the user is signed out, or the PC sleeps or is off. A Rest of at least M minutes sets Continuous Use to 0.

## Break
A time of M minutes after N minutes of Continuous Use. The service sends a message with the end time and locks the session with the Enforced Workstation Lock. It locks the session again after each unlock and each sign-in until the end. A Break never closes, kills or suspends a program, and it ends at the latest at the end of the Schedule Window. The parent can end a running Break. It is not a Category Break, which suspends the programs of one App Category and keeps the session unlocked.

## Lock Reason
Why the session of a Restricted User is locked now: outside the Schedule Window, no Allowance Time left, a running Break, or another lock. The service decides it from its own state for each status answer of the Agent Channel, in this priority, and the widget and the tray tooltip of the Session Agent show its text. Only the Break text says "Pause".

## Category Break Rule
The rule of one Restricted User for one App Category except System: on or off, N minutes of Category Play Time (10 to 240) and M minutes of Category Break (5 to 120). A category without a stored rule has no Category Break; there is no default rule. It is independent of the Break Rule of the session.

## Category Play Time
The whole minutes of Category Usage of one App Category of a Restricted User since the last Category Rest or Category Break of that category. The service adds the same minutes that the Session Probe samples add to the Category Usage, at the same moment, so only a Counted Process adds time. It never uses data from the Session Agent. Idle time in front of a program counts, as it counts for the Category Usage.

## Category Rest
A time of at least M minutes of the Category Break Rule in which an App Category adds no Category Usage, for any reason: another program, a lock, a sign-out, sleep or the PC off. It sets the Category Play Time of that category to 0. The change of the day is no Category Rest.

## Category Break
A time of M minutes after N minutes of Category Play Time of one App Category. The service sends a message with the end time and suspends the processes of the exes of that category that were a Foreground Window today, as Suspended Apps with the reason "category break". The session stays unlocked and the other categories keep working. It never closes or kills a program. It ends at the latest at the end of the Schedule Window, and the parent can end it. A Break of the session, the Allowance Time, the Schedule Window and the Category Limit of the category come first.

## Control Time Zone
The Windows time zone that gives each day, weekday and time of day of a limit: the Allowance Time, the Schedule Window, the Category Limits, the Grace Requests, the capture quota and the end of a Break. Only an administrator can change it (registry value `HKLM\SOFTWARE\ParentalControl\ControlTimeZone`, set in the Admin app). A change of the Windows time zone by the Restricted User has no effect on a limit.

## Pending Usage
Counted minutes of Allowance Time or Category Usage that the database did not store yet, for example on a full disk. The service keeps them in memory, adds them to the stored minutes for each limit check, and stores them at the next successful write.

## Storage Lockdown
The state of the service after 3 failed ticks within 10 minutes, or after a failed probe write in the first tick after the start. A tick fails if a database write fails or if the count of the session time or a limit check (the Allowance Time, the Schedule Window, a Category Limit or an App Limit) cannot run, for any reason. The service applies the Enforced Workstation Lock to each active session of a user who is not an administrator, at least every 2 seconds, and alerts the parent with the failed operation and the cause, at the first entry of a day and again at an entry with another cause on that day. It ends after a successful write and a successful limit check when the volume has at least 100 MB free. It never closes or kills a program.

## Request Window
A window of the Session Agent that shows the child request page of the local service (`http://127.0.0.1:5050/request`) in an embedded WebView2. It loads no other page, opens no other window, file or program, and has no browser tools. It uses only the machine-wide Evergreen WebView2 Runtime and a new, empty data folder for each open. Each open gets a new Request Token, which the window sends as a cookie. If it cannot show the page, it shows a text of the Language Preset. The Session Agent never starts a browser for a Grace Request.

## Request Token
A random secret (32 bytes) that the service gives to the Session Agent through its Agent Channel for one open of the Request Window. The service maps it to the launch record of that agent and takes the user and the session of `/request` and `/api/request` only from it, never from the request. It is valid for 60 minutes, only while the agent of its launch record runs, and only until the same agent gets a new token. The service gives it only to a Restricted User and keeps only its hash. The child can read its own token, so it proves only which user sends a Grace Request; the parent still decides.

## Agent Window Budget
At most 5 minutes in any 60 minutes of unlocked time in which the Session Agent, as a counted process of a Session Probe sample, adds no Category Usage and does not count toward the lock of a program that is never suspended. Only the agent's own time is exempt; another process in the same sample still counts. It does not change the Allowance Time, Continuous Use, a Break or the Schedule Window. It reads only probe samples, never data of the Session Agent.

## Session-End End
An end of a Session Probe that the service did not ask for, after which the sign-out of its session, the end of the session or a stop of the service comes within 90 seconds. Windows ends the probe at a sign-out before the service knows about it. The service needs no new probe for it, and it gives no event, no alert and no budget item. Data of the Session Agent never decides it.

## Benign End
An end of a Session Probe within 15 seconds after a resume from sleep or hibernation (the resume window). The service starts a new probe at once, and the end gives no event and no budget item.

## Session Probe
A console program (`ParentalControl.Probe.exe` in `{app}\probe`) that the service starts as SYSTEM, with a restricted token, in the session of each Restricted User. It samples the Foreground Window, the focus window, the windows of other processes below the Foreground Window and the window below the cursor, at random intervals of at most 10 seconds. It sends the window handles and the thread and process ids of each sample to the service through an anonymous pipe. It opens no process and writes no file. The child cannot end, suspend or open it. The service ends it at the sign-out of its session and at the service stop, and starts a new one after an end that it did not ask for.

## Agent Channel
A named pipe that the service creates for each start of the Session Agent, with access for SYSTEM only. The service opens the client end itself and gives it to the agent as an inherited handle (`--channel`). The agent sends its status polls, prompt answers, screen captures, session-end requests and Request Token requests through it. The service takes the user and the session of a message from the launch record of the agent, never from the message. The channel proves which agent process got the handle, not that its data is true, so no limit reads it. It replaces the HTTP routes below `/api/agent/`.

## Counted Process
A process of a Session Probe sample that adds Category Usage. These are the entries of a sample:
- The Foreground Window, the focus window and each window of another process below the Foreground Window count, except an entry in System.
- The window below the cursor counts only if it has `noActivate`, except in System. Without `noActivate` it counts no time, but its exe can be suspended.
- A process of the Trusted WebView2 Runtime counts in the same role as its creator: the first parent process that is not a process of the Trusted WebView2 Runtime. Each other `msedgewebview2.exe` counts as itself, by its App Rule.
- The Session Agent counts in Unknown, except during an active Interactive Session Prompt of the user and within the Agent Window Budget. Below the cursor it counts nothing. Only the agent that the service started (its launch record) gets these exemptions; a copy of the agent exe that the child started is a normal Unknown exe.

The service adds the time of a sample at most one time to each App Category of its Counted Processes.

## Blind Sample
A sample of the Session Probe that shows that a window or a desktop is there, but that the service cannot attribute to an exe. It is one of these:
- The input desktop cannot be opened or set (`blind: desktop`).
- A window is in front, but it gives no thread (`blind: window`).
- More than 8 other processes have visible windows below the Foreground Window, or the walk passed 4096 windows (`blind: children`).
- An entry is Unreadable: the access is denied, or the process is in another session.

A Blind Sample counts toward the lock of the budget. After the first such lock of a Restricted User on a day, each Blind Sample of that day locks at once (the strike). Both locks are Probe Locks. The service ignores a Blind Sample if the session is not active or is locked.

## Budget Item
An item that counts toward the lock of the budget like a Blind Sample, but never triggers the strike, because an honest action or a real probe bug can also cause it. It is one of these:
- A sample with an Ended entry (the window closed between the sample and the read) in a role that would count time.
- The gap item of the gap rule: a gap of more than 12 seconds whose two samples are not the same, and each gap of more than 60 seconds. A gap over an end of the Session Probe is no gap item.
- A long sample: a sample that takes more than 12 seconds, for the gap that ends at it.
- From the 3rd unexpected end of the Session Probe within 10 minutes, each further unexpected end. A Session-End End and a Benign End are no Budget Item.

A sample adds at most one Budget Item. At the 6th Blind Sample or Budget Item of a Restricted User within 10 minutes of unlocked, connected time, the service locks the session. The service ignores a Budget Item if the session is not active or is locked.

## Probe Lock
An Enforced Workstation Lock that comes from the data of the Session Probe. It is one of these:
- The lock at the 6th Blind Sample or Budget Item within 10 minutes, and the strike.
- The lock of a program that is never suspended after 60 seconds in an exhausted App Category.
- The lock of a full set of suspend candidates (`ForegroundHistory`).

A Probe Lock applies only if the parent switched the probe locks on. Else the service is in Shadow Mode. The locks of the Allowance Time, the Schedule Window, a Break, the Data Folder Lockdown and the Storage Lockdown are not Probe Locks.

## Shadow Mode
The state of the service while the probe locks are off: the setting `probe_locks_enforced` is not "1". A new install and the update to the release of the Session Probe start in Shadow Mode. At each decision for a Probe Lock, the service does not lock. It writes the event `PROBE_WOULD_LOCK` with the reason and alerts the parent, at most one time for each Restricted User, day and reason (for a program that is never suspended, for each exe and day). The budget and the strike advance as if the service had locked. The counting from the Session Probe and the suspensions work as in normal operation. Only the parent switches the probe locks on, in the web admin.

## Policy Server
An optional server (one Docker container, on the LAN or on a remote host) that holds the policy of one or more paired PCs, serves the web admin over HTTPS, and signs each Policy Revision and each Server Command. It keeps all its data in the volume `/data`. It has its own TOTP sign-in, which the parent sets up with a Setup Token. It never enforces: the service on the PC enforces. `docs/server.md` describes the install.

## Local Mode
The mode of a PC that never paired or that unpaired. The service holds the policy in the local database and serves the web admin itself, with the same Admin API as the Policy Server, but only to this PC (and to the LAN only if the parent opens it). This is the behaviour without a Policy Server. The mode is Local Mode while the table `server_link` has no row.

## Server Mode
The mode of a PC after a Pairing: the table `server_link` has its one row. The service takes its policy from the Policy Revisions of the server, keeps it in the local database, and enforces the last applied revision also when the server is not available. The local web admin is off: each `/api/admin/*` route and the login answer 403, and `/admin` shows only "Dieser PC wird vom Server <Adresse> verwaltet.". The request page of the child and the Agent Channel stay. The Admin app is read-only for the policy; Bonus Minutes, the Control Time Zone, the TOTP setup and the data folder stay editable. The PC runs no Telegram bot and sends no request to Telegram: the bot runs on the Policy Server, and the PC sends its Parent Alerts and Grace Requests there (change `server-telegram`). The Telegram fields of the Admin app are read-only; "Move bot to server" makes a Bot Offer. This is the preferred mode.

## Device
A PC that a Pairing connected to a Policy Server. The server knows it by its Device ID. A user on the server is a Device and a Windows SID. The German UI says "Gerät" or "PC".

## Device ID
The id that the Policy Server gives a Device at the Pairing: 16 random bytes in Base64url (22 characters). Each Policy Revision and each Server Command names one Device ID. A removed Device keeps its Device ID; a new Pairing gives a new one.

## Device Key
The key pair that the Pairing makes on the PC: the ECDSA P-256 CNG machine key `ParentalControl-Device`. It is not exportable, and only SYSTEM and the Administrators group can use it. The PC signs each request to the Policy Server with it, with a time and a nonce. The unpair deletes it. The German UI says "Geräteschlüssel".

## Pairing
The step in the elevated Admin app ("Connect to server") that connects a PC to a Policy Server with a Pairing Code. The current policy of the PC becomes the first Policy Revision. The parent confirms the fingerprint of the Server Signing Key always, and the fingerprint of the TLS certificate only if Windows does not trust the certificate. A fingerprint is the first 20 bytes of SHA-256 of the public key, in 4 groups of 8 base32 characters. Only the Admin app pairs and unpairs ("Disconnect from server").

## Pairing Code
A one-time code that the server web admin makes for one Pairing ("PC hinzufügen"): 10 characters of Crockford base32, shown as `ABCDE-FGHJK`. It is valid one time and for 10 minutes. The server refuses it after 5 wrong tries, and it accepts at most 20 wrong codes in one hour from all sources. The German UI says "Pairing-Code".

## Server Signing Key
The ECDSA P-256 key of the Policy Server (`/data/keys/signing.pem`) that signs each Policy Revision and each Server Command. The PC saves its public key at the Pairing and accepts only revisions and commands with a valid signature of it. A backup of `/data` contains it, so the backup needs protection. The German UI says "Server-Signaturschlüssel".

## Policy Revision
A signed document with the complete policy of one Device, the open Bonus Grants and a number that only grows. The PC applies a revision only if the number is higher than the applied one; it never uses a time for the order. The PC applies it in one transaction, or it keeps the applied revision. The server keeps the newest 20 revisions of each Device.

## Bonus Grant
Bonus Minutes that the Policy Server gives, with a server id of 128 random bits. A Policy Revision contains the Bonus Grants of today and of the day before, in the Control Time Zone of the PC. The PC adds each Bonus Grant one time only. Bonus Minutes that the parent gives on the PC add to them. An approval of minutes in the Parent Chat becomes a Bonus Grant, and the child sees the bonus message after the Request Decision applies; a Bonus Grant from the server web admin shows no bonus message. A Bonus Grant of today whose time does not fit moves today's end to the Fitting End in the same Policy Revision; the child then sees the message of the later end.

## Server Command
An action that the parent sends from the web admin of the Policy Server, or with a button in the Parent Chat, to one Device: `lock` (lock the session of a user, with a countdown of 5 to 60 seconds, 15 by default), `sign_out` (sign out a user), `end_break` (end a running Break; from a Break button it carries the start of its Break, and the PC ends only that Break), `end_category_break` (end the running Category Break of one user and App Category; from a button it carries the start of its Category Break; change `category-breaks`) or `security_lock` (lock one session and the console session at once, with no countdown; only the button "Nicht ich — PC sperren" of the administrator sign-in alert sends it). It is signed, runs one time only, and expires 2 minutes after the send in server time. The PC refuses a command whose expiry is more than 10 minutes after the server time, and each command before its first server time. The PC runs it with the rules of the same action in the local web admin. The web admin shows it as waiting, delivered, done, failed or expired.

## Device Policy Edit
Removed by the change `server-telegram`. It was a change of the policy that a Device sent to the Policy Server for a schedule change that the parent approved in the Telegram bot of the PC. Now the bot of the server writes the change into the policy itself, and no route lets a Device change the policy (`/api/device/edits` answers 404).

## Setup Token
A one-time token of 160 bits that sets up the TOTP sign-in of the Policy Server. The log shows it in 4 groups of 8 base32 characters. The server writes a new token to its container log at each start without a TOTP secret, and `pcserver reset-admin` writes one to its own output. Only the newest token is valid, one time and for 24 hours.

## Parent Chat
The one private Telegram chat that the bot of the Policy Server accepts commands, text answers and button taps from (change `server-telegram`). The parent binds it with a Chat Binding Code; a new binding replaces the old chat. The bot sends each Parent Alert and each Grace Request card to it. It is never a group chat. In Local Mode the PC bot uses its configured chat as before.

## Chat Binding Code
A one-time code that the Telegram card of the server web admin makes to bind the Parent Chat: 8 characters of Crockford base32, valid one time and for 10 minutes. The parent sends `/start <code>` to the bot from a private chat. The server keeps only its SHA-256 and accepts at most 20 wrong codes in one hour.

## Parent Alert
A message for the parent about a PC: a sign-in or sign-out notice, the administrator sign-in alert, a Break start, a Category Break start, a blocked start, or an alert of the service such as the Storage Lockdown. In Server Mode the PC sends it to the Policy Server as typed data with an alert id of 128 random bits, and the server sends it one time to the Parent Chat with the name of the Device. In Local Mode the PC bot sends it.

## Request Decision
The answer of the parent to a Grace Request of a Device in Server Mode: approved minutes, an approved schedule exception or day schedule, or a decline with a preset reason or a custom reason. The Policy Server signs it with the Server Signing Key and delivers it on the poll connection for up to 7 days, until the PC confirms it. The PC applies it one time, marks its local request, and shows the child message after the Policy Revision with the change applied. The minutes themselves come as a Bonus Grant.

## Bot Offer
The bot token of a PC that the elevated Admin app sends to the Policy Server ("Move bot to server") in a signed device request. The server accepts it only while it has no bot token, and uses it only after the parent confirms it in the server web admin; it deletes an offer after 24 hours. The PC deletes its local token after the server accepted the offer.

## Policy Feature
A name of a kind of policy item that a PC can enforce, for example `category_breaks` (change `category-breaks`, ADR 0017) or `category_modes` (change `category-allow-deny`, ADR 0020). A PC sends its Policy Features in the signed query of each poll, and the Policy Server refuses an item for a PC without its feature. A Policy Revision that contains such an item names the feature in the settings key `policy_requires`; a PC that does not know a named feature refuses the whole revision and keeps its last policy. The key is never stored on the PC or on the server.

## Fullscreen Layout
The layout of the Adaptive Widget while a Fullscreen Window is in front or held: in the corner of the settings, on the target monitor if the PC has more than one, collapsed to the pill on one monitor if the setting is on, and at the opacity of the settings. The widget leaves it and restores the user layout (its position and collapse state from before) when the Fullscreen Window closes, is minimized, is hidden, is cloaked or no longer covers its monitor, or when a Fullscreen Hold reaches its limit. It changes only the widget: it never locks, suspends or closes anything.

## Fullscreen Window
The window that made the Adaptive Widget take the Fullscreen Layout: a foreground window that covers its whole monitor and is not a window of the Windows shell. The widget remembers its handle and its process id. A handle that belongs to another process later counts as a closed Fullscreen Window. Another fullscreen foreground window becomes the new Fullscreen Window without a change of the layout.

## Fullscreen Hold
The time, at most 20 seconds, in which the Adaptive Widget keeps the Fullscreen Layout while another window is in front and the Fullscreen Window stays valid, for example during a notification. It ends when the Fullscreen Window is in front again. At 20 seconds the widget restores the user layout.

## Child Notice
A session message of the service without a wait (a warning, a request answer, a parent message) that the Session Agent of the session shows in the Notice Overlay (change `child-overlay-notices`). The status answer of the Agent Channel carries it, and the next status poll of the agent confirms it. If the session has no agent that polled in the last 12 seconds, if the agent does not confirm it within 20 seconds, or if its text is too long, the service sends the message as a message box of Windows instead. Its kind is information, warning or final warning. It changes no limit, lock, Break or suspension.

## Notice Overlay
The small window of the Session Agent at the top center of the monitor of the foreground window that shows one Child Notice at a time. It is topmost, never takes the activation or the keyboard focus, lets each mouse click through, has no button, and is not in the taskbar or in Alt+Tab. An information notice shows for 10 seconds, a warning for 15 seconds with a sound, and a final warning until its event (at most 90 seconds). At a lock of the session it hides and drops the warnings; it keeps the information notices and shows them after the unlock.

## Bedtime Extension
A parent command that moves today's Schedule Window end of one Restricted User later: +30 minutes, +60 minutes, or to 23:59 ("Kein Ende heute") (change `bedtime-extension`). It is the schedule exception of today: an existing exception keeps its daily minutes and its start, else the exception copies them from the day schedule or the base limit. It never changes the daily minutes, the start or another day, and the latest end is 23:59. The child gets a message with the new end.

## Breaks Off Today
A parent command that turns the Break Rule and the Category Break Rules of one Restricted User off for today in the Control Time Zone (change `bedtime-extension`). The stored rules do not change. A running Break or Category Break ends at once (the session stays locked until the child unlocks it, and suspended programs resume). The PC stores the day, so a restart keeps it; on the next day the rules apply again with no parent action. In Server Mode it is the field `breaksOffDate` of a user in the Policy Revision, with the Policy Feature `breaks_off_today`.

## Fitting End
The end of today that a grant of N minutes needs: the earlier of the end of the time and the end of the grant, rounded up to 5 minutes, at most 23:59 (changes `bedtime-extension`, `grant-moves-end-by-grant`). The end of the time is the later of now and today's start, plus the remaining Allowance Time with the N minutes, plus its Break padding. The end of the grant is the later of now and today's end, plus N, plus its Break padding, so a grant moves the end only by the granted time. Without a daily allowance below 1440 minutes only the end of the grant applies. The Break padding of a time is the Breaks of its Break Plan and one more Break (for the Continuous Use of the running cycle) when the Break Rule is on, else 0. Each grant of Bonus Minutes for today (an approved Grace Request with any minute option, the Parent Menu, the web admin, the Admin app) computes it at the moment of the grant, before it adds the minutes, and moves today's end to it as a Bedtime Extension if it is later than today's end (change `bonus-moves-today-end`). It never moves the end earlier. An approval button of a Grace Request card shows it as a preview, for example "✅ +30 Min. (bis 20:30)".

## Parent Menu
The menu of inline buttons of the Telegram bot for the Parent Chat (change `telegram-menu`): "📊 Status", "➕ Zeit geben", "🌙 Schlafenszeit", "⏸ Pausen heute aus", "🔒 PC sperren", and "⏹ Pause beenden" while a Break runs. `/menu` and `/start` (after the binding) open it, and the bot edits the same message for each step and offers "⬅️ Zurück". Its actions are the existing parent commands: a Bonus Grant, a Bedtime Extension, Breaks Off Today, the lock of the parent with the Lock Deferral, and the end of a Break. Only the bound Parent Chat can use it. A tap on a menu of more than 1 hour or of an earlier step does nothing and shows a fresh menu. The lock never closes a program.

## Break Countdown
The seconds until the next Break of a Restricted User starts (change `widget-break-countdown`). The service computes it only from its own state, with the same Break Point and the same end-of-day rule as the break tick, and sends it as `breakInSeconds` in the status answer of the Agent Channel. It is null if the Break Rule is off, Breaks Off Today applies, a Break runs, or no Break starts before the end of the day. The widget shows it and counts it down between two status answers. It is a display only: it never moves a Break.

## Compact Counter
The small form of the widget (change `widget-break-countdown`; before: the mini pill): a card in the style of the Notice Overlay with the Break Countdown ("Pause in 12 Min.") and the remaining time of today ("Heute noch 1:05:23"). It is the default form at the first start, at the top right. The child can drag it without an activation, and a button opens the big form with the request button. The Fullscreen Layout uses it on one monitor.

## Category Mode
The mode of an App Category: Allowed or Blocked (column `app_categories.mode`, field `mode` with `allowed` or `blocked`). It is global, for all Restricted Users and, on the Policy Server, for all PCs. In an Allowed category the limits apply. In a Blocked category each exe whose selected App Rule has the Rule Exception `inherit` is a Blocked Program: a new start closes, a running process is suspended, never closed. System and Unknown are always Allowed. Browser is Blocked by default. The Category Limit, the App Limits and the Category Break Rules of a Blocked category stay and apply to its exes with the Rule Exception `allow`.

## Rule Exception
The value of an App Rule (with the change `app-definitions`: of an App) that says how its exes follow the Category Mode (column `app_rules.exception`, field `exception`): `inherit` ("Wie Kategorie", the default) follows the mode, `allow` ("Immer erlauben") never blocks, also in a Blocked category, and `block` ("Immer sperren") always blocks, also in an Allowed category. It replaces the block switch. A rule for System has only `inherit`.

## Effective Block
The block of an App Rule after its Rule Exception and the Category Mode of its category (field `blocked` of the admin routes, read only): on if the Rule Exception is `block`, or if it is `inherit` and the category is Blocked. The rule precedence selects one rule for an exe, and its Effective Block decides whether the exe is a Blocked Program. Protected programs (the Windows folder, the install folder, the Trusted WebView2 Runtime) are never blocked.

## Legacy Shape
The policy in the form that a PC before the change `category-allow-deny` reads (ADR 0020): each App Rule of Browser in Unknown, `isBlocked` as the Effective Block, no Category Mode, no Rule Exception, no Browser. It is exact when the older PC enforces the same for each exe. The Policy Server sends it to a PC without the Policy Feature `category_modes` and refuses a change that makes it not exact for such a PC. The PC keeps its rules in it in the old columns `app_rules.category` and `app_rules.is_blocked`, so a rollback to an older version blocks the same programs.

## App
A program as the parent defines it (change `app-definitions`, proposed): an App Label, one or more App Rules (its matches), one App Category, an optional App Limit and one Rule Exception. The rule precedence selects one App Rule for an exe, and the App of that rule gives the category, the App Limit and the Rule Exception. A match belongs to at most one App. An App has at least one rule. Apps are global; on the Policy Server an App is for all PCs or for one PC.

## App Label
The name of an App that the parent sets or confirms (change `app-definitions`, proposed). It is trusted text of the parent, 1 to 64 characters without control characters, and the web admin shows it only as text. Two Apps in one scope never have the same App Label. It never matches an exe. It is not the App Name: the App Name of an exe never changes it. A migration takes it from a fixed label, from the App Name of an exe in a folder that only an administrator can change, or from the pattern. The App Limit messages to the child name it.
