# Sign-in brute-force throttle

Decision 21/11/2026, from system test 5.4 TC-SEC-022: before this change `POST /api/auth/sign-in` answered every wrong password with 401 (then MSG09, now MSG07 after the message renumbering on main) without any limit, so a password could be guessed without bound.

## Rule

- The API counts failed sign-ins per identifier. The identifier is the trimmed, upper-cased `userName` exactly as sent: username, phone number or customer email.
- After `SignIn:MaxFailures` failures (default **5**) inside `SignIn:WindowMinutes` (default **15**), further attempts for that identifier are refused with **HTTP 429** and the same **MSG07** body as a wrong password. This applies even when the password is now correct. The block lasts until the oldest counted failure leaves the window.
- Unknown identifiers are counted and refused the same way. The status code and message never reveal whether an account exists or whether only the password was wrong.
- A successful sign-in clears that identifier's counter.
- The counter is in memory. It is per API instance and is lost on restart. That is acceptable for the single API container in `compose.prod.yaml`. A multi-instance deployment needs a shared store first.
- The rule does not lock the account. Admin locking (UC-31, `LockoutEnd`) is unchanged, and recovery still never unlocks an account (GBR-073).

## Configuration

| Key | Default | Range |
|---|---|---|
| `SignIn:MaxFailures` | 5 | 1–1000 |
| `SignIn:WindowMinutes` | 15 | 1–1440 |

`appsettings.Development.json` raises `MaxFailures` to 50 so local browser tests that mistype on purpose are not blocked. Integration tests can override the value per host.

## Client behaviour

Web and mobile already display the server message, so a 429 shows the MSG07 text. No new message code is added, because a new code would become a signal about the account.
