## MODIFIED Requirements

### Requirement: The PC reports its policy features
In Server Mode the service SHALL send the list of its policy features in each poll, as the query parameter `features` of the signed request target (for example `/api/device/poll?after=7&features=category_breaks,breaks_off_today,category_modes`). The list SHALL name each policy feature that the PC enforces. With this change the list SHALL contain `category_modes`.

#### Scenario: Poll after the update
- **WHEN** a PC with this version polls the server
- **THEN** the signed request target names `category_breaks`, `breaks_off_today` and `category_modes` in `features`

## ADDED Requirements

### Requirement: Category Modes and Rule Exceptions in a Policy Revision
The service SHALL apply the Category Modes (the optional field `mode` of each App Category of a revision) and the Rule Exceptions (the optional field `exception` of each App Rule) in the same transaction as the rest of the policy. A revision MAY name the category Browser.

#### Scenario: Browsers allowed from the server
- **WHEN** revision 14 sets Browser to `allowed` with the weekday limit 30 and applies
- **THEN** the PC lets the child start Chrome, and Chrome time counts in Browser

### Requirement: Refuse a revision with an invalid mode or exception
The service SHALL refuse the whole revision, keep the applied policy and write an event if a mode or an exception is not a known value, if the revision sets System or Unknown to Blocked, or if a rule has an exception that `blocked-programs` "Refuse a block that cannot apply" refuses.

#### Scenario: Unknown Blocked in a revision
- **WHEN** a valid signed revision sets Unknown to `blocked`
- **THEN** the PC refuses the revision, keeps the applied policy and writes an event

#### Scenario: Unknown exception value
- **WHEN** a valid signed revision has an App Rule with the exception `maybe`
- **THEN** the PC refuses the revision and keeps the applied policy

### Requirement: The PC keeps its Category Modes with an older server
If a revision has no field `mode` for a category, the service SHALL keep the stored Category Mode of that category. If an App Rule of a revision has no field `exception`, the service SHALL give it `block` if its `isBlocked` is true, else `inherit`. If a revision does not name Browser in its App Categories, the service SHALL keep the stored limit and mode of Browser.

#### Scenario: Revision of an older server
- **WHEN** the PC has Browser Blocked and applies a revision of a server before this change, with the rule `chrome.exe` in Unknown and `isBlocked` true
- **THEN** the rule `chrome.exe` is in Unknown with `block`, Browser stays Blocked, and Chrome is a Blocked Program

#### Scenario: Unblocked rule of an older server
- **WHEN** the PC applies a revision of a server before this change with the rule `firefox.exe` in Unknown and `isBlocked` false
- **THEN** the rule `firefox.exe` has `inherit`, and Firefox is not a Blocked Program

### Requirement: Browser usage to an older server
If the server does not report the feature `category_modes`, the service SHALL add the Category Usage of Browser to the Category Usage of Unknown in each usage summary that it sends to that server, and SHALL send no row for Browser.

#### Scenario: Usage upload to an older server
- **WHEN** the child used Browser for 20 minutes and Unknown for 10 minutes today, and the server does not report `category_modes`
- **THEN** the usage summary of today has 30 minutes for Unknown and no row for Browser

### Requirement: Pairing sends the Category Modes
At a Pairing the service SHALL send its Category Modes, its Rule Exceptions and the category Browser with its policy. If the server refuses this first policy, the Pairing SHALL fail and the Admin app SHALL show the error of the server.

#### Scenario: Pairing with a server of this version
- **WHEN** a PC with Browser Allowed and a Games rule with `allow` pairs with a server of this version
- **THEN** revision 1 for that PC has Browser Allowed and the Games rule with `allow`
