// Loads the settings, draws the pages, and saves, checks and signs in through the program.
(function (root) {
    'use strict';

    const D = root.AhdDom;
    const B = root.AhdBridge;
    const h = D.h;
    const doc = root.document;

    const VALIDATE_DELAY_MS = 400;
    const STATUS_EVERY_MS = 30000;
    const MAX_WHOLE_NUMBER = 1000000;
    const SAVED_TEXT = 'All changes saved. The service uses them at its next check.';
    const UNSAVED_TEXT = 'You have changes that are not saved.';
    const NEW_FILE_TEXT = 'These settings aren’t saved yet. Save changes to create the settings file.';
    const FIX_TEXT = 'Some settings need a fix. They’re marked in red.';
    const SAVED_NEEDS_FIX_TEXT = 'Saved. After-hours decline can’t use these settings until the ones marked in red are fixed.';
    const FIRST_RUN_TEXT = 'Add the Microsoft app ID under Account, Connection, then save.';
    const WHOLE_NUMBER = 'Enter a whole number.';
    const BACKUP_EXTENSION = '.bak';
    const APP_ID_PATH = 'connection.microsoftClientId';

    const SECTIONS = [
        { id: 'answers', label: 'Answers' },
        { id: 'never', label: 'Never answer' },
        { id: 'preview', label: 'Preview' },
        { id: 'account', label: 'Account' },
        { id: 'general', label: 'General' }
    ];

    const DAY_NAMES = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

    const state = {
        section: 'answers',
        doc: null,
        loadErrors: null,
        savedText: null,
        lastWrite: '0',
        exists: true,
        hasOwnComments: false,
        commentsAccepted: false,
        paths: null,
        errors: [],
        localErrors: {},
        notice: null,
        saving: false,
        status: null,
        account: null,
        accountError: null,
        background: null,
        backgroundError: null,
        backgroundBusy: false,
        signingIn: false,
        preview: null,
        previewBusy: false,
        previewError: null
    };

    let liveUpdaters = [];
    let validateTimer = null;
    let validateSeq = 0;
    let reportedDirty = false;
    let pendingRender = false;
    let dirtyReports = Promise.resolve();

    // Words for times, days and zones, written the way this computer shows them.
    const fmt = {
        // HH:mm as this computer writes a time, such as 9:00 AM or 09:00.
        clock: function (text) {
            const m = /^(\d{2}):(\d{2})$/.exec(String(text == null ? '' : text));
            if (!m) {
                return text;
            }
            return new Date(2000, 0, 1, Number(m[1]), Number(m[2])).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
        },
        // Minutes after midnight as an hour, such as 7 AM.
        hour: function (minutes) {
            return new Date(2000, 0, 1, Math.floor(minutes / 60), minutes % 60).toLocaleTimeString([], { hour: 'numeric' });
        },
        // Minutes after midnight as a time, such as 4:30 PM.
        minutes: function (minutes) {
            return new Date(2000, 0, 1, Math.floor(minutes / 60), minutes % 60).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
        },
        // The local time of a UTC time, with the day when it isn't today.
        at: function (utc) {
            const date = new Date(utc);
            if (isNaN(date.getTime())) {
                return '';
            }
            const time = date.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
            return date.toDateString() === new Date().toDateString()
                ? time
                : date.toLocaleDateString([], { weekday: 'short', month: 'short', day: 'numeric' }) + ', ' + time;
        },
        // Minutes after midnight of HH:mm text, or NaN.
        parseMinutes: function (text) {
            const m = /^(\d{2}):(\d{2})$/.exec(String(text == null ? '' : text));
            return m ? Number(m[1]) * 60 + Number(m[2]) : NaN;
        },
        // The zone's name, such as Pacific Time, or its ID when this computer has no name for it.
        zone: function (id) {
            try {
                const part = new Intl.DateTimeFormat('en-US', { timeZone: id, timeZoneName: 'longGeneric' })
                    .formatToParts(new Date())
                    .find(function (p) { return p.type === 'timeZoneName'; });
                return part ? part.value : id;
            } catch (e) {
                return id;
            }
        },
        // Days such as Monday to Friday, or Monday, Wednesday and Friday.
        days: function (days) {
            const picked = DAY_NAMES.filter(function (d) {
                return (days || []).some(function (x) { return String(x).toLowerCase() === d.toLowerCase(); });
            });
            if (picked.length === DAY_NAMES.length) {
                return 'Every day';
            }
            const parts = [];
            let i = 0;
            while (i < DAY_NAMES.length) {
                if (picked.indexOf(DAY_NAMES[i]) < 0) {
                    i++;
                    continue;
                }
                let j = i;
                while (j + 1 < DAY_NAMES.length && picked.indexOf(DAY_NAMES[j + 1]) >= 0) {
                    j++;
                }
                if (j - i >= 2) {
                    parts.push(DAY_NAMES[i] + ' to ' + DAY_NAMES[j]);
                } else {
                    for (let k = i; k <= j; k++) {
                        parts.push(DAY_NAMES[k]);
                    }
                }
                i = j + 1;
            }
            return parts.length <= 1 ? (parts[0] || '') : parts.slice(0, -1).join(', ') + ' and ' + parts[parts.length - 1];
        }
    };

    const ctx = {
        state: state,
        fmt: fmt,
        maxMessage: 1000,
        live: function (fn) {
            liveUpdaters.push(fn);
            fn();
        },
        edit: edit,
        number: number,
        hours: function () {
            return (state.status && state.status.hours) || (state.preview && state.preview.hours) || null;
        },
        actions: {}
    };

    // Changes the settings. options: { render, focus, clearErrors }.
    function edit(mutate, options) {
        const o = options || {};
        mutate(state.doc);
        state.notice = null;
        if (o.clearErrors) {
            state.errors = state.errors.filter(function (e) { return !errorIsUnder(e.path, o.clearErrors); });
            Object.keys(state.localErrors).forEach(function (p) {
                if (errorIsUnder(p, o.clearErrors)) {
                    delete state.localErrors[p];
                }
            });
        }
        if (o.render) {
            render(o.focus);
        } else {
            refreshLive();
            applyErrors();
        }
        scheduleValidate();
        updateSaveBar();
    }

    // Reads a whole number typed in a box at path and sets it, or marks the box when it isn't one.
    function number(path, text, setter) {
        const value = parseWholeNumber(text);
        if (typeof value === 'number' && isNaN(value)) {
            state.localErrors[path] = WHOLE_NUMBER;
            state.errors = state.errors.filter(function (e) { return e.path !== path; });
            state.notice = null;
            applyErrors();
            updateSaveBar();
            return;
        }
        delete state.localErrors[path];
        edit(function (d) { setter(d, value); });
    }

    function setNotice(text) {
        state.notice = text;
        updateSaveBar();
    }

    // Reads a whole number typed in a box. Blank gives null; anything else that isn't a whole number gives NaN.
    function parseWholeNumber(text) {
        const trimmed = String(text == null ? '' : text).trim();
        if (trimmed === '') {
            return null;
        }
        if (!/^-?\d+$/.test(trimmed)) {
            return NaN;
        }
        const value = parseInt(trimmed, 10);
        return Math.abs(value) > MAX_WHOLE_NUMBER ? NaN : value;
    }

    // The settings as the service reads them: page-only keys, blank text and empty sections are left out.
    function buildDocument(value) {
        return clean(value || {});
    }

    // JSON text of value with object keys in sorted order, so equal settings give equal text.
    function canonical(value) {
        return JSON.stringify(sortKeys(value));
    }

    function sortKeys(value) {
        if (Array.isArray(value)) {
            return value.map(sortKeys);
        }
        if (value && typeof value === 'object') {
            const sorted = {};
            Object.keys(value).sort().forEach(function (key) { sorted[key] = sortKeys(value[key]); });
            return sorted;
        }
        return value;
    }

    function clean(value) {
        if (Array.isArray(value)) {
            return value.map(clean).filter(function (c) { return c !== undefined; });
        }
        if (value && typeof value === 'object') {
            const result = {};
            Object.keys(value).forEach(function (key) {
                if (key.charAt(0) === '_') {
                    return;
                }
                const c = clean(value[key]);
                if (c === undefined) {
                    return;
                }
                if (!Array.isArray(c) && typeof c === 'object' && Object.keys(c).length === 0) {
                    return;
                }
                result[key] = c;
            });
            return result;
        }
        if (typeof value === 'string') {
            return value.trim() === '' ? undefined : value;
        }
        if (typeof value === 'number') {
            return isFinite(value) ? value : undefined;
        }
        return value == null ? undefined : value;
    }

    function sectionOf(path) {
        const head = String(path || '').split(/[.[]/)[0];
        if (head === '') {
            return '';
        }
        if (head === 'action' || head === 'partlyOutside' || head === 'message' || head === 'unavailable') {
            return 'answers';
        }
        if (head === 'allow') {
            return 'never';
        }
        if (head === 'connection') {
            return 'account';
        }
        return 'general';
    }

    const FRIENDLY = [
        [/ is -?\d+ but must be between (-?\d+) and (-?\d+)\.$/, function (m) { return 'Use a number from ' + m[1] + ' to ' + m[2] + '.'; }],
        [/^message is (\d+) characters but must be at most (\d+)\.$/, function (m) { return 'Use at most ' + m[2] + ' characters. This message has ' + m[1] + '.'; }],
        [/^allow\.domains entry '(.*)' must be a domain without/, function (m) { return m[1] + ' is an email address. Add it under People, or enter only the part after the @.'; }],
        [/\.days has no days\.$/, function () { return 'Pick at least one day.'; }],
        [/\.end must be later than start\.$/, function () { return 'Pick an end time after the start.'; }],
        [/\.(start|end) is missing\.$/, function () { return 'Pick a time.'; }],
        [/\.(start|end) '.*' is not a time like 09:00\.$/, function () { return 'Enter a time like 09:00.'; }],
        [/ has an empty entry\.$/, function () { return 'Remove the empty entry.'; }],
        [/ '.*' is not one of: /, function () { return 'Pick one of the choices.'; }],
        [/ has no value\.$/, function () { return 'Fill this in.'; }]
    ];

    // The words shown next to a field for a settings error. Errors with no plain version are shown as they are.
    function friendlyError(message) {
        const text = String(message || '');
        for (let i = 0; i < FRIENDLY.length; i++) {
            const m = FRIENDLY[i][0].exec(text);
            if (m) {
                return FRIENDLY[i][1](m);
            }
        }
        return text;
    }

    // True when an error at errorPath belongs to the field at path or to something inside it.
    function errorIsUnder(errorPath, path) {
        if (errorPath === path) {
            return true;
        }
        return errorPath.indexOf(path) === 0 && (errorPath.charAt(path.length) === '.' || errorPath.charAt(path.length) === '[');
    }

    // True when the settings differ from the file as opened or last saved.
    function hasEdits() {
        return !!state.doc && (canonical(buildDocument(state.doc)) !== state.savedText
            || Object.keys(state.localErrors).length > 0);
    }

    // True when Save would write something: there are edits, or there is no settings file yet.
    function isDirty() {
        return !state.exists || hasEdits();
    }

    // Tells the program whether closing the window should ask first. Reports are sent one after another, in order.
    function reportDirty(always) {
        const dirty = hasEdits();
        if (always || dirty !== reportedDirty) {
            reportedDirty = dirty;
            dirtyReports = dirtyReports.then(function () { return B.request('dirty', { dirty: dirty }); });
        }
    }

    function allErrors() {
        return state.errors.concat(Object.keys(state.localErrors).map(function (p) { return { path: p, message: state.localErrors[p] }; }));
    }

    // Drawing.

    function render(focus) {
        pendingRender = false;
        D.keepFocus(function () {
            liveUpdaters = [];
            renderNav();
            renderMain();
            applyErrors();
            updateSaveBar();
            renderStatus();
        }, focus);
    }

    function typingInContent() {
        const active = doc.activeElement;
        return !!active && doc.getElementById('content').contains(active)
            && (active.tagName === 'INPUT' || active.tagName === 'SELECT' || active.tagName === 'TEXTAREA');
    }

    // Redraws for news from the program. Waits while a box in the content has focus, and redraws once focus leaves it.
    function backgroundRender() {
        if (typingInContent()) {
            pendingRender = true;
            return;
        }
        render();
    }

    function refreshLive() {
        liveUpdaters.forEach(function (fn) { fn(); });
    }

    function renderNav() {
        const nav = doc.getElementById('nav-sections');
        nav.textContent = '';
        const disabled = !state.doc;
        SECTIONS.forEach(function (section) {
            const current = state.section === section.id;
            nav.appendChild(h('button', {
                type: 'button',
                class: current ? 'nav-item current' : 'nav-item',
                key: 'nav-' + section.id,
                'aria-current': current ? 'page' : null,
                disabled: disabled,
                onclick: function () { pickSection(section.id); }
            }, [
                h('span', { text: section.label }),
                h('span', { class: 'nav-problem', 'data-section-problem': section.id, hidden: true }, [
                    h('span', { 'aria-hidden': 'true', class: 'nav-dot' }),
                    h('span', { class: 'visually-hidden', text: ' (needs a fix)' })
                ])
            ]));
        });
        renderAccountCard();
    }

    // The sign-in line in the side navigation's card.
    function renderAccountCard() {
        const status = doc.getElementById('account-status');
        const view = accountCardView();
        status.className = 'account-status' + (view.tone ? ' ' + view.tone : '');
        status.textContent = view.text;
        const a = state.account;
        doc.querySelector('.account-name').textContent = a && a.personal ? 'Outlook account' : 'Work account';
    }

    function accountCardView() {
        if (state.accountError) {
            return { tone: 'bad', text: 'The saved sign-in can’t be read.' };
        }
        const a = state.account;
        if (!a) {
            return { tone: null, text: '' };
        }
        switch (a.signIn) {
            case 'missing':
                return { tone: null, text: 'Not signed in' };
            case 'expired':
                return { tone: 'bad', text: 'Sign-in expired' };
            case 'mismatch':
                return { tone: 'bad', text: 'Made for another app ID or tenant' };
            default:
                return a.signedIn ? { tone: 'ok', text: 'Signed in to Outlook' } : { tone: null, text: 'Not signed in' };
        }
    }

    function pickSection(id, focus) {
        state.section = id;
        render(focus || 'nav-' + id);
        if (!focus) {
            doc.getElementById('content').scrollTop = 0;
        }
    }

    function renderMain() {
        const content = doc.getElementById('content-inner');
        content.textContent = '';
        doc.getElementById('save-bar').hidden = !state.doc;
        if (!state.doc) {
            content.appendChild(state.loadErrors ? loadFailure() : h('p', { class: 'lead', text: 'Opening your settings…' }));
            return;
        }
        D.append(content, [
            firstRunNotice(),
            banner(),
            h('div', { class: 'unplaced', id: 'unplaced-errors', hidden: true }),
            root.AhdViews[state.section](ctx)
        ]);
    }

    function settingsPath() {
        return (state.paths && state.paths.settingsFile) || 'settings.yaml';
    }

    // Where the settings file is copied before it is replaced.
    function backupPath() {
        return settingsPath() + BACKUP_EXTENSION;
    }

    function banner() {
        if (state.exists) {
            return null;
        }
        return h('p', { class: 'notice' }, 'There’s no settings file yet, so these are the starting values. Save changes to create '
            + settingsPath() + '.');
    }

    // Shown on the other pages while the Microsoft app ID is missing.
    function firstRunNotice() {
        if (state.section === 'account' || !state.errors.some(function (e) { return e.path === APP_ID_PATH; })) {
            return null;
        }
        return h('div', { class: 'notice' }, [
            h('p', { class: 'notice-text', text: FIRST_RUN_TEXT }),
            D.button({ text: 'Go to Connection', kind: 'outline compact notice-action', key: 'first-run-go', onclick: goToConnection })
        ]);
    }

    function goToConnection() {
        pickSection('account', 'conn-ms-id');
        const target = doc.querySelector('[data-key="conn-ms-id"]');
        if (target) {
            target.scrollIntoView({ block: 'center' });
        }
    }

    // Shown when the settings file can't be read. The loader's messages name the setting and line.
    function loadFailure() {
        return h('div', null, [
            h('h1', { class: 'spaced', text: 'Your settings file has problems' }),
            h('p', { class: 'lead', text: 'After-hours decline couldn’t read ' + settingsPath() + ':' }),
            h('ul', { class: 'problem-list' }, state.loadErrors.map(function (e) { return h('li', { text: e.message }); })),
            h('p', { class: 'lead', text: 'Fix the file in a text editor and choose Try again, or start from the defaults. Starting from the defaults keeps your current file as ' + backupPath() + '.' }),
            h('div', { class: 'button-line' }, [
                D.button({ text: 'Start from the defaults', kind: 'primary', key: 'start-defaults', onclick: startFromDefaults }),
                D.button({ text: 'Try again', key: 'try-again', onclick: reload })
            ])
        ]);
    }

    // Shows each error next to its field, marks pages that hold errors, and lists the rest at the top.
    function applyErrors() {
        if (!state.doc) {
            return;
        }
        const errors = allErrors();
        const placed = new Set();
        doc.querySelectorAll('[data-error-for]').forEach(function (slot) {
            const paths = slot.getAttribute('data-error-for').split(' ').filter(Boolean);
            const mine = errors.filter(function (e) { return paths.indexOf(e.path) >= 0; });
            mine.forEach(function (e) { placed.add(e); });
            const text = mine.map(function (e) { return friendlyError(e.message); }).join(' ');
            if (slot.textContent !== text) {
                slot.textContent = text;
            }
            slot.hidden = mine.length === 0;
        });
        doc.querySelectorAll('[data-path]').forEach(function (input) {
            const path = input.getAttribute('data-path');
            const bad = errors.some(function (e) { return e.path === path; });
            input.setAttribute('aria-invalid', bad ? 'true' : 'false');
        });
        doc.querySelectorAll('[data-section-problem]').forEach(function (marker) {
            const section = marker.getAttribute('data-section-problem');
            marker.hidden = !errors.some(function (e) { return sectionOf(e.path) === section; });
        });
        const unplaced = doc.getElementById('unplaced-errors');
        if (unplaced) {
            const rest = errors.filter(function (e) {
                return !placed.has(e) && (e.path === '' || sectionOf(e.path) === state.section);
            });
            unplaced.textContent = '';
            rest.forEach(function (e) { unplaced.appendChild(h('p', { text: friendlyError(e.message) })); });
            unplaced.hidden = rest.length === 0;
        }
    }

    // The latest notice, or that some settings need a fix, followed by whether there are changes that aren't saved.
    function saveBarText() {
        const parts = [];
        if (state.notice) {
            parts.push(state.notice);
        } else if (allErrors().length > 0) {
            parts.push(FIX_TEXT);
        }
        const unsaved = state.saving ? null : !state.exists ? NEW_FILE_TEXT : hasEdits() ? UNSAVED_TEXT : null;
        if (unsaved && parts.indexOf(unsaved) < 0) {
            parts.push(unsaved);
        }
        return parts.length > 0 ? parts.join(' ') : SAVED_TEXT;
    }

    function updateSaveBar() {
        const text = doc.getElementById('save-text');
        const button = doc.getElementById('save');
        const message = saveBarText();
        if (text.textContent !== message) {
            text.textContent = message;
        }
        button.disabled = state.saving || !state.doc;
        reportDirty(false);
    }

    // The service line in the title bar. tone is ok, bad or off.
    function statusLine(status) {
        if (!status) {
            return { tone: 'off', text: 'Checking whether after-hours decline is running.' };
        }
        if (status.folderError) {
            return { tone: 'bad', text: status.folderError };
        }
        if (status.backgroundOn) {
            return { tone: 'bad', text: 'Run in the background is on, but after-hours decline isn’t running. Press Start on the General page.' };
        }
        const tone = status.state === 'running' ? 'ok' : status.state === 'stopped' ? 'off' : 'bad';
        return { tone: tone, text: status.text || '' };
    }

    function renderStatus() {
        const line = statusLine(state.status);
        doc.getElementById('service-dot').className = 'dot ' + line.tone;
        const text = doc.getElementById('service-text');
        if (text.textContent !== line.text) {
            text.textContent = line.text;
        }
    }

    // Checking and saving.

    function scheduleValidate() {
        clearTimeout(validateTimer);
        validateTimer = setTimeout(validate, VALIDATE_DELAY_MS);
    }

    async function validate() {
        if (!state.doc) {
            return;
        }
        const seq = ++validateSeq;
        const reply = await B.request('validate', { document: buildDocument(state.doc) });
        if (seq !== validateSeq) {
            return;
        }
        if (!reply.ok) {
            setNotice(reply.error);
            return;
        }
        state.errors = reply.errors || [];
        if (firstRunShown() !== !!doc.querySelector('[data-key="first-run-go"]')) {
            backgroundRender();
        }
        applyErrors();
        updateSaveBar();
    }

    function firstRunShown() {
        return state.section !== 'account' && state.errors.some(function (e) { return e.path === APP_ID_PATH; });
    }

    // Resolves with true when the settings were saved.
    async function save() {
        if (state.saving || !state.doc) {
            return false;
        }
        clearTimeout(validateTimer);
        validateSeq++;
        if (Object.keys(state.localErrors).length > 0) {
            setNotice(FIX_TEXT);
            showFirstError();
            return false;
        }
        if (state.hasOwnComments && !state.commentsAccepted) {
            const go = await D.ask({
                title: 'Saving drops the notes in your settings file',
                text: 'Your settings file has notes written in it by hand. This window saves only the settings, so those notes go away. You’ll see this once.',
                confirm: 'Save anyway'
            });
            if (!go) {
                return false;
            }
            state.commentsAccepted = true;
        }
        state.saving = true;
        setNotice('Saving…');
        const built = buildDocument(state.doc);
        const reply = await B.request('save', { document: built, expectedLastWrite: state.lastWrite });
        state.saving = false;
        state.notice = null;
        if (!reply.ok) {
            setNotice(reply.error);
            return false;
        }
        if (reply.changedOnDisk) {
            return changedOnDisk(reply.lastWrite);
        }
        if (reply.saved) {
            state.lastWrite = reply.lastWrite;
            state.savedText = canonical(built);
            state.exists = true;
            state.hasOwnComments = false;
            state.errors = [];
            render();
            await validate();
            if (!isDirty()) {
                setNotice(allErrors().length > 0 ? SAVED_NEEDS_FIX_TEXT : SAVED_TEXT);
            }
            refreshAccount();
            refreshStatus();
            return true;
        }
        const errors = reply.errors || [];
        if (errors.length === 1 && errors[0].path === '') {
            setNotice(errors[0].message);
            return false;
        }
        state.errors = errors;
        render();
        setNotice(FIX_TEXT);
        showFirstError();
        return false;
    }

    // Asks what to do when the file changed on disk since it was opened. lastWrite is the file's last write now. Resolves
    // with true when the settings were saved over it.
    async function changedOnDisk(lastWrite) {
        updateSaveBar();
        const choice = await D.choose({
            title: 'The settings file changed',
            text: 'Something else changed the settings file after this window opened it. Reload to see those changes and lose the changes made here, '
                + 'or overwrite the file with the settings in this window.',
            buttons: [
                { text: 'Keep editing', value: 'keep' },
                { text: 'Overwrite', value: 'overwrite' },
                { text: 'Reload', value: 'reload', kind: 'primary' }
            ],
            focus: 'reload',
            cancelValue: 'keep'
        });
        if (choice === 'overwrite') {
            state.lastWrite = lastWrite;
            return save();
        }
        if (choice === 'reload') {
            await reload();
        } else {
            setNotice('Not saved. The settings file changed on disk. Save again to reload it or overwrite it.');
        }
        return false;
    }

    // Opens the page that holds the first error and moves focus there.
    function showFirstError() {
        const first = allErrors()[0];
        if (!first || first.path === '') {
            return;
        }
        const section = sectionOf(first.path);
        if (section) {
            state.section = section;
        }
        render();
        const target = doc.querySelector('[data-path="' + first.path + '"]')
            || doc.querySelector('.field-error:not([hidden])')
            || doc.querySelector('.unplaced:not([hidden])');
        if (!target) {
            return;
        }
        if (target.matches('input, select, button, textarea')) {
            target.focus();
        } else {
            target.scrollIntoView({ block: 'center' });
        }
    }

    // Loading.

    function applyOpen(reply) {
        state.paths = reply.paths || state.paths;
        state.lastWrite = reply.lastWrite || '0';
        state.exists = reply.exists !== false;
        state.hasOwnComments = !!reply.hasOwnComments;
        state.errors = reply.document ? reply.errors || [] : [];
        state.localErrors = {};
        if (reply.document) {
            state.doc = reply.document;
            state.loadErrors = null;
            state.savedText = canonical(buildDocument(reply.document));
        } else {
            state.doc = null;
            state.loadErrors = reply.errors || [];
        }
    }

    async function reload() {
        const reply = await B.request('open');
        if (!reply.ok) {
            state.doc = null;
            state.loadErrors = [{ path: '', message: reply.error }];
        } else {
            applyOpen(reply);
        }
        state.notice = null;
        render();
        if (state.doc) {
            scheduleValidate();
        }
    }

    async function startFromDefaults() {
        const go = await D.ask({
            title: 'Start from the defaults?',
            text: 'Your answers, the never-answer lists and the checks go back to the defaults. The app ID and tenant under Connection are kept when they can still be read. '
                + 'If after-hours decline is running, it is stopped first. '
                + 'Your current settings file is kept as ' + backupPath() + ', replacing any older copy with that name.',
            confirm: 'Start from the defaults'
        });
        if (!go) {
            return;
        }
        const reply = await B.request('startFromDefaults');
        refreshStatus();
        if (!reply.ok) {
            state.loadErrors = [{ path: '', message: reply.error }];
            render();
            return;
        }
        if (!reply.saved) {
            state.loadErrors = reply.errors || [];
            render();
            return;
        }
        applyOpen(reply);
        state.section = 'answers';
        render('nav-answers');
        setNotice('Started from the defaults. Your old file is kept as ' + backupPath() + '.'
            + (reply.stopped ? ' After-hours decline was stopped. Press Start when your settings are ready.' : ''));
        scheduleValidate();
        refreshAccount();
        refreshBackground();
    }

    // Reads the account again when the last check changed. Redraws Answers when the working hours changed.
    async function refreshStatus() {
        const reply = await B.request('status');
        const before = state.status;
        state.status = reply.ok ? reply : { folderError: reply.error };
        renderStatus();
        if (before && reply.ok && before.lastCheckUtc !== reply.lastCheckUtc) {
            refreshAccount();
        }
        if (state.section === 'answers' && state.doc && JSON.stringify(before && before.hours) !== JSON.stringify(state.status.hours)) {
            backgroundRender();
        }
    }

    // Redraws General only when what it shows changed.
    async function refreshBackground() {
        const reply = await B.request('background');
        const before = JSON.stringify([state.background, state.backgroundError]);
        state.background = reply.ok ? reply : null;
        state.backgroundError = reply.ok ? null : reply.error;
        if (state.section === 'general' && state.doc && before !== JSON.stringify([state.background, state.backgroundError])) {
            backgroundRender();
        }
    }

    // Redraws Account only when what it shows changed.
    async function refreshAccount() {
        const reply = await B.request('account');
        const before = JSON.stringify([state.account, state.accountError]);
        state.account = reply.ok ? reply : null;
        state.accountError = reply.ok ? null : reply.error;
        renderAccountCard();
        if (state.section === 'account' && state.doc && before !== JSON.stringify([state.account, state.accountError])) {
            backgroundRender();
        }
    }

    // Actions from the pages.

    ctx.actions.openHelp = async function () {
        const reply = await B.request('openHelp');
        if (!reply.ok) {
            setNotice(reply.error);
        }
    };

    ctx.actions.preview = async function () {
        if (state.previewBusy) {
            return;
        }
        if (Object.keys(state.localErrors).length > 0) {
            state.previewError = 'Some settings need a fix before the check can run. They’re marked in red.';
            render('preview-run');
            return;
        }
        clearTimeout(validateTimer);
        validateSeq++;
        state.previewBusy = true;
        state.previewError = null;
        render('preview-run');
        const reply = await B.request('preview', { document: buildDocument(state.doc) });
        state.previewBusy = false;
        if (!reply.ok) {
            state.previewError = reply.error;
        } else if (reply.checkedAtUtc == null) {
            state.errors = reply.errors || [];
            state.previewError = 'Some settings need a fix before the check can run. They’re marked in red.';
        } else {
            state.preview = reply;
        }
        render('preview-run');
    };

    ctx.actions.signIn = async function () {
        if (state.signingIn || !await saveBefore('Sign in')) {
            return;
        }
        await refreshBackground();
        const running = state.background ? !!state.background.running : !!(state.status && state.status.state === 'running');
        if (running) {
            const go = await D.ask({
                title: 'Sign in now?',
                text: 'Signing in stops the service until you finish. It starts again afterwards.',
                confirm: 'Sign in'
            });
            if (!go) {
                return;
            }
        }
        state.signingIn = true;
        render('account-sign');
        setNotice('Signing in. Finish in the browser window that opened.');
        const reply = await B.request('signIn');
        state.signingIn = false;
        if (reply.ok) {
            setNotice('Signed in.');
        } else if (reply.cancelled) {
            setNotice('Sign-in cancelled.');
        } else {
            setNotice(reply.error);
        }
        await Promise.all([refreshAccount(), refreshStatus()]);
        render('account-sign');
    };

    ctx.actions.cancelSignIn = function () {
        B.request('cancelSignIn');
    };

    ctx.actions.signOut = async function () {
        const go = await D.ask({
            title: 'Sign out?',
            text: 'After-hours decline stops answering invites until you sign in again.',
            confirm: 'Sign out'
        });
        if (!go) {
            return;
        }
        const reply = await B.request('signOut');
        setNotice(reply.ok ? 'Signed out.' : reply.error);
        await Promise.all([refreshAccount(), refreshStatus()]);
        render('account-sign');
    };

    // Asks to save first when there are changes that aren't saved. action names the button, such as Start. Resolves with
    // false when the question is cancelled or the save doesn't go through.
    async function saveBefore(action) {
        if (!isDirty()) {
            return true;
        }
        const choice = await D.choose({
            title: 'Save your changes first?',
            text: 'After-hours decline uses the saved settings. Changes that aren’t saved aren’t used.',
            buttons: [
                { text: 'Cancel', value: 'cancel' },
                { text: action + ' without saving', value: 'skip' },
                { text: 'Save and ' + action.toLowerCase(), value: 'save', kind: 'primary' }
            ],
            focus: 'save',
            cancelValue: 'cancel'
        });
        if (choice === 'skip') {
            return true;
        }
        return choice === 'save' && await save() && !hasEdits();
    }

    // The words after Run in the background was turned on or off. running: whether the service runs now.
    function backgroundChangedText(enabled, running) {
        if (enabled) {
            return running
                ? 'After-hours decline is running and starts each time you sign in.'
                : 'After-hours decline starts each time you sign in, but it isn’t running now.';
        }
        return running
            ? 'After-hours decline no longer starts when you sign in, but it’s still running. Press Stop to stop it.'
            : 'After-hours decline stopped and no longer starts when you sign in.';
    }

    ctx.actions.setBackground = async function (enabled) {
        if (enabled && !await saveBefore('Turn on')) {
            return;
        }
        state.backgroundBusy = true;
        render();
        const reply = await B.request('setBackground', { enabled: enabled });
        state.backgroundBusy = false;
        if (reply.ok) {
            state.background = reply;
            setNotice(backgroundChangedText(enabled, !!reply.running));
        } else {
            if (reply.available !== undefined) {
                state.background = reply;
                state.backgroundError = null;
            }
            setNotice(reply.error);
        }
        render('background-switch');
        refreshStatus();
    };

    // doneText gives the words for a reply that is ok.
    async function runAction(type, doneText, busyText) {
        state.backgroundBusy = true;
        render();
        setNotice(busyText);
        const reply = await B.request(type);
        state.backgroundBusy = false;
        setNotice(reply.ok ? doneText(reply) : reply.error);
        await refreshBackground();
        render('background-run');
        refreshStatus();
    }

    ctx.actions.start = async function () {
        if (!await saveBefore('Start')) {
            return;
        }
        await runAction('start', function (reply) {
            return reply.running ? 'After-hours decline started.' : 'After-hours decline is starting.';
        }, 'Starting after-hours decline…');
    };

    ctx.actions.stop = function () {
        return runAction('stop', function () { return 'After-hours decline stopped.'; }, 'Stopping after-hours decline…');
    };

    // Asked by the program when the window is closed with unsaved changes.
    async function askBeforeClosing() {
        D.dismissDialog();
        const choice = await D.choose({
            title: 'You have unsaved changes.',
            text: 'Save them before closing the window?',
            buttons: [
                { text: 'Cancel', value: 'cancel' },
                { text: 'Close without saving', value: 'discard', kind: 'danger-link' },
                { text: 'Save', value: 'save', kind: 'primary' }
            ],
            focus: 'save',
            cancelValue: 'cancel'
        });
        if (choice === 'discard' || (choice === 'save' && await save() && !hasEdits())) {
            dirtyReports = dirtyReports.then(function () { return B.request('close'); });
            return;
        }
        reportDirty(true);
    }

    // Starting up.

    // Stops links and files dropped on the window from opening in it. Text can still be dropped into a text box.
    function refuseDrop(e) {
        const files = !!e.dataTransfer && Array.prototype.indexOf.call(e.dataTransfer.types || [], 'Files') >= 0;
        if (files || !D.isTextInput(e.target)) {
            e.preventDefault();
        }
    }

    async function start() {
        doc.addEventListener('dragover', refuseDrop);
        doc.addEventListener('drop', refuseDrop);
        doc.getElementById('save').addEventListener('click', function () { save(); });
        B.on('closeRequested', askBeforeClosing);
        doc.addEventListener('focusout', function () {
            setTimeout(function () {
                if (pendingRender && !typingInContent()) {
                    render();
                }
            }, 0);
        });
        doc.addEventListener('keydown', function (e) {
            if ((e.ctrlKey || e.metaKey) && (e.key === 's' || e.key === 'S')) {
                e.preventDefault();
                if (!D.dialogOpen()) {
                    save();
                }
            }
        });
        await B.request('ready');
        await reload();
        await Promise.all([refreshStatus(), refreshAccount(), refreshBackground()]);
        render();
        await B.request('done');
        setInterval(function () {
            refreshStatus();
            refreshBackground();
        }, STATUS_EVERY_MS);
    }

    start();
})(window);
