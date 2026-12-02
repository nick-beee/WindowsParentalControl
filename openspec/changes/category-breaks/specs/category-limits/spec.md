# category-limits delta

## MODIFIED Requirements

### Requirement: Keep a suspended process suspended
If a recorded process runs again (for example, the child resumes it with a tool), the system SHALL suspend it again within 70 seconds while its exe still has no time left, while it is still a Blocked Program, or while its App Category is still in a Category Break of its user. The 70 seconds include the 10 seconds of the Pending Suspension. During a Session End Hold of its session, or a Session End Guard that covers it, the system SHALL wait until the hold or the guard ends, and SHALL then suspend it again within 20 seconds.

#### Scenario: Child resumes a suspended game
- **WHEN** Games is exhausted and the child resumes the suspended game with a tool
- **THEN** the system suspends the game again within 70 seconds

#### Scenario: Recorded game during a hold
- **WHEN** the system resumed a recorded game for a sign-out and the hold is active
- **THEN** the system does not suspend the game until the hold ends
- **AND** the suspension record stays

#### Scenario: Recorded game during a guard
- **WHEN** the Session Agent resumed a recorded game for a sign-out, the system refused the hold, and the guard is active
- **THEN** the system does not suspend the game until the guard ends
- **AND** the suspension record stays

#### Scenario: Child resumes a suspended blocked browser
- **WHEN** `chrome.exe` is blocked, a Chrome process is suspended because of the block, Unknown has time left, and the child resumes Chrome with a tool
- **THEN** the system suspends Chrome again within 70 seconds

#### Scenario: Child resumes a game during a Category Break
- **WHEN** a Games Category Break runs, Games has time left, and the child resumes the suspended game with a tool
- **THEN** the system suspends the game again within 70 seconds

### Requirement: Resume suspended programs
The system SHALL resume a suspended process when its exe has time left again under its limit of the day: on a new day, after new Bonus Minutes, after the parent raises or removes a Category Limit or an App Limit, or after an App Rule change gives the exe a limit with time left. A process whose App Category is in a Category Break of its user SHALL NOT resume because its exe has time left again; it SHALL resume at the end of the Category Break if its exe then has time left and is not a Blocked Program (capability category-breaks). It SHALL resume all processes it suspended when the service stops. It SHALL resume the processes of a session when that session ends, as the requirement "Resume Suspended Apps when the session ends" states.

#### Scenario: Next morning
- **WHEN** a game was suspended yesterday and the date changes
- **THEN** the system resumes the game within 60 seconds of the first tick of the new day

#### Scenario: Bonus Minutes approved
- **WHEN** Games is exhausted and the parent approves 15 Bonus Minutes
- **THEN** the system resumes the Games processes within 60 seconds

#### Scenario: Service stop
- **WHEN** the service stops while games are suspended
- **THEN** the system resumes the suspended games before it exits

#### Scenario: Bonus Minutes during a Category Break
- **WHEN** Games is exhausted, a Games Category Break also runs, and the parent approves 15 Bonus Minutes
- **THEN** the game stays suspended until the Category Break ends
- **AND** the system resumes the game within 60 seconds after the end of the Category Break

### Requirement: Suspensions survive a service restart
The system SHALL record each process it suspends, with the reason (a limit, a block or a Category Break). After a service start, it SHALL resume each recorded process that still exists and that has no reason to stay suspended: for a limit, its exe has time left; for a block, its exe is no longer a Blocked Program and has time left; for a Category Break, the stored Category Break of its App Category ended, and its exe has time left and is not a Blocked Program. It SHALL forget records of processes that no longer exist. It SHALL NOT resume a process that it did not suspend.

#### Scenario: Crash while games are suspended
- **WHEN** the service crashes while a game is suspended and starts again on the same day with Games still exhausted
- **THEN** the game stays suspended and the record stays

#### Scenario: Process ID reused
- **WHEN** a recorded process ended and a new process has the same process ID
- **THEN** the system does not resume or suspend the new process because of the old record

#### Scenario: Crash while a blocked browser is suspended
- **WHEN** the service crashes while a blocked Firefox is suspended and starts again with the block still on and Unknown with time left
- **THEN** Firefox stays suspended and the record stays

#### Scenario: Restart during a Category Break
- **WHEN** a Games Category Break runs until 15:10, the system suspended a game because of it, and the service restarts at 15:04 with Games time left
- **THEN** the game stays suspended and the record stays
- **AND** the system resumes the game within 60 seconds after 15:10

