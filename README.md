# Password Reset for Jellyfin

Replaces Jellyfin's "Forgot password" screen with a proper email reset.

- **Forgot password** on the sign-in page opens a reset page. People enter their username or email address and get a **single-use temporary password** by email. The page never says whether an account exists.
- **Choose a new password:** after signing in with the temporary password, people must choose a new one before they can carry on. A live checklist shows your rules as they type.
- **Your password rules:** minimum length, capital and lowercase letters, numbers, symbols, no username in the password, and a block on very common passwords. Optionally checked on every password change in Jellyfin too (profile page and Dashboard → Users).
- **Email addresses:** Jellyfin has no email field, so the plugin looks in order at the address saved in the plugin, the one given when the person requested their account with the [Account Requests](https://github.com/kylerobi/jellyfin-plugin-account-requests) plugin, then their **Seerr / Jellyseerr** account.
- **Asks for missing emails:** anyone with no address is asked to add one after they sign in.
- **Dashboard page:** every user's email and where it came from, set or change addresses, send a reset email, cancel a reset. Mail server and Seerr settings can be copied from Account Requests in one click.

Requires **Jellyfin 12**. No other plugins are needed.

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories** (Catalog → ⚙ on some versions) and add:
   - Name: `KyleRobi`
   - URL: `https://raw.githubusercontent.com/kylerobi/jellyfin-plugin-repo/main/manifest.json`
2. Install **Password Reset** from the catalog and restart Jellyfin.
3. Open **Dashboard → Password Reset**, fill in the **Email** tab (and **Seerr** if you use it), send a test email, then press **Save**.

## How it works

- **Nobody can be locked out by someone else.** Asking for a reset doesn't change anything: the current password keeps working. Only when someone signs in with the emailed temporary password does it become the account's password, and it can't be used again after that. Unused temporary passwords expire (60 minutes by default).
- Only a salted hash of the temporary password is kept, in `plugins/configurations/PasswordReset/users.json`, together with any email addresses saved in the plugin.
- The reset page is at `/PasswordReset/Forgot`, so you can share the link directly.
- Administrators can't reset by email unless you allow it. Disabled accounts and accounts that sign in through LDAP or SSO are never reset.
- Requests are limited per IP address and per account, and a new password can't be the temporary one. Other devices are signed out once the new password is chosen (can be switched off).
- The prompts are added to Jellyfin's web client (and the apps built on it, such as Jellyfin for Android and the desktop apps). Apps with their own sign-in screen (Infuse, Swiftfin, TV apps) still accept the temporary password, and the person is asked for a new password next time they open Jellyfin in a browser.

### Email

Port 587 with STARTTLS works with most providers (Gmail, iCloud, Outlook, Fastmail); port 465 isn't supported. Use an app password where your provider needs one. The email's subject and message can be edited, with placeholders `{username}`, `{password}`, `{minutes}`, `{serverName}` and `{loginUrl}`.

### Seerr

Enter Seerr's address as Jellyfin reaches it (for example `http://seerr:5055` on the same Docker network) and its API key (Seerr → Settings → General). Seerr fills in the username as the email for imported Jellyfin users, so only real addresses are used.

## Building

`./build.sh` builds with Docker, or `dotnet publish Jellyfin.Plugin.PasswordReset/Jellyfin.Plugin.PasswordReset.csproj -c Release` with the .NET 10 SDK.
