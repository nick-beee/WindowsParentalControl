# Spec Delta

## MODIFIED Requirements

### Requirement: The status shows only the data of the agent user
The status answer on an Agent Channel SHALL contain only the prompts, the capture requests, the Suspended Apps and the Pending Suspensions of the user of that channel, and only the Child Notices of the session of that channel. A status poll SHALL clear a capture request only of that user.

#### Scenario: Status poll of another process
- **WHEN** the parent asks for a screen capture of the child and a process of the child sends `GET /api/agent/status?user=Kid` before the next poll of the agent
- **THEN** the agent of the child still gets the capture request with its next poll

#### Scenario: Child Notice for another session
- **WHEN** the service makes a Child Notice for the session of an Administrator
- **THEN** the status answer on the Agent Channel of the child does not contain it

### Requirement: No limit depends on data of the Session Agent
The child controls its Session Agent, so the service SHALL NOT use data from the agent for Category Usage, the set of Foreground Window exes, App Usage, the Allowance Time, a Category Limit, a suspension, or a resume because time is available. Agent data SHALL only show texts, mute and minimize windows, answer prompts, add screen captures, ask for a Session End Hold under its rate limit, get a Request Token that proves only the user of a Grace Request, and confirm the Child Notices of its own session.

#### Scenario: Agent with injected code
- **WHEN** the child injects code into its Session Agent that reports a Study exe while a game is in front
- **THEN** the Games usage increases as without the injected code

## ADDED Requirements

### Requirement: The status answer carries the open Child Notices
The status answer on an Agent Channel SHALL carry at most 3 open Child Notices of the session of that channel, the oldest first, for a Restricted User and for each other user. Each notice SHALL have its number, its kind, its title, its text, its hold time and its creation time. A notice SHALL have a title of at most 100 and a text of at most 300 characters, so that the largest status answer fits in one frame.

#### Scenario: Notice for an administrator session
- **WHEN** the parent signs in to an Administrator account and the service makes a Child Notice for that session
- **THEN** the next status answer of the agent in that session carries the notice

#### Scenario: Largest status answer
- **WHEN** each list and each text of the status answer has its largest size, with 3 Child Notices
- **THEN** the answer fits in one frame of 64 KB

### Requirement: The status poll confirms the Child Notices
A status poll MAY carry the field `noticeAck`: the highest number of a Child Notice that the agent took. The service SHALL then drop each open notice of the session of the channel up to that number, and SHALL NOT send it as a message box. A missing, negative or non-number field SHALL change nothing and SHALL NOT close the channel. The service SHALL ignore a user name or a session ID in the poll.

#### Scenario: Confirmation
- **WHEN** the agent took the notices 7 and 8 and its next status poll carries `noticeAck` 8
- **THEN** the service drops both notices and the next status answer does not carry them

#### Scenario: Earlier agent
- **WHEN** an agent without this change sends a status poll without `noticeAck`
- **THEN** the service answers as before and keeps the open notices
