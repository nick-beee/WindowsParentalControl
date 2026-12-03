# Spec Delta

## REMOVED Requirements

### Requirement: Device Policy Edits
**Reason**: Only the bot of the PC sent Device Policy Edits, for a Telegram approval of a schedule change. In Server Mode the bot runs on the server (spec `server-telegram`), and the server writes the schedule change into the policy itself. A route that lets a device change the policy is no longer needed, so the server removes it.
**Migration**: The server answers 404 at `/api/device/edits`. No released PC calls it: the first PC release with Server Mode contains this change.
