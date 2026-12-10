(function () {
    'use strict';
    var S = window.PasswordResetPage || {};
    function $(id) { return document.getElementById(id); }

    if (S.serverName) document.title = 'Forgot your ' + S.serverName + ' password?';
    $('Minutes').textContent = S.minutes || 60;
    if (!S.enabled) {
        $('Form').classList.add('ar-hidden');
        $('Intro').classList.add('ar-hidden');
        $('Off').classList.remove('ar-hidden');
    }

    // Prefill from ?u= so the sign-in page can pass along what was typed.
    var u = new URLSearchParams(location.search).get('u');
    if (u) $('Identifier').value = u;

    $('Form').addEventListener('submit', function (e) {
        e.preventDefault();
        var value = $('Identifier').value.trim();
        $('Error').textContent = '';
        if (!value) { $('Error').textContent = 'Enter your username or email address.'; $('Identifier').focus(); return; }
        var btn = $('SendBtn');
        btn.disabled = true;
        btn.textContent = 'Sending…';
        fetch('Request', { method: 'POST', headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' }, body: JSON.stringify({ Identifier: value }) })
            .then(function (r) {
                return r.json().catch(function () { return {}; }).then(function (j) {
                    if (!r.ok) throw new Error(j.error || 'Something went wrong. Please try again.');
                });
            })
            .then(function () {
                $('Ask').classList.add('ar-hidden');
                $('SignInLink').parentNode.classList.add('ar-hidden');
                $('Done').classList.remove('ar-hidden');
            })
            .catch(function (x) {
                $('Error').textContent = x.message;
                btn.disabled = false;
                btn.textContent = 'Email me a temporary password';
            });
    });
})();
