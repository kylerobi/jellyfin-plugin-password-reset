(function () {
    'use strict';
    var S = window.PasswordResetPage || {};
    var R = S.rules || { minLength: 8 };
    function $(id) { return document.getElementById(id); }
    function show(id) { ['Checking', 'Expired', 'Form', 'Done'].forEach(function (x) { $(x).classList.toggle('pr-hidden', x !== id); }); }

    // The token is after the # so it never reaches server logs. Take it off the address bar straight away.
    var token = decodeURIComponent((location.hash || '').replace(/^#/, ''));
    if (token) history.replaceState(null, '', location.pathname + location.search);
    if (S.serverName) { $('Server').textContent = S.serverName; document.title = 'Choose a new ' + S.serverName + ' password'; }
    Array.prototype.forEach.call(document.querySelectorAll('.Minutes'), function (el) { el.textContent = S.minutes || 30; });

    var username = '';
    var rules = [['len', 'At least ' + R.minLength + ' characters']];
    if (R.requireUppercase) rules.push(['upper', 'A capital letter']);
    if (R.requireLowercase) rules.push(['lower', 'A lowercase letter']);
    if (R.requireNumber) rules.push(['number', 'A number']);
    if (R.requireSymbol) rules.push(['symbol', 'A symbol, such as ! or #']);
    if (R.disallowUsername) rules.push(['user', 'Doesn’t include your username']);

    function passes(key, pw) {
        switch (key) {
            case 'len': return pw.length >= R.minLength;
            case 'upper': return /\p{Lu}/u.test(pw);
            case 'lower': return /\p{Ll}/u.test(pw);
            case 'number': return /\p{Nd}/u.test(pw);
            case 'symbol': return /[^\p{L}\p{Nd}]/u.test(pw);
            case 'user': return username.length < 3 || pw.toLowerCase().indexOf(username.toLowerCase()) < 0;
        }
        return true;
    }

    $('Rules').innerHTML = rules.map(function (x) { return '<li data-rule="' + x[0] + '"></li>'; }).join('');
    Array.prototype.forEach.call($('Rules').children, function (li, i) { li.textContent = rules[i][1]; });
    function update() {
        Array.prototype.forEach.call($('Rules').children, function (li) { li.classList.toggle('ok', passes(li.getAttribute('data-rule'), $('Password').value)); });
    }
    $('Password').addEventListener('input', update);

    function post(path, body) {
        return fetch(path, { method: 'POST', headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' }, body: JSON.stringify(body) })
            .then(function (r) { return r.json().catch(function () { return {}; }).then(function (j) { j.httpOk = r.ok; return j; }); });
    }

    if (!token) { show('Expired'); return; }
    post('Reset/Check', { Token: token }).then(function (j) {
        if (!j.httpOk && j.error) { show('Expired'); $('Expired').querySelector('.pr-sub').textContent = j.error; return; }
        if (!j.valid) { show('Expired'); return; }
        username = j.username || '';
        $('Who').textContent = username;
        $('Username').value = username;
        update();
        show('Form');
        $('Password').focus();
    }, function () { show('Expired'); });

    $('Form').addEventListener('submit', function (e) {
        e.preventDefault();
        var pw = $('Password').value, confirm = $('Confirm').value, err = $('Error');
        err.textContent = '';
        var failing = rules.filter(function (x) { return !passes(x[0], pw); });
        if (failing.length) { err.textContent = 'Your new password needs: ' + failing.map(function (x) { return x[1].toLowerCase(); }).join(', ') + '.'; $('Password').focus(); return; }
        if (pw !== confirm) { err.textContent = 'The two passwords don’t match.'; $('Confirm').focus(); return; }
        var btn = $('SaveBtn');
        btn.disabled = true;
        btn.textContent = 'Saving…';
        post('Reset/Complete', { Token: token, Password: pw, Confirm: confirm }).then(function (j) {
            if (j.httpOk) {
                show('Done');
                $('Foot').classList.add('pr-hidden');
                if (S.signsOut) $('SignedOut').classList.remove('pr-hidden');
                return;
            }
            if (j.expired) { show('Expired'); return; }
            err.textContent = j.error || 'Something went wrong. Please try again.';
            btn.disabled = false;
            btn.textContent = 'Save new password';
        }, function () {
            err.textContent = 'Couldn’t reach the server. Please try again.';
            btn.disabled = false;
            btn.textContent = 'Save new password';
        });
    });
})();