### Requirement: Session End Hold
After the system resumes the Suspended Apps of a session because the session ends, it SHALL NOT suspend a process in that session for the Session End Hold (default 60 seconds). The hold SHALL end when the session ends or when its time is over. When the hold ends and the session still exists, the system SHALL suspend again, within 20 seconds, each process of the session whose exe still has no time left, is still a Blocked Program, or is still in a Category Break of the user.

#### Scenario: Tick during the sign-out
- **WHEN** the system resumed a game for a sign-out and its 60-second tick runs 5 seconds later, before Windows closed the game
- **THEN** the system does not suspend the game

#### Scenario: Sign-out cancelled by the child
- **WHEN** the system resumed a game for a sign-out, Notepad asks to save, and the child clicks Cancel
- **THEN** the session stays open
- **AND** Windows closed each program that answered the end-session query before Notepad, as in a sign-out without a Suspended App
- **AND** the hold ends by its time and counts as a hold that did not end with the end of the session
- **AND** the system suspends again, within 20 seconds after the end of the hold, each game process that still exists, while Games is still exhausted

#### Scenario: Sign-out completes
- **WHEN** the system resumed a game for a sign-out and the sign-out completes
- **THEN** the system keeps no suspension record of the processes of that session
- **AND** the next sign-in of the child starts without a hold

#### Scenario: Suspended blocked browser at a cancelled sign-out
- **WHEN** a blocked Chrome is suspended, the system resumes it for a sign-out, and the child cancels the sign-out
- **THEN** the system does not suspend Chrome during the hold
- **AND** the system suspends Chrome again, within 20 seconds after the end of the hold, while `chrome.exe` is still blocked

### Requirement: Minimize a process before its suspension
Before the system suspends a process, it SHALL make the process a Pending Suspension for 10 seconds, and the Session Agent SHALL minimize the visible top-level windows of that process while it still runs. The system SHALL suspend the process after the 10 seconds, also if the agent does not run or answer. It SHALL drop a Pending Suspension without a suspension if the exe has time left again and its App Category is not in a Category Break of the user, if the process ended, if a Session End Hold of the session started, or if a Session End Guard covers it.

#### Scenario: Full-screen game reaches the limit
- **WHEN** Games usage reaches the Category Limit while a game fills the screen
- **THEN** the game window is minimized before the system suspends the game
- **AND** the system suspends the game 10 seconds after the start of the Pending Suspension
- **AND** the child can use the desktop and the other programs

#### Scenario: Agent does not run
- **WHEN** the Session Agent does not run and Games usage reaches the Category Limit while a game runs
- **THEN** the system suspends the game 10 seconds after the start of the Pending Suspension
- **AND** the game window stays where it is

#### Scenario: Bonus Minutes during a Pending Suspension
- **WHEN** a game is a Pending Suspension and the parent approves 15 Bonus Minutes before the 10 seconds end
- **THEN** the system does not suspend the game

#### Scenario: Taskbar click on a minimized Suspended App
- **WHEN** a Suspended App was minimized before its suspension and the child clicks its taskbar button
- **THEN** the window does not come to the front
- **AND** the child can use the desktop and the other programs

#### Scenario: Browser that ran before the block
- **WHEN** Chrome runs in the session of the child and the parent turns on the block for `chrome.exe`
- **THEN** the system makes each Chrome process a Pending Suspension, and the agent minimizes the Chrome windows
- **AND** the system suspends Chrome 10 seconds after the start of the Pending Suspension and does not close it

#### Scenario: Bonus Minutes during the Pending Suspension of a Category Break
- **WHEN** a Games Category Break starts, a game is a Pending Suspension, and the parent approves 15 Bonus Minutes before the 10 seconds end
- **THEN** the system suspends the game at the end of the 10 seconds

### Requirement: Count a Child Resume
A Child Resume SHALL be a check that finds evidence of a run of a recorded process that the system suspended or saw suspended, while its exe still has no time left, is still a Blocked Program, or is still in a Category Break of the user. The check sees the process running again, or suspended again after a run. A process that the system resumed itself, or that ran during a Session End Hold or under a Session End Guard, SHALL NOT count until the system suspends it again or sees it suspended outside a hold and a guard.

