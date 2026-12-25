(function () {
    'use strict';
    var S = window.PasswordResetPage || {};
    function $(id) { return document.getElementById(id); }
    function show(id) { ['Ask', 'Expired', 'Done'].forEach(function (x) { $(x).classList.toggle('pr-hidden', x !== id); }); }

    // The token is after the # so it never reaches server logs. Take it off the address bar straight away.
    var token = decodeURIComponent((location.hash || '').replace(/^#/, ''));
    if (token) history.replaceState(null, '', location.pathname + location.search);
    if (S.serverName) $('Server').textContent = S.serverName;
    // The same page serves the link in the notice sent to the previous address, which cancels the change.
    var cancel = S.action === 'cancel';
    if (cancel) {
        document.title = $('Title').textContent = 'Cancel the email change';
        $('Intro').textContent = 'Press the button to keep this email address on your ' + (S.serverName || 'Jellyfin') + ' account. If it was already changed, this puts it back.';
        $('ConfirmBtn').textContent = 'Cancel the change';
        $('ExpiredText').textContent = 'It was already used, or it expired. If your address was changed without you, ask the server owner for help.';
        $('DoneTitle').textContent = 'Change cancelled';
        $('DoneText').textContent = 'Your account keeps using';
        $('CancelHint').classList.remove('pr-hidden');
    }
    if (!token) { show('Expired'); return; }

    $('ConfirmBtn').addEventListener('click', function () {
        var btn = $('ConfirmBtn');
        btn.disabled = true;
        $('Error').textContent = '';
        fetch(cancel ? 'CancelEmail/Complete' : 'ConfirmEmail/Complete', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ Token: token }) })
            .then(function (r) { return r.json().catch(function () { return {}; }).then(function (j) { return { ok: r.ok, j: j }; }); })
            .then(function (x) {
                if (x.ok) { $('NewEmail').textContent = x.j.email; show('Done'); }
                else if (x.j.expired) show('Expired');
                else { $('Error').textContent = x.j.error || 'Something went wrong. Try again.'; btn.disabled = false; }
            }, function () { $('Error').textContent = 'Couldn’t reach the server. Try again.'; btn.disabled = false; });
    });
})();
