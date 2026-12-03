# Spec Delta

## ADDED Requirements

### Requirement: Category Break messages go to unlocked sessions only
The system SHALL send each session message of a Category Break (the warning, the start, the message during the break and the end) only to an unlocked session of the user. It SHALL NOT send such a message to a locked session, and it SHALL NOT send a message later that it did not send because the session was locked.

#### Scenario: Session locked during the break
- **WHEN** a Games Category Break runs until 15:15, the session of the child is locked from 15:02 to 15:20, and the child starts a game in another unlocked session of the child at 15:05
- **THEN** the system sends the message during the break to the unlocked session only
- **AND** after the unlock at 15:20 the child gets no message of the Games Category Break that the system kept

#### Scenario: Break ends while the session is locked
- **WHEN** a Games Category Break suspended a game and ends at 15:15 while the only session of the child is locked
- **THEN** the system resumes the game in the locked session
- **AND** the child gets no end message, also not after the unlock

### Requirement: No message during the break while its fallback lock runs
While the fallback lock of a Category Break runs for a user and a category, because a process of that category could not be suspended, the system SHALL send no message during the break for that category and user until the Category Break ends. The fallback lock and its alert SHALL work as before.

#### Scenario: Unlock during the fallback lock
- **WHEN** a Games Category Break started at 15:00 until 15:05, the fallback lock locked the session at 15:00:10, the child unlocks at 15:01, and the game still cannot be suspended
- **THEN** the system locks the session again and sends no message during the break before the lock
- **AND** after the unlock at 15:06, after the end of the break, the child gets no message of that Category Break that the system sent while the session was locked or between 15:00:10 and 15:05

## MODIFIED Requirements

### Requirement: Message at the end of a Category Break
If a Category Break suspended at least one process, the system SHALL send a session message at its end that the Category Break ended. Else it SHALL send no message. After a service start, a suspension from before the start SHALL count only if its process is still suspended with its record after the start; a suspension after the start SHALL count as before.

#### Scenario: No game ran
- **WHEN** a Games Category Break ends and it suspended no process
- **THEN** the child gets no message about the end

#### Scenario: Restart and the game closed
- **WHEN** a Games Category Break suspended a game, the service restarts during the break (its stop resumes the game), and the child closes the game before the service suspends it again
- **THEN** at the end of the Category Break the child gets no message about the end

#### Scenario: Restart and the game suspended again
- **WHEN** a Games Category Break suspended a game, the service restarts during the break, and the service suspends the game again after the start
- **THEN** at the end of the Category Break the child gets the message that the break ended

#### Scenario: Service ended without its stop
- **WHEN** a Games Category Break suspended a game and the service process ended without its stop step, so that the game stayed suspended with its record
- **THEN** at the end of the Category Break the system resumes the game and the child gets the message that the break ended
