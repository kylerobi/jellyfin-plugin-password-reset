/* Password Reset plugin: added to Jellyfin's web client by the plugin.
   - Sends the sign-in page's "Forgot password" button to the plugin's reset page.
   - After sign-in, asks for an email address when the server has none (and, for resets from version 0.1.0.x,
     for a new password after a temporary one). */
(function () {
    'use strict';
    if (window.__passwordResetLoaded) return;
    window.__passwordResetLoaded = true;

    var S = window.PasswordResetSettings || {};
    var base = S.baseUrl || '';
    var checkedToken = null;
    var busy = false;

    function forgotUrl() { return base + '/PasswordReset/Forgot'; }

    // ---------- "Forgot password" ----------
    document.addEventListener('click', function (e) {
        if (!S.enabled || !e.target.closest) return;
        if (!e.target.closest('.btnForgotPassword')) return;
        e.preventDefault();
        e.stopImmediatePropagation();
        location.href = forgotUrl();
    }, true);

    function checkRoute() {
        if (S.enabled && /^#!?\/?forgotpassword/i.test(location.hash) && !/[?&]native=1/.test(location.hash)) location.replace(forgotUrl());
    }

    // ---------- prompts after sign-in ----------
    function token() {
        try {
            if (window.ApiClient && typeof window.ApiClient.accessToken === 'function') {
                var t = window.ApiClient.accessToken();
                if (t) return t;
            }
        } catch (e) { /* ignore */ }
        try {
            var c = JSON.parse(localStorage.getItem('jellyfin_credentials') || '{}');
            var s = (c.Servers || []).filter(function (x) { return x.AccessToken; })[0];
            if (s) return s.AccessToken;
        } catch (e) { /* ignore */ }
        return null;
    }

    function call(method, path, body) {
        var t = token();
        var headers = { 'Accept': 'application/json', 'Authorization': 'MediaBrowser Token="' + t + '"' };
        if (body) headers['Content-Type'] = 'application/json';
        return fetch(base + '/PasswordReset/' + path, { method: method, headers: headers, body: body ? JSON.stringify(body) : undefined })
            .then(function (r) {
                return r.json().catch(function () { return {}; }).then(function (j) {
                    if (!r.ok) throw new Error(j.error || ('Something went wrong (' + r.status + ').'));
                    return j;
                });
            });
    }

    function check() {
        checkRoute();
        var t = token();
        var onLogin = /^#!?\/?(login|selectserver|startup)/i.test(location.hash);
        if (!t || onLogin) { checkedToken = null; closeOverlay(); return; }
        if (t === checkedToken || busy) return;
        busy = true;
        call('GET', 'Me').then(function (me) {
            checkedToken = t;
            if (me.mustChangePassword) showPassword(me);
            else if (me.emailChoices && me.emailChoices.length > 1) showChoose(me);
            else if (me.needsEmail) showEmail(me);
        }).catch(function () { /* try again on the next check */ }).then(function () { busy = false; });
    }

    // ---------- overlay ----------
    var overlay = null;

    function closeOverlay() {
        if (overlay) { overlay.remove(); overlay = null; }
        document.documentElement.style.overflow = '';
    }

    function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }

    function styles() {
        if (document.getElementById('prStyles')) return;
        var st = document.createElement('style');
        st.id = 'prStyles';
        st.textContent =
            ':root{--pr-box:#000000bf;--pr-blur:var(--theme-blur,16px);--pr-round:var(--theme-roundness,2rem);--pr-field-round:var(--input-roundness,8px);--pr-field:#333;--pr-field-focus:var(--pr-accent);--pr-label:var(--pr-accent);--pr-text:var(--theme-text-colour,var(--jf-palette-text-primary,#dbdbdb));--pr-heading:#fff;--pr-muted:#a8a8a8;--pr-accent:var(--theme-base-colour,var(--jf-palette-primary-main,#00a4dc));--pr-accent-hover:color-mix(in srgb,var(--pr-accent) 82%,white);--pr-button-text:#fff;--pr-shine:var(--theme-menu-shadow-colour,#fff3);--pr-error:#ff7a7a;--pr-ok:var(--watched-indication,#5dd000);--pr-font:"Noto Sans",system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;--pr-backdrop:rgba(0,0,0,.55)}' +
            '#prOverlay{position:fixed;inset:0;z-index:2147483000;background:var(--pr-backdrop);-webkit-backdrop-filter:blur(6px);backdrop-filter:blur(6px);display:flex;align-items:center;justify-content:center;overflow:auto;padding:24px 16px;box-sizing:border-box;font:16px/1.5 var(--pr-font);color:var(--pr-text)}' +
            '#prOverlay *{box-sizing:border-box}' +
            '#prOverlay .pr-card{width:100%;max-width:480px;margin:auto;background:var(--pr-box);-webkit-backdrop-filter:blur(var(--pr-blur));backdrop-filter:blur(var(--pr-blur));border-radius:var(--pr-round);padding:2.6em 2.4em 2em;box-shadow:inset 0 1px var(--pr-shine),0 10px 40px rgba(0,0,0,.5)}' +
            '#prOverlay h2{margin:0 0 .4em;font-size:28px;line-height:1.2;font-weight:700;color:var(--pr-heading)}' +
            '#prOverlay p.pr-sub{color:var(--pr-muted);margin:0 0 1.5em}' +
            '#prOverlay label{display:block;position:relative;height:4em;margin:0 0 1.4em;background:var(--pr-field);border-radius:var(--pr-field-round);transition:background .2s ease}' +
            '#prOverlay label>span{position:absolute;top:.55em;left:1.6em;font-size:.8em;color:var(--pr-label);pointer-events:none;transition:color .2s ease}' +
            '#prOverlay label:focus-within{background:var(--pr-field-focus)}' +
            '#prOverlay label:focus-within>span{color:#fff}' +
            '#prOverlay input{width:100%;height:100%;padding:1.35em 1.45em .35em;margin:0;font:inherit;font-size:1.1em;color:#fff;background:transparent;border:0;border-radius:var(--pr-field-round);outline:none;box-shadow:none}' +
            '#prOverlay ul.pr-rules{list-style:none;margin:-.6em 0 1.4em;padding:0 1.2em;font-size:.88em}' +
            '#prOverlay ul.pr-rules li{color:var(--pr-muted);margin:.15em 0}' +
            '#prOverlay ul.pr-rules li:before{content:"\\25CB";display:inline-block;width:1.4em}' +
            '#prOverlay ul.pr-rules li.ok{color:var(--pr-ok)}' +
            '#prOverlay ul.pr-rules li.ok:before{content:"\\2713"}' +
            '#prOverlay .pr-error{color:var(--pr-error);min-height:1.4em;margin:-.4em 0 .8em;padding:0 1.2em;font-size:.95em}' +
            '#prOverlay button{width:100%;padding:.85em 1.6em;font:inherit;font-size:1.1em;font-weight:600;border-radius:var(--pr-round);border:0;cursor:pointer;background:var(--pr-accent);color:var(--pr-button-text);box-shadow:inset 0 1px var(--pr-shine)}' +
            '#prOverlay button:hover{background:var(--pr-accent-hover)}' +
            '#prOverlay button:focus-visible{outline:2px solid #fff;outline-offset:2px}' +
            '#prOverlay button:disabled{opacity:.6;cursor:default}' +
            '#prOverlay .pr-opt{display:flex;align-items:center;gap:.8em;height:auto;padding:.9em 1.2em;cursor:pointer}#prOverlay .pr-opt input{width:auto;height:auto;flex:none}#prOverlay .pr-opt span{position:static;font-size:1em;color:var(--pr-text);pointer-events:auto}#prOverlay .pr-opt em{color:var(--pr-muted);font-style:normal;font-size:.85em}#prOverlay .pr-opt:focus-within{background:var(--pr-field)}' +
            '#prOverlay .pr-foot{text-align:center;margin-top:1.2em;font-size:.9em}' +
            '#prOverlay .pr-foot a{color:var(--pr-text);cursor:pointer;text-decoration:none;padding:.4em 1em;border-radius:var(--pr-round)}' +
            '#prOverlay .pr-foot a:hover{background:var(--pr-shine)}' +
            '#prOverlay .pr-hidden{position:absolute;left:-10000px;width:1px;height:1px;overflow:hidden}';
        document.head.appendChild(st);
        // The administrator's Appearance CSS loads after the defaults so it wins.
        var link = document.createElement('link');
        link.id = 'prCustomCss';
        link.rel = 'stylesheet';
        link.href = base + '/PasswordReset/Assets/custom.css?v=' + (S.cssVersion || '0');
        document.head.appendChild(link);
    }

    function open(html) {
        styles();
        closeOverlay();
        overlay = document.createElement('div');
        overlay.id = 'prOverlay';
        overlay.setAttribute('role', 'dialog');
        overlay.setAttribute('aria-modal', 'true');
        overlay.innerHTML = '<div class="pr-card">' + html + '</div>';
        // Keep keys inside the dialog, away from the web client's shortcuts and remote-control navigation.
        overlay.addEventListener('keydown', function (e) { e.stopPropagation(); });
        document.body.appendChild(overlay);
        document.documentElement.style.overflow = 'hidden';
        var first = overlay.querySelector('input:not([type=hidden]):not([tabindex="-1"])');
        if (first) setTimeout(function () { first.focus(); }, 50);
        return overlay;
    }

    function signOutLink() {
        return '<p class="pr-foot"><a id="prSignOut">Sign out</a></p>';
    }

    function wireSignOut(el) {
        var a = el.querySelector('#prSignOut');
        if (!a) return;
        a.addEventListener('click', function () {
            closeOverlay();
            checkedToken = null;
            try {
                if (window.Dashboard && typeof window.Dashboard.logout === 'function') { window.Dashboard.logout(); return; }
            } catch (e) { /* ignore */ }
            location.href = base + '/web/#/login';
        });
    }

    function ruleList(r) {
        var items = [];
        items.push(['len', 'At least ' + r.minLength + ' characters']);
        if (r.requireUppercase) items.push(['upper', 'A capital letter']);
        if (r.requireLowercase) items.push(['lower', 'A lowercase letter']);
        if (r.requireNumber) items.push(['number', 'A number']);
        if (r.requireSymbol) items.push(['symbol', 'A symbol, such as ! or #']);
        if (r.disallowUsername) items.push(['user', 'Doesn’t include your username']);
        return items;
    }

    function passes(key, pw, r, username) {
        switch (key) {
            case 'len': return pw.length >= r.minLength;
            case 'upper': return /\p{Lu}/u.test(pw);
            case 'lower': return /\p{Ll}/u.test(pw);
            case 'number': return /\p{Nd}/u.test(pw);
            case 'symbol': return /[^\p{L}\p{Nd}]/u.test(pw);
            case 'user': return !username || username.length < 3 || pw.toLowerCase().indexOf(username.toLowerCase()) < 0;
        }
        return true;
    }

    function showPassword(me) {
        var r = me.rules || { minLength: 8 };
        var rules = ruleList(r);
        var el = open(
            '<h2>Choose a new password</h2>' +
            '<p class="pr-sub">You signed in with a temporary password. Choose a new one to keep using ' + esc(me.serverName || 'Jellyfin') + '.</p>' +
            '<form id="prPwForm" autocomplete="on" novalidate>' +
            '<input class="pr-hidden" type="text" name="username" autocomplete="username" value="' + esc(me.username) + '" tabindex="-1" aria-hidden="true" readonly>' +
            '<label><span>New password</span><input type="password" id="prPw" name="new-password" autocomplete="new-password" maxlength="256" required></label>' +
            '<ul class="pr-rules" id="prRules">' + rules.map(function (x) { return '<li data-rule="' + x[0] + '">' + esc(x[1]) + '</li>'; }).join('') + '</ul>' +
            '<label><span>Confirm new password</span><input type="password" id="prConfirm" name="confirm-password" autocomplete="new-password" maxlength="256" required></label>' +
            '<div class="pr-error" id="prErr" role="alert"></div>' +
            '<button type="submit" id="prSave">Save password</button>' +
            '</form>' + signOutLink());
        wireSignOut(el);
        var pw = el.querySelector('#prPw'), confirm = el.querySelector('#prConfirm'), err = el.querySelector('#prErr');
        function update() {
            Array.prototype.forEach.call(el.querySelectorAll('#prRules li'), function (li) {
                li.classList.toggle('ok', passes(li.getAttribute('data-rule'), pw.value, r, me.username));
            });
        }
        pw.addEventListener('input', update);
        update();
        el.querySelector('#prPwForm').addEventListener('submit', function (e) {
            e.preventDefault();
            err.textContent = '';
            var failing = rules.filter(function (x) { return !passes(x[0], pw.value, r, me.username); });
            if (failing.length) { err.textContent = 'Your new password needs: ' + failing.map(function (x) { return x[1].toLowerCase(); }).join(', ') + '.'; pw.focus(); return; }
            if (pw.value !== confirm.value) { err.textContent = 'The two passwords don’t match.'; confirm.focus(); return; }
            var btn = el.querySelector('#prSave');
            btn.disabled = true;
            call('POST', 'Me/Password', { Password: pw.value, Confirm: confirm.value }).then(function () {
                if (me.needsEmail) { showEmail(me, 'Password saved.'); return; }
                done('Password saved', 'Use your new password next time you sign in.');
            }).catch(function (x) { err.textContent = x.message; btn.disabled = false; });
        });
    }

    function showEmail(me, note) {
        var el = open(
            '<h2>' + (me.pendingTo ? 'Confirm your email address' : 'Add your email address') + '</h2>' +
            '<p class="pr-sub">' + (note ? esc(note) + ' ' : '') + esc(me.serverName || 'Jellyfin') + ' uses it to send you a reset link if you ever forget your password. It isn’t shared or used for anything else. We’ll email a link to confirm it’s yours.</p>' +
            (me.pendingTo ? '<p class="pr-sub"><strong>Your email address isn’t confirmed yet.</strong> We sent a link to ' + esc(me.pendingTo) + '. Open it to finish, or enter a different address below to get a new link.</p>' : '') +
            '<form id="prEmailForm" autocomplete="on" novalidate>' +
            '<label><span>Email</span><input type="email" id="prEmail" name="email" autocomplete="email" inputmode="email" maxlength="254" required></label>' +
            '<label><span>Confirm email</span><input type="email" id="prEmail2" name="email-confirm" autocomplete="off" inputmode="email" maxlength="254" required></label>' +
            '<div class="pr-error" id="prErr" role="alert"></div>' +
            '<button type="submit" id="prSave">Send confirmation email</button>' +
            '</form>' + (me.pendingTo ? '<p class="pr-foot"><a id="prResend">Resend the link to ' + esc(me.pendingTo) + '</a></p>' : '') + signOutLink());
        wireSignOut(el);
        var a = el.querySelector('#prEmail'), b = el.querySelector('#prEmail2'), err = el.querySelector('#prErr');
        var resend = el.querySelector('#prResend');
        if (resend) resend.addEventListener('click', function () {
            err.style.color = ''; err.textContent = 'Sending…';
            call('POST', 'Me/Email/Resend').then(function (r) { err.style.color = 'var(--pr-ok)'; err.textContent = 'Sent again to ' + r.sentTo + '. Check your inbox and spam folder.'; })
                .catch(function (x) { err.style.color = ''; err.textContent = x.message; });
        });
        el.querySelector('#prEmailForm').addEventListener('submit', function (e) {
            e.preventDefault();
            err.textContent = '';
            var v = a.value.trim();
            if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(v)) { err.textContent = 'Enter a valid email address, like name@example.com.'; a.focus(); return; }
            if (v.toLowerCase() !== b.value.trim().toLowerCase()) { err.textContent = 'The two email addresses don’t match.'; b.focus(); return; }
            var btn = el.querySelector('#prSave');
            btn.disabled = true;
            call('POST', 'Me/Email', { Email: v, Confirm: b.value.trim() }).then(function (r) {
                done('Check your email', 'We sent a confirmation link to ' + r.sentTo + '. Open it to finish. Until you do, your address isn’t saved.');
            }).catch(function (x) { err.textContent = x.message; btn.disabled = false; });
        });
    }

    // Several different addresses are held for this person (for example from sign-up and from Seerr): ask which to use.
    function showChoose(me) {
        var firstFree = -1;
        me.emailChoices.forEach(function (o, i) { if (firstFree < 0 && !o.taken) firstFree = i; });
        var opts = me.emailChoices.map(function (o, i) {
            var src = { Plugin: 'saved on this server', AccountRequests: 'from your account request', Seerr: 'on your Seerr account' }[o.source] || '';
            return '<label class="pr-opt"' + (o.taken ? ' style="opacity:.55;cursor:default"' : '') + '><input type="radio" name="prChoice" value="' + esc(o.email) + '"' + (o.taken ? ' disabled' : (i === firstFree ? ' checked' : '')) + '><span>' + esc(o.email) + (o.taken ? ' <em>(already used by another account)</em>' : (src ? ' <em>(' + esc(src) + ')</em>' : '')) + '</span></label>';
        }).join('');
        var anyFree = firstFree >= 0;
        var el = open(
            '<h2>Which email should we use?</h2>' +
            '<p class="pr-sub">We have more than one address for you. ' + esc(me.serverName || 'Jellyfin') + ' sends your password reset links to the one you pick.</p>' +
            '<form id="prChooseForm">' + opts +
            '<div class="pr-error" id="prErr" role="alert"></div>' +
            (anyFree ? '<button type="submit" id="prSave">Use this address</button>' : '<p class="pr-sub">None of these can be used, because other accounts already have them. Enter a different address instead.</p>') + '</form>' +
            '<p class="pr-foot"><a id="prOther">Use a different address</a></p>' + signOutLink());
        wireSignOut(el);
        el.querySelector('#prOther').addEventListener('click', function () { showEmail(me); });
        el.querySelector('#prChooseForm').addEventListener('submit', function (e) {
            e.preventDefault();
            var picked = el.querySelector('input[name=prChoice]:checked');
            var err = el.querySelector('#prErr'), btn = el.querySelector('#prSave');
            if (!picked) return;
            btn.disabled = true; err.textContent = '';
            call('POST', 'Me/Email/Choose', { Email: picked.value }).then(function () {
                done('Email saved', 'Thanks. If you forget your password, use “Forgot password” on the sign-in page.');
            }).catch(function (x) { err.textContent = x.message; btn.disabled = false; });
        });
    }

    function done(title, text) {
        var el = open('<h2>' + esc(title) + '</h2><p class="pr-sub">' + esc(text) + '</p><button type="button" id="prClose">Continue</button>');
        el.querySelector('#prClose').addEventListener('click', closeOverlay);
    }

    window.addEventListener('hashchange', check);
    window.addEventListener('popstate', check);
    document.addEventListener('viewshow', check);
    setInterval(check, 2000);
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', check); else check();

    // ---------- profile page: email address, and the password fields behind a button ----------
    function onProfile() { return /^#!?\/?userprofile/i.test(location.hash); }

    function ownProfile() {
        var m = /[?&]userId=([0-9a-f-]+)/i.exec(location.hash);
        if (!m) return true;
        try { return window.ApiClient.getCurrentUserId().replace(/-/g, '').toLowerCase() === m[1].replace(/-/g, '').toLowerCase(); } catch (e) { return false; }
    }

    function mk(tag, cls, html) { var e = document.createElement(tag); if (cls) e.className = cls; if (html != null) e.innerHTML = html; return e; }
    function btn(label, cls) { var b = mk('button', 'emby-button raised ' + (cls || ''), '<span>' + esc(label) + '</span>'); b.type = 'button'; return b; }
    function field(label, type, name, auto) {
        return mk('div', 'inputContainer', '<label class="inputLabel inputLabelUnfocused">' + esc(label) + '</label><input class="emby-input" type="' + type + '" name="' + name + '" autocomplete="' + auto + '" maxlength="254">');
    }

    function profileStyles() {
        if (document.getElementById('prProfileStyles')) return;
        var st = document.createElement('style');
        st.id = 'prProfileStyles';
        st.textContent =
            '.prCard{margin:0 auto 1.4em;max-width:50em;padding:1.2em 1.5em;background:rgba(255,255,255,.05);border-radius:1.2em;box-sizing:border-box}' +
            '.prCard .prHead{display:flex;align-items:center;justify-content:space-between;gap:1em;flex-wrap:wrap}' +
            '.prCard .prTitle{font-size:.8em;text-transform:uppercase;letter-spacing:.08em;opacity:.65;margin:0 0 .2em}' +
            '.prCard .prValue{font-size:1.1em;word-break:break-all}' +
            '.prCard .prValue.prNone{opacity:.6;font-style:italic}' +
            '.prCard .prBtns{display:flex;gap:.6em;flex-wrap:wrap;margin-top:1em}' +
            '.prCard .prHead .emby-button,.prCard .prBtns .emby-button{margin:0;padding:.6em 1.4em;border-radius:2em;width:auto}' +
            '.prCard .prMsg{margin:.8em 0 0;font-size:.92em;line-height:1.4}' +
            '.prCard .prMsg.prErr{color:#ff7a7a}.prCard .prMsg.prOk{color:#5dd000}' +
            '.prCard .prEdit{margin-top:1em;border-top:1px solid rgba(255,255,255,.1);padding-top:1.2em}' +
            '.prCard .prEdit .inputContainer,.prCard form .inputContainer{margin-bottom:1.1em}' +
            '.prCard form.updatePasswordForm{margin:0!important}' +
            '.prCard form .detailSection{margin-top:1em;border-top:1px solid rgba(255,255,255,.1);padding-top:1.2em}' +
            '.prCard form .detailSection .emby-button{width:auto;padding:.6em 1.4em;border-radius:2em;margin:0}' +
            '.prCard form .detailSection #btnResetPassword.hide{display:none!important}' +
            '.prCard form .detailSection>div:last-child{display:flex;gap:.6em;flex-wrap:wrap;margin-top:.4em}' +
            '.prCard form .detailSection>br{display:none}';
        document.head.appendChild(st);
    }

    function enhanceProfile() {
        if (!onProfile() || !ownProfile() || !token()) return;
        var form = document.querySelector('form.updatePasswordForm');
        if (!form || form.getAttribute('data-pr') === '1') return;
        form.setAttribute('data-pr', '1');
        profileStyles();

        // Password card: one button, the three fields appear when it's pressed.
        var pwCard = mk('div', 'prCard');
        var section = form.querySelector('.detailSection');
        form.parentNode.insertBefore(pwCard, form);
        var pwHead = mk('div', 'prHead', '<div><div class="prTitle">Password</div><div class="prValue">••••••••</div></div>');
        var toggle = btn('Change password', 'prChangePw');
        pwHead.appendChild(toggle);
        pwCard.appendChild(pwHead);
        pwCard.appendChild(form);
        if (section) {
            var cancel = btn('Cancel', 'button-cancel');
            var collapse = function () {
                section.style.display = 'none';
                toggle.style.display = '';
                Array.prototype.forEach.call(form.querySelectorAll('input'), function (i) { i.value = ''; });
            };
            section.style.display = 'none';
            toggle.addEventListener('click', function () {
                section.style.display = '';
                toggle.style.display = 'none';
                var first = form.querySelector('input'); if (first) first.focus();
            });
            cancel.addEventListener('click', collapse);
            var save = section.querySelector('button[type=submit]');
            if (save && save.parentElement) { save.classList.remove('block'); save.parentElement.appendChild(cancel); }
            form.addEventListener('submit', function () {
                // Jellyfin clears the fields once the password is saved; fold the form away then.
                setTimeout(function () { var n = form.querySelector('#txtNewPassword'); if (n && n.value === '' && section.style.display !== 'none') collapse(); }, 2500);
            });
        }

        // Email card.
        call('GET', 'Me').then(function (me) {
            if (!me.canChangeEmail || !pwCard.isConnected || document.getElementById('prEmailBlock')) return;
            var card = mk('div', 'prCard');
            card.id = 'prEmailBlock';
            var head = mk('div', 'prHead', '<div><div class="prTitle">Email address</div><div class="prValue' + (me.email ? '' : ' prNone') + '">' + (me.email ? esc(me.email) : 'No email address on file') + '</div></div>');
            var change = btn(me.email ? 'Change email' : 'Add email', '');
            head.appendChild(change);
            if (me.emailChoices && me.emailChoices.length > 1) {
                var pick = btn('Choose which email to use', '');
                pick.addEventListener('click', function () { showChoose(me); });
                head.appendChild(pick);
            }
            var msg = mk('div', 'prMsg');
            msg.style.display = 'none';
            if (me.pendingTo) {
                var wait = btn('Resend link', '');
                head.appendChild(wait);
                msg.className = 'prMsg';
                msg.textContent = 'Not confirmed yet: open the link we sent to ' + me.pendingTo + '.';
                msg.style.display = '';
                wait.addEventListener('click', function () {
                    wait.disabled = true; msg.className = 'prMsg'; msg.textContent = 'Sending…';
                    call('POST', 'Me/Email/Resend').then(function (r) { msg.className = 'prMsg prOk'; msg.textContent = 'Sent again to ' + r.sentTo + '. Check your inbox and spam folder.'; },
                        function (x) { msg.className = 'prMsg prErr'; msg.textContent = x.message; }).then(function () { wait.disabled = false; });
                });
            }
            var edit = mk('div', 'prEdit');
            edit.style.display = 'none';
            var f1 = field('New email address', 'email', 'email', 'email'), f2 = field('Confirm new email address', 'email', 'email-confirm', 'off');
            var row = mk('div', 'prBtns', '');
            var send = btn('Send confirmation email', 'button-submit'), cancel2 = btn('Cancel', 'button-cancel');
            row.appendChild(send); row.appendChild(cancel2);
            edit.appendChild(f1); edit.appendChild(f2); edit.appendChild(row);
            function say(t, kind) { msg.className = 'prMsg ' + (kind || ''); msg.textContent = t; msg.style.display = t ? '' : 'none'; }
            function reset() { edit.style.display = 'none'; change.style.display = ''; f1.querySelector('input').value = ''; f2.querySelector('input').value = ''; }
            change.addEventListener('click', function () { say(''); edit.style.display = ''; change.style.display = 'none'; f1.querySelector('input').focus(); });
            cancel2.addEventListener('click', function () { say(''); reset(); });
            send.addEventListener('click', function () {
                var a = f1.querySelector('input').value.trim(), b = f2.querySelector('input').value.trim();
                if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(a)) { say('Enter a valid email address, like name@example.com.', 'prErr'); return; }
                if (a.toLowerCase() !== b.toLowerCase()) { say('The two email addresses don’t match.', 'prErr'); return; }
                send.disabled = true; say('Sending…');
                call('POST', 'Me/Email/Change', { Email: a, Confirm: b }).then(function (r) {
                    reset();
                    say('We sent a confirmation link to ' + r.sentTo + '. Open it to finish. Your address stays the same until you do.' + (r.notified ? ' We also let ' + r.notified + ' know.' : ''), 'prOk');
                }, function (err) { say(err.message, 'prErr'); }).then(function () { send.disabled = false; });
            });
            card.appendChild(head); card.appendChild(msg); card.appendChild(edit);
            pwCard.parentNode.insertBefore(card, pwCard);
        }).catch(function () { /* the profile page still works without it */ });
    }

    // ---------- Dashboard → Users → a user → Profile: an email box under the name, saved with the page's own Save button ----------
    function dashboardUser() {
        var m = /^#!?\/?dashboard\/users\/([0-9a-f-]{32,36})\/profile/i.exec(location.hash)
            || /^#!?\/?dashboard\/users\/profile\?(?:.*&)?userId=([0-9a-f-]{32,36})/i.exec(location.hash);
        return m ? m[1] : null;
    }

    var SOURCES = { AccountRequests: 'their account request', Seerr: 'their Seerr account' };

    function enhanceUserPage() {
        var id = S.userPageEmail ? dashboardUser() : null;
        if (!id || !token()) return;
        var name = document.querySelector('form.editUserProfileForm #fldUserName');
        if (!name) return;
        var box = document.getElementById('prUserEmail');
        if (box && box.getAttribute('data-user') === id && name.parentNode.contains(box)) return;
        if (box) box.remove();
        box = mk('div', 'inputContainer', '<label class="inputLabel inputLabelUnfocused" for="prUserEmailInput">Email</label>' +
            '<input id="prUserEmailInput" class="emby-input" type="email" autocomplete="off" maxlength="254" disabled>' +
            '<div class="fieldDescription" role="status"></div>');
        box.id = 'prUserEmail';
        box.setAttribute('data-user', id);
        name.parentNode.insertBefore(box, name.nextSibling);
        var input = box.querySelector('input');
        call('GET', 'Users/' + id + '/Email').then(function (r) {
            input.value = r.email || '';
            input.disabled = false;
            box.prSaved = input.value;
            box.prSource = r.email ? SOURCES[r.source] : undefined;
            userEmailNote(box, !r.email && r.source === 'Seerr' ? 'Couldn’t reach Seerr to look for an address. One you enter here is used instead.' : box.prSource ? 'From ' + box.prSource + '. Type a different one to use that instead.' : 'Used for password reset emails.');
        }, function (x) { userEmailNote(box, 'Couldn’t load the email address: ' + x.message, true); });
    }

    function userEmailNote(box, text, bad) {
        var note = box.querySelector('.fieldDescription');
        note.textContent = text;
        note.style.color = bad ? '#ff7a7a' : '';
        if (bad) box.scrollIntoView({ block: 'center' });
    }

    // Runs before Jellyfin's own save. The address is saved first, then the page is saved as usual, so a problem with the
    // address keeps the page open with the reason shown.
    document.addEventListener('submit', function (e) {
        var form = e.target, box = document.getElementById('prUserEmail');
        if (!box || box.prSaved === undefined || !form.contains(box)) return;
        var input = box.querySelector('input'), value = input.value.trim();
        if (value === box.prSaved) return;
        e.preventDefault();
        e.stopImmediatePropagation();
        if (box.prSaving) return;
        if (value && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value)) { userEmailNote(box, 'Enter a valid email address, like name@example.com. Nothing was saved.', true); return; }
        if (!value && box.prSource) { userEmailNote(box, 'This address comes from ' + box.prSource + ', so it can’t be cleared here. Type a different one instead. Nothing was saved.', true); return; }
        box.prSaving = true;
        call('POST', 'Users/' + box.getAttribute('data-user') + '/Email', { Email: value }).then(function () {
            box.prSaved = value;
            box.prSource = undefined;
            userEmailNote(box, 'Used for password reset emails.');
            box.prSaving = false;
            if (form.isConnected) form.requestSubmit();
        }, function (x) { box.prSaving = false; userEmailNote(box, x.message + ' Nothing was saved.', true); });
    }, true);

    new MutationObserver(function () { if (onProfile()) enhanceProfile(); else enhanceUserPage(); }).observe(document.documentElement, { childList: true, subtree: true });
    window.addEventListener('hashchange', function () { setTimeout(enhanceProfile, 300); setTimeout(enhanceUserPage, 300); });
})();
