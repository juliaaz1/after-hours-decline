// The General page: running in the background, how often to check, the safety limit, and where the files are.
(function (root) {
    'use strict';

    const D = root.AhdDom;
    const h = D.h;

    // The service's values when the settings leave them out.
    const DEFAULT_POLL_MINUTES = 5;
    const DEFAULT_HORIZON_DAYS = 60;
    const DEFAULT_CAP = 20;

    function render(ctx) {
        return h('div', null, [
            h('h1', { class: 'spaced', text: 'General' }),
            h('div', { class: 'grid' }, [
                background(ctx),
                checks(ctx),
                safety(ctx),
                files(ctx)
            ])
        ]);
    }

    function background(ctx) {
        const s = ctx.state;
        const bg = s.background;
        const children = [h('h2', { class: 'spaced', id: 'background-title', text: 'Run in the background' })];
        if (!bg) {
            children.push(h('p', { class: 'run-state', text: s.backgroundError || 'Checking…' }));
            return h('section', { class: 'card roomy span-all', 'aria-labelledby': 'background-title' }, children);
        }
        const labelId = D.newId('b');
        const reasonId = labelId + '-reason';
        const busy = s.backgroundBusy;
        if (!bg.available && bg.reason) {
            children.push(h('p', { class: 'notice', id: reasonId, text: bg.reason }));
        }
        const otherCopy = otherCopyText(bg);
        if (otherCopy) {
            children.push(h('p', { class: 'notice', text: otherCopy }));
        }
        children.push(h('div', { class: 'switch-line' }, [
            h('button', {
                type: 'button',
                role: 'switch',
                class: 'switch',
                key: 'background-switch',
                'aria-checked': String(!!bg.enabledHere),
                'aria-labelledby': labelId,
                'aria-describedby': bg.available || !bg.reason ? null : reasonId,
                disabled: !bg.available || busy,
                onclick: function () { ctx.actions.setBackground(!bg.enabledHere); }
            }, h('span', { class: 'switch-knob' })),
            h('span', { id: labelId, text: 'Run now and each time I sign in to this computer' })
        ]));
        children.push(h('div', { class: 'run-line' }, [
            h('span', { class: 'run-state', text: bg.running ? 'Running now.' : 'Not running now.' }),
            bg.running
                ? D.button({ text: 'Stop', kind: 'compact', key: 'background-run', disabled: !bg.startAvailable || busy, onclick: function () { ctx.actions.stop(); } })
                : D.button({ text: 'Start', kind: 'outline compact', key: 'background-run', disabled: !bg.startAvailable || busy, onclick: function () { ctx.actions.start(); } })
        ]));
        return h('section', { class: 'card roomy span-all', 'aria-labelledby': 'background-title' }, children);
    }

    // The note shown when the sign-in entry starts another copy of the program, or null.
    function otherCopyText(bg) {
        if (!bg.enabled || bg.enabledHere) {
            return null;
        }
        const where = bg.otherPath ? 'Run in the background is set for another copy at ' + bg.otherPath + '.'
            : 'Run in the background is set for another copy.';
        return where + ' Turning it on here sets it for this copy.';
    }

    // A whole-number box between its label and its unit, such as Check every 5 minutes.
    function numberLine(ctx, o) {
        const id = D.newId('n');
        const unitId = id + '-unit';
        const errorId = id + '-error';
        const value = ctx.state.doc[o.path];
        return h('div', { class: 'number-block' }, [
            h('div', { class: 'number-line' }, [
                h('label', { for: id, text: o.label }),
                h('input', {
                    id: id,
                    type: 'text',
                    class: 'input number',
                    key: o.path,
                    'data-path': o.path,
                    inputmode: 'numeric',
                    autocomplete: 'off',
                    spellcheck: 'false',
                    value: String(value == null ? o.fallback : value),
                    'aria-describedby': unitId + (o.hintId ? ' ' + o.hintId : '') + ' ' + errorId,
                    oninput: function (e) {
                        ctx.number(o.path, e.target.value, function (d, v) { d[o.path] = v; });
                    }
                }),
                h('span', { id: unitId, text: o.unit })
            ]),
            D.errorSlot(o.path, errorId)
        ]);
    }

    function checks(ctx) {
        return h('section', { class: 'card roomy', 'aria-labelledby': 'checks-title' }, [
            h('h2', { class: 'spaced', id: 'checks-title', text: 'Checks' }),
            numberLine(ctx, { label: 'Check every', path: 'pollMinutes', unit: 'minutes', fallback: DEFAULT_POLL_MINUTES }),
            numberLine(ctx, { label: 'Look ahead', path: 'horizonDays', unit: 'days', fallback: DEFAULT_HORIZON_DAYS })
        ]);
    }

    function safety(ctx) {
        const s = ctx.state;
        const hintId = D.newId('h');
        const boxId = D.newId('c');
        return h('section', { class: 'card roomy', 'aria-labelledby': 'safety-title' }, [
            h('h2', { class: 'spaced', id: 'safety-title', text: 'Safety' }),
            numberLine(ctx, { label: 'Answer at most', path: 'maxResponsesPerRun', unit: 'invites in one check', fallback: DEFAULT_CAP, hintId: hintId }),
            h('p', { class: 'safety-hint', id: hintId, text: 'If a check would answer more, it answers none and tells you.' }),
            h('label', { class: 'check', for: boxId }, [
                h('input', {
                    id: boxId,
                    type: 'checkbox',
                    key: 'handle-existing',
                    checked: !!s.doc.handleExistingInvites,
                    onchange: function (e) {
                        const on = e.target.checked;
                        ctx.edit(function (d) { d.handleExistingInvites = on; });
                    }
                }),
                h('span', { text: 'Also answer invites that arrived before the first start' })
            ]),
            D.errorSlot('handleExistingInvites')
        ]);
    }

    function files(ctx) {
        const paths = ctx.state.paths || {};
        return h('section', { class: 'card roomy span-all', 'aria-labelledby': 'files-title' }, [
            h('h2', { class: 'files-title', id: 'files-title', text: 'Files' }),
            h('dl', { class: 'files' }, [
                h('dt', { text: 'Settings file' }),
                h('dd', { class: 'path', text: paths.settingsFile || '' }),
                h('dt', { text: 'Data folder (sign-in, status, log)' }),
                h('dd', { class: 'path', text: paths.dataFolder || '' })
            ])
        ]);
    }

    root.AhdViews = root.AhdViews || {};
    root.AhdViews.general = render;
})(window);
