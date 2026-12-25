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
            ':root{--pr-box:#000000bf;--pr-blur:16px;--pr-round:2rem;--pr-field-round:8px;--pr-field:#333;--pr-field-focus:var(--pr-accent);--pr-label:var(--pr-accent);--pr-text:#dbdbdb;--pr-heading:#fff;--pr-muted:#a8a8a8;--pr-accent:#096b48;--pr-accent-hover:#0b8259;--pr-button-text:#fff;--pr-shine:#fff3;--pr-error:#ff7a7a;--pr-ok:#5dd000;--pr-font:"Noto Sans",system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;--pr-backdrop:rgba(0,0,0,.55)}' +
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

    // ---------- profile page: email address, and the password fields behind a button ----------
    function onProfile() { return /^#!?\/?userprofile/i.test(location.hash); }

    function ownProfile() {
        var m = /[?&]userId=([0-9a-f-]+)/i.exec(location.hash);
        if (!m) return true;
        try { return window.ApiClient.getCurrentUserId().replace(/-/g, '').toLowerCase() === m[1].replace(/-/g, '').toLowerCase(); } catch (e) { return false; }
    }

    function mk(tag, cls, html) { var e = document.createElement(tag); if (cls) e.className = cls; if (html != null) e.innerHTML = html; return e; }
    function btn(label, cls) { var b = mk('button', 'emby-button raised block ' + (cls || ''), '<span>' + esc(label) + '</span>'); b.type = 'button'; b.style.margin = '0 0 .6em'; return b; }
    function field(label, type, name, auto) {
        var c = mk('div', 'inputContainer', '<label class="inputLabel inputLabelUnfocused">' + esc(label) + '</label><input class="emby-input" type="' + type + '" name="' + name + '" autocomplete="' + auto + '" maxlength="254">');
        return c;
    }

    function enhanceProfile() {
        if (!onProfile() || !ownProfile() || !token()) return;
        var form = document.querySelector('form.updatePasswordForm');
        if (!form || form.getAttribute('data-pr') === '1') return;
        form.setAttribute('data-pr', '1');

        // Password: one button, the three fields appear when it's pressed.
        var section = form.querySelector('.detailSection');
        if (section) {
            var toggle = btn('Change password', 'prChangePw');
            var cancel = btn('Cancel', 'button-cancel');
            function collapse() {
                section.style.display = 'none';
                toggle.style.display = '';
                Array.prototype.forEach.call(form.querySelectorAll('input'), function (i) { i.value = ''; });
            }
            section.style.display = 'none';
            toggle.addEventListener('click', function () {
                section.style.display = '';
                toggle.style.display = 'none';
                var first = form.querySelector('input'); if (first) first.focus();
            });
            cancel.addEventListener('click', collapse);
            var actions = section.querySelector('button[type=submit]');
            if (actions && actions.parentElement) actions.parentElement.appendChild(cancel);
            form.insertBefore(toggle, form.firstChild);
            form.addEventListener('submit', function () {
                // Jellyfin clears the fields once the password is saved; fold the form away then.
                setTimeout(function () { var n = form.querySelector('#txtNewPassword'); if (n && n.value === '' && section.style.display !== 'none') collapse(); }, 2500);
            });
        }

        // Email address.
        call('GET', 'Me').then(function (me) {
            if (!me.canChangeEmail || !form.isConnected || document.getElementById('prEmailBlock')) return;
            var box = mk('div', 'verticalSection');
            box.id = 'prEmailBlock';
            box.style.margin = '0 auto 2em';
            var view = mk('div');
            var msg = mk('div', 'fieldDescription');
            msg.style.margin = '.6em 0';
            var edit = mk('div');
            edit.style.display = 'none';
            var f1 = field('New email address', 'email', 'email', 'email'), f2 = field('Confirm new email address', 'email', 'email-confirm', 'off');
            var send = btn('Send confirmation email', 'button-submit'), cancel = btn('Cancel', 'button-cancel');
            edit.appendChild(f1); edit.appendChild(f2); edit.appendChild(send); edit.appendChild(cancel);
            var change = btn(me.email ? 'Change email address' : 'Add email address', '');
            function label() {
                view.innerHTML = '<h2 class="sectionTitle" style="margin-bottom:.4em">Email address</h2><div>' + (me.email ? esc(me.email) : '<span class="fieldDescription">No email address on file.</span>') + '</div>';
                view.appendChild(msg); view.appendChild(change);
            }
            label();
            change.addEventListener('click', function () { msg.textContent = ''; edit.style.display = ''; change.style.display = 'none'; f1.querySelector('input').focus(); });
            cancel.addEventListener('click', function () { edit.style.display = 'none'; change.style.display = ''; f1.querySelector('input').value = ''; f2.querySelector('input').value = ''; });
            send.addEventListener('click', function () {
                var a = f1.querySelector('input').value.trim(), b = f2.querySelector('input').value.trim();
                if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(a)) { msg.style.color = '#ff7a7a'; msg.textContent = 'Enter a valid email address, like name@example.com.'; return; }
                if (a.toLowerCase() !== b.toLowerCase()) { msg.style.color = '#ff7a7a'; msg.textContent = 'The two email addresses don’t match.'; return; }
                send.disabled = true; msg.style.color = ''; msg.textContent = 'Sending…';
                call('POST', 'Me/Email/Change', { Email: a, Confirm: b }).then(function (r) {
                    edit.style.display = 'none'; change.style.display = '';
                    f1.querySelector('input').value = ''; f2.querySelector('input').value = '';
                    msg.style.color = '#5dd000';
                    msg.textContent = 'We sent a confirmation link to ' + r.sentTo + '. Open it to finish. Your address stays the same until you do.';
                }, function (err) { msg.style.color = '#ff7a7a'; msg.textContent = err.message; }).then(function () { send.disabled = false; });
            });
            box.appendChild(view); box.appendChild(edit);
            form.parentNode.insertBefore(box, form);
            if (form.offsetWidth) { box.style.width = form.offsetWidth + 'px'; box.style.maxWidth = '100%'; }
        }).catch(function () { /* the profile page still works without it */ });
    }

    new MutationObserver(function () { if (onProfile()) enhanceProfile(); }).observe(document.documentElement, { childList: true, subtree: true });
    window.addEventListener('hashchange', function () { setTimeout(enhanceProfile, 300); });
})();