#### Scenario: Cancelled sign-outs do not count
- **WHEN** a game is suspended and the child starts a sign-out and cancels it three times in 10 minutes, so that the system or the Session Agent resumes the game each time for the end of the session
- **THEN** the system counts no Child Resume and does not start a Resume Lock

#### Scenario: Resume after Bonus Minutes
- **WHEN** the parent approves Bonus Minutes and the system resumes the game because Games has time left again
- **THEN** the system counts no Child Resume

#### Scenario: Resume during a Category Break
- **WHEN** a Games Category Break runs, Games has time left, the system suspended the game because of the Category Break, and the child resumes it with a tool and plays
- **THEN** the next check counts a Child Resume

### Requirement: Count a run between two checks
When a check sees a recorded process suspended again, outside a Session End Hold and a Session End Guard, while its exe still has no time left, is still a Blocked Program, or is still in a Category Break of the user, the system SHALL compare its user-mode CPU time with the CPU time of the last time that it saw the process suspended. A growth of at least 50 ms SHALL count a Child Resume. After the check, the CPU time of this check SHALL be the new baseline, except when the 30-second gap stopped the count.

#### Scenario: A script suspends the game before each check
- **WHEN** Games is exhausted, the system suspended the game, and a script of the child resumes the game a few seconds after each check and suspends it a few seconds before the next check
- **THEN** each check sees the game suspended with more than 50 ms of new CPU time and counts a Child Resume
- **AND** after the third Child Resume within 10 minutes the system starts a Resume Lock

#### Scenario: A suspended game stays suspended
- **WHEN** the system suspended the game and no tool resumed it, and each later check sees it suspended with less than 50 ms of new CPU time
- **THEN** the system counts no Child Resume

### Requirement: End of a Resume Lock
A Resume Lock SHALL end at the first of these: the next day of the Control Time Zone; new Bonus Minutes of the user; no exe of the counted Child Resumes still has no time left, is still a Blocked Program, or is still in a Category Break of the user. When it ends, the count of Child Resumes of the user SHALL start again at 0. A restart of the service or of Windows SHALL NOT end it: the system SHALL store it and SHALL apply it again after the restart. The count itself is not stored.

#### Scenario: Bonus Minutes end the Resume Lock
- **WHEN** a Resume Lock of the child runs and the parent approves 15 Bonus Minutes
- **THEN** the Resume Lock ends, and the next unlock of the child is not locked again because of it

#### Scenario: Parent removes the block
- **WHEN** a Resume Lock started because the child resumed a blocked Chrome again and again, and the parent removes the block of `chrome.exe` while Unknown has time left
- **THEN** the Resume Lock ends

#### Scenario: Next day
- **WHEN** a Resume Lock of the child runs and the day of the Control Time Zone changes
- **THEN** the Resume Lock ends

#### Scenario: Restart during a Resume Lock
- **WHEN** a Resume Lock of the child runs, Windows restarts on the same day, and the child signs in again
- **THEN** the Resume Lock still runs, and the system locks the session within 70 seconds after the sign-in
- **AND** the system writes no new event and sends the parent no new alert

#### Scenario: The Category Break ends
- **WHEN** a Resume Lock started because the child resumed a game again and again during a Games Category Break, and the Category Break ends while Games has time left
- **THEN** the Resume Lock ends


## ADDED Requirements

### Requirement: Foreground Window exes survive a service restart
The system SHALL store each exe that becomes a Foreground Window exe of a Restricted User on a day. After a service start on the same day, the stored exes SHALL be Foreground Window exes of that user and day, as before the restart. The system SHALL delete the stored exes of the days before the current day. A failed write SHALL NOT stop a probe lock, a suspension or a Category Break.

#### Scenario: Restart during a Category Break with a minimized game
- **WHEN** a Games Category Break runs, the game was a Foreground Window today, the service restarts during the break, and the game stays minimized behind a Study program
- **THEN** the system suspends the game again within 70 seconds after the service start

#### Scenario: Restart while Games is exhausted
- **WHEN** Games is exhausted, the game was a Foreground Window today, and the service restarts while the game runs minimized
- **THEN** the system suspends the game again within 70 seconds after the service start

#### Scenario: Tray helper after a restart
- **WHEN** a Games Category Break runs and the service restarts while a Games tray helper runs that was never a Foreground Window today
- **THEN** the helper keeps running

#### Scenario: Restart on the next day
- **WHEN** a game was a Foreground Window yesterday only and the service starts today
- **THEN** the game is not a Foreground Window exe of today
