# Password Reset for Jellyfin

Replaces Jellyfin's "Forgot password" screen with a proper email reset.

- **Forgot password** on the sign-in page opens a reset page. People enter their username or email address and get a **single-use reset link** by email (it works for 30 minutes by default). The page never says whether an account exists. Until a test email has been sent successfully from the **Email** tab (with the current mail settings), the button keeps opening Jellyfin's own reset.
- **Choose a new password:** the link opens a page where people choose a new password. A live checklist shows your rules as they type.
- **Your password rules:** minimum length, capital and lowercase letters, numbers, symbols, no username in the password, and a block on very common passwords. Optionally checked on every password change in Jellyfin too (profile page and Dashboard → Users).
- **Email addresses:** Jellyfin has no email field, so the plugin looks in order at the address saved in the plugin, the one given when the person requested their account with the [Account Requests](https://github.com/kylerobi/jellyfin-plugin-account-requests) plugin, then their **Seerr / Jellyseerr** account. Addresses can also be kept in sync with Seerr.
- **Asks for missing emails:** anyone with no address is asked to add one after they sign in. The address is saved once they open the link sent to it. After that, they can change it on their profile page, confirmed the same way.
- **Dashboard page:** every user's email and where it came from, set or change addresses, send a reset link, cancel a reset. Mail server and Seerr settings can be copied from Account Requests in one click. With the [Email Hub](https://github.com/kylerobi/jellyfin-plugin-email-hub) plugin installed, emails can go through its mail server and look instead.

Requires **Jellyfin 12**. No other plugins are needed.

## Screenshots

Screenshots are from a stock Jellyfin 12.4 web client with no custom CSS.

<p align="center">
  <img src="docs/screenshots/forgot-password.png" width="640" alt="The Forgot your password page: enter your username or email to get a reset link">
  <img src="docs/screenshots/choose-new-password.png" width="640" alt="The page the reset link opens: choose a new password with a live checklist of the password rules">
</p>

<p align="center">
  <img src="docs/screenshots/admin-users.png" width="800" alt="Dashboard → Password Reset, Users tab: each user's email address, where it came from, and buttons to save it or send a reset link">
</p>

<p align="center">
  <img src="docs/screenshots/admin-password-rules.png" width="800" alt="The Password rules tab: minimum length, capital and lowercase letters, numbers, symbols, no username, common passwords, and checking the rules everywhere">
</p>

<p align="center">
  <img src="docs/screenshots/admin-email.png" width="800" alt="The Email tab: mail server, look, reset message, and a live preview of the email">
</p>

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories** (Catalog → ⚙ on some versions) and add:
   - Name: `KyleRobi`
   - URL: `https://raw.githubusercontent.com/kylerobi/jellyfin-plugin-repo/main/manifest.json`
2. Install **Password Reset** from the catalog and restart Jellyfin.
3. Open **Dashboard → Password Reset**, fill in the **Email** tab (and **Addresses** if you use Seerr), send a test email, then press **Save**.

**Tabs and Menus:** Password Reset is meant to run together with [Tabs and Menus](https://github.com/kylerobi/jellyfin-plugin-tabs-and-menus). If that plugin is missing, the settings page offers to install it; if you still have Custom Tabs, it offers to replace it and keeps your tabs and settings. Password Reset works without it too.

## Compatibility

- **Required:** Jellyfin 12 or newer, an SMTP mail server (STARTTLS on port 587) to send the links, and an email address for each person (kept in the plugin, taken from Account Requests or from Seerr).
- **Optional plugins and services:** [Seerr](https://github.com/seerr-team/seerr) (finds email addresses and can keep them in sync), [Account Requests](https://github.com/kylerobi/jellyfin-plugin-account-requests) (its approved addresses are used, and the email look and mail settings can be copied from it) and [Email Hub](https://github.com/kylerobi/jellyfin-plugin-email-hub) (send the emails through its mail server and look).
- **Tested with:** Jellyfin 12.4 in Docker, with Seerr and Mailpit as the mail server. Not tested: Jellyfin before 12, apps with their own sign-in screen (Infuse, Swiftfin, TV apps), which don't show the "Forgot password" change and use the `/PasswordReset/Forgot` link instead.
- **Setup check:** "Forgot password" keeps opening Jellyfin's own reset until a test email has been sent successfully from the **Email** tab with the current mail settings. After you change the mail settings, send a test again. If you update from a version before 1.3.1, send one test email after updating.

## Security

- The pages for asking for a reset, choosing a new password and adding an email address are public (`/PasswordReset/...`), because the people using them can't sign in. They are limited per IP address and per account, and the page never says whether an account exists.
- A reset link works once, expires (30 minutes by default) and is replaced if someone asks again. Asking for a reset changes nothing, so no one can lock someone else out. The token sits after `#` in the link, so it isn't sent to the server in the address or written to a proxy's logs, and only its SHA-256 hash is stored.
- Resetting, editing addresses and every setting need an administrator.
- The plugin's files (users, hashes, settings with the mail password and Seerr key) are readable only by the account Jellyfin runs as, but aren't encrypted. A person's address is removed when their account is deleted.
- If you allow an administrator reset, the link goes to a private file, not the log. See the notes below.

## How it works

- **Nobody can be locked out by someone else.** Asking for a reset doesn't change anything: the current password keeps working until a new one is chosen from the link. A link works once, and asking again replaces the previous link.
- Set **Public Jellyfin address** on the Reset tab (e.g. `https://jellyfin.example.com`) so links in emails always point at the address people use. Left blank, links use the address the reset was asked for on.
- The link's token comes after `#`, so it never reaches the server's logs or a reverse proxy. Only a SHA-256 hash of it is kept, in `plugins/configurations/PasswordReset/users.json`, together with any email addresses saved in the plugin.
- The saved addresses and the settings file (which holds the mail password and Seerr key) aren't encrypted, but on Linux and macOS only the account Jellyfin runs as can open them. Someone's saved address is removed when their Jellyfin account is deleted.
- The page to ask for a reset is at `/PasswordReset/Forgot`, so you can share it directly.
- Administrators can't reset by email unless you allow it. Optionally (off by default, since anyone can ask for a reset link), an administrator's reset link is written to a private file, `PasswordReset/admin-reset-link.txt` in Jellyfin's plugin configurations folder, readable only by the account Jellyfin runs as. The log says that a link was written, never the link. Disabled accounts and accounts that sign in through LDAP or SSO are never reset.
- **Administrators are never locked out.** Unless administrators can recover through this plugin (the private link file, or email reset allowed for them with a successful test email sent from the **Email** tab), the reset page links to Jellyfin's own "Forgot password" instead. Send a test email after changing the mail settings.
- Requests are limited per IP address and per account. All devices are signed out once the new password is chosen (can be switched off).
- The reset itself happens in a browser, so it works whatever app people normally use. The "Forgot password" redirect and the "add your email" prompt are added to Jellyfin's web client (and the apps built on it, such as Jellyfin for Android and the desktop apps); apps with their own sign-in screen (Infuse, Swiftfin, TV apps) don't show them, so share the `/PasswordReset/Forgot` link with those users.

### Email

Port 587 with STARTTLS works with most providers (Gmail, iCloud, Outlook, Fastmail); port 465 isn't supported. Use an app password where your provider needs one. The email's subject and message can be edited, with placeholders `{username}`, `{resetUrl}`, `{minutes}`, `{serverName}`, `{loginUrl}` and `{accentColor}`. Emails come in a layout with a logo header and a footer. When the Account Requests plugin is installed, they use its logo and colours so emails from both match; otherwise choose your own under **Email → Look**. **Copy the format from Account Requests** there copies them into this plugin's settings instead, so they can be changed separately. The **Preview** on the same tab shows each email and follows your edits before you save. Emails edited in version 0.1.0.x (which sent temporary passwords) are switched to the new default, since they have no link.

### Email confirmation and conflicts

The add-your-email prompt shown at sign-in emails a confirmation link to the address typed, and only saves it once the link is opened. If different addresses are held for someone (for example from sign-up and from Seerr) and they never picked one, they're asked which to use. An address another account already has can't be used: they enter a different one. Until the link is opened, the prompt keeps coming back at sign-in to remind them.

### User pages in the Dashboard

Dashboard → Users → a user → Profile has an **Email** box under the name, so you can see or change a person's address without opening the plugin. It's saved with that page's own **Save** button, and an address you set there doesn't need confirming. To hide it, untick **Show an email box on each user's page in the Dashboard** on the Addresses tab.

### Profile page

On each person's own profile page in the web client, the plugin shows their email address with a **Change email address** button, and the password fields sit behind a **Change password** button. To change the address, the person enters the new one twice and a link is emailed to the new address, to prove it's theirs, and the address only changes once it's opened. The address on file, if there is one, is told about the change and gets a link to cancel it. That link works for 7 days, and puts the old address back if the change already went through. The section is hidden for accounts that can't use email reset, or while email isn't set up.

### Seerr

Enter Seerr's address as Jellyfin reaches it (for example `http://seerr:5055` on the same Docker network) and its API key (Seerr → Settings → General) on the **Addresses** tab, then tick **Keep addresses in sync with Seerr**. It's off by default. When on:

- **Reads:** people with no address in this plugin or Account Requests use the one on their Seerr account. Seerr fills in the username as the email for imported Jellyfin users, so only real addresses are used.
- **Writes:** an address set or changed in this plugin is written to the person's Seerr account, and Seerr accounts with no real address are filled in. Only the email is changed. If Seerr can't be reached, it's tried again.
- An address changed in Seerr doesn't replace one held here, because Seerr doesn't check that it belongs to the person.

Addresses that already differ are left alone. Press **Compare** to list them, choose which address each person should have, and press **Update**. Compare also works with sync off; it then only changes Seerr.

### Appearance

The Forgot password page, the reset page and the add-your-email prompt can be restyled from the plugin's **Appearance** tab. Its Custom CSS is added after the plugin's own styles. The quickest change is to override the `--pr-*` variables in a `:root { }` block (for example `--pr-accent` for the button and field colour, `--pr-round` for corner rounding, `--pr-background` for the page background). The tab lists every variable and selector. Jellyfin's own Custom CSS doesn't reach the two pages, because they're separate from the web client.

## Custom CSS examples

The plugin's pages and prompt are styled from its **Appearance** tab. [Jellyfin-CSS](https://github.com/kylerobi/Jellyfin-CSS) has a full Jellyfin theme that this plugin's defaults match, and [docs/password-reset.md](https://github.com/kylerobi/Jellyfin-CSS/blob/main/docs/password-reset.md) has a snippet for the Appearance tab's Custom CSS box that gives the plugin's buttons the same raised, shaded look, plus a table of the most useful `--pr-*` variables.

## Building

`./build.sh` builds with Docker, or `dotnet publish Jellyfin.Plugin.PasswordReset/Jellyfin.Plugin.PasswordReset.csproj -c Release` with the .NET 10 SDK.
