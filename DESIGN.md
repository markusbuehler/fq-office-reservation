# Design

Daylight blue/lavender palette (carried over from the original sample), mobile first.

| Token | Value | Use |
| --- | --- | --- |
| ink | `#23314c` | Text |
| muted | `#5d6d87` | Secondary text |
| accent | `#6250d1` | Primary actions, own bookings, PWA theme |
| canvas | `#eff3fc` | Page background |
| free / partial / busy / permanent | green / amber / red / grey-striped | Desk states (always with a text label in list + legend) |

- Bottom tab bar below 860 px, top navigation above.
- Touch targets ≥ 42 px, inputs 16 px (no iOS zoom), safe-area insets for installed PWA.
- Desk status is never conveyed by color alone: list view, labels and `aria-label`s carry the state.
- Styles live in `ClientApp/src/styles.css`.
