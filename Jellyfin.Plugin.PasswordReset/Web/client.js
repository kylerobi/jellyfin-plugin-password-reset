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
        if (S.enabled && /^#!?\/?forgotpassword/i.test(location.hash)) location.replace(forgotUrl());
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
            '#prOverlay{position:fixed;inset:0;z-index:2147483000;background:rgba(0,0,0,.82);display:flex;align-items:flex-start;justify-content:center;overflow:auto;padding:8vh 16px 40px;box-sizing:border-box;font:16px/1.5 "Noto Sans",system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;color:#eee}' +
            '#prOverlay *{box-sizing:border-box}' +
            '#prOverlay .pr-card{width:100%;max-width:440px;background:#1c1c1e;border:1px solid #333;border-radius:12px;padding:26px 26px 22px;box-shadow:0 10px 40px rgba(0,0,0,.5)}' +
            '#prOverlay h2{margin:0 0 .3em;font-size:1.45em;font-weight:500}' +
            '#prOverlay p.pr-sub{color:#a0a0a0;margin:0 0 1.2em}' +
            '#prOverlay label{display:block;margin:0 0 1em}' +
            '#prOverlay label>span{display:block;font-size:.9em;color:#a0a0a0;margin-bottom:.3em}' +
            '#prOverlay input{width:100%;padding:.7em .8em;font:inherit;color:#eee;background:#2a2a2c;border:1px solid #444;border-radius:6px;outline:none}' +
            '#prOverlay input:focus{border-color:#00a4dc;box-shadow:0 0 0 2px rgba(0,164,220,.25)}' +
            '#prOverlay ul.pr-rules{list-style:none;margin:-.3em 0 1em;padding:0;font-size:.88em}' +
            '#prOverlay ul.pr-rules li{color:#a0a0a0;margin:.15em 0}' +
            '#prOverlay ul.pr-rules li:before{content:"\\25CB";display:inline-block;width:1.4em}' +
            '#prOverlay ul.pr-rules li.ok{color:#52b54b}' +
            '#prOverlay ul.pr-rules li.ok:before{content:"\\2713"}' +
            '#prOverlay .pr-error{color:#ff6b6b;min-height:1.4em;margin:.2em 0 .8em;font-size:.95em}' +
            '#prOverlay button{width:100%;padding:.75em 1.3em;font:inherit;font-weight:500;border-radius:6px;border:0;cursor:pointer;background:#00a4dc;color:#fff}' +
            '#prOverlay button:disabled{opacity:.6;cursor:default}' +
            '#prOverlay .pr-foot{text-align:center;margin-top:1.1em;font-size:.88em}' +
            '#prOverlay .pr-foot a{color:#a0a0a0;cursor:pointer;text-decoration:underline}' +
            '#prOverlay .pr-hidden{position:absolute;left:-10000px;width:1px;height:1px;overflow:hidden}';
        document.head.appendChild(st);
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
            '<h2>Add your email address</h2>' +
            '<p class="pr-sub">' + (note ? esc(note) + ' ' : '') + esc(me.serverName || 'Jellyfin') + ' uses it to send you a reset link if you ever forget your password. It isn’t shared or used for anything else.</p>' +
            '<form id="prEmailForm" autocomplete="on" novalidate>' +
            '<label><span>Email</span><input type="email" id="prEmail" name="email" autocomplete="email" inputmode="email" maxlength="254" required></label>' +
            '<label><span>Confirm email</span><input type="email" id="prEmail2" name="email-confirm" autocomplete="off" inputmode="email" maxlength="254" required></label>' +
            '<div class="pr-error" id="prErr" role="alert"></div>' +
            '<button type="submit" id="prSave">Save email</button>' +
            '</form>' + signOutLink());
        wireSignOut(el);
        var a = el.querySelector('#prEmail'), b = el.querySelector('#prEmail2'), err = el.querySelector('#prErr');
        el.querySelector('#prEmailForm').addEventListener('submit', function (e) {
            e.preventDefault();
            err.textContent = '';
            var v = a.value.trim();
            if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(v)) { err.textContent = 'Enter a valid email address, like name@example.com.'; a.focus(); return; }
            if (v.toLowerCase() !== b.value.trim().toLowerCase()) { err.textContent = 'The two email addresses don’t match.'; b.focus(); return; }
            var btn = el.querySelector('#prSave');
            btn.disabled = true;
            call('POST', 'Me/Email', { Email: v, Confirm: b.value.trim() }).then(function () {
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
})();
