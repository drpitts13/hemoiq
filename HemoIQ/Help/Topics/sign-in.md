# Sign in (HemoIQ accounts)

By default HemoIQ uses your Windows login: whoever is signed in to Windows is the HemoIQ user. A laboratory whose bench PCs share one Windows logon can switch to **HemoIQ accounts**: then each person signs in to HemoIQ with their own HemoIQ login and password, and everything they do is recorded under that login.

## Turning HemoIQ accounts on

An Administrator opens **Preferences → Users & roles** and:

1. Sets a HemoIQ password for their own account (type it in **HemoIQ password** and choose **Set password**).
2. Sets a first password for every other user. Each person must choose a new password at their first sign-in, so the Administrator never knows the password in use.
3. Ticks **People sign in with HemoIQ accounts** and enters the reason. The change is audited and applies from the next start on every workstation of the database.

Roles and permissions are the same as with Windows logins.

## Signing in

At start-up HemoIQ asks for your login and password. Closing the window closes HemoIQ. **File → Switch User** signs you out and lets the next person sign in; unsaved grades are discarded after a warning. **File → Change Password** changes your own password.

Passwords must have at least 10 characters, must not contain the login and need at least four different characters. They are stored only as a salted PBKDF2-SHA256 hash (210,000 iterations); no password is ever stored, logged or written to the audit log.

## Failed sign-ins and lockout

A wrong password is recorded in the audit log as **sign_in_failed** (the login and the outcome only). After 5 failures in a row the account is locked for 15 minutes (**account_locked**). An Administrator can unlock it sooner with **Unlock** in Users & roles.

## Session lock and re-authentication

With HemoIQ accounts, unlocking a locked session and re-authenticating before **Confirm ID** or **Supervisor review** (when Preferences require it) ask for the HemoIQ password of the signed-in account instead of the Windows password. Each failure counts towards the lockout.
