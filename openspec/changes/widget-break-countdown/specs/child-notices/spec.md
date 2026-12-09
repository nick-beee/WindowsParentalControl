# Spec Delta

## MODIFIED Requirements

### Requirement: The Notice Overlay never takes the focus
The Session Agent SHALL show each Child Notice in the Notice Overlay: a topmost window at the top center of the monitor of the foreground window. The overlay SHALL NOT take the activation or the keyboard focus, SHALL let each mouse click through to the window below it, SHALL have no button, and SHALL NOT show in the taskbar or in Alt+Tab. If the overlay at the top center would cover the visible widget, the overlay SHALL move below the widget, or above it if there is no space below the widget on the monitor. The overlay SHALL follow a drag of the widget within 1 second.

#### Scenario: Warning over a borderless fullscreen game
- **WHEN** a game in borderless fullscreen is the foreground window and a Break warning comes
- **THEN** the overlay shows the warning over the game
- **AND** the game stays the foreground window, keeps the keyboard input and is not minimized

#### Scenario: Click on the overlay
- **WHEN** the child clicks on the overlay during a game
- **THEN** the click goes to the game and the game stays the foreground window

#### Scenario: Widget at the top center
- **WHEN** the child dragged the Compact Counter to the top center of the monitor and a Child Notice comes
- **THEN** the overlay shows below the Compact Counter, and the two do not overlap

#### Scenario: Widget at the top right
- **WHEN** the Compact Counter is at the top right of a monitor of 1920 × 1080 and a Child Notice comes
- **THEN** the overlay shows at the top center, as before
