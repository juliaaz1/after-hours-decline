// The Preview page: what the next check would answer, worked out from the settings on screen. Nothing is sent from it.
(function (root) {
    'use strict';

    const D = root.AhdDom;
    const h = D.h;

    // The service's maxResponsesPerRun when the settings leave it out.
    const DEFAULT_CAP = 20;

    const WOULD = {
        Decline: { text: 'Decline', kind: 'decline' },
        DeclineSeries: { text: 'Decline the series', kind: 'decline' },
        Tentative: { text: 'Tentative', kind: 'tentative' },
        TentativeSeries: { text: 'Tentative for the series', kind: 'tentative' },
        LeaveAlone: { text: 'Leave alone', kind: 'leave' },
        Wait: { text: 'Wait', kind: 'wait' }
    };

    const SIGN_IN_TEXT = {
        missing: 'There is no saved sign-in. Sign in on the Account page, then check again.',
        expired: 'The sign-in has expired. Sign in again on the Account page, then check again.',
        mismatch: 'The saved sign-in was made with another app ID or tenant. Sign in again on the Account page, then check again.'
    };

    function render(ctx) {
        const s = ctx.state;
        const result = s.preview;
        // Filled after the page is drawn, so screen readers read the outcome out.
        const said = h('div', { role: 'status', 'aria-live': 'polite' });
        setTimeout(function () { D.append(said, outcome(ctx, result)); }, 0);
        return h('div', null, [
            h('div', { class: 'section-head' }, [
                h('div', null, [
                    h('h1', { text: 'Preview' }),
                    h('p', { class: 'lead flush', text: 'See what the next check would answer. Nothing is sent from this page.' })
                ]),
                D.button({
                    text: s.previewBusy ? 'Checking…' : 'Check now without answering',
                    kind: 'outline roomy',
                    key: 'preview-run',
                    disabled: s.previewBusy,
                    onclick: function () { ctx.actions.preview(); }
                })
            ]),
            said,
            result && !s.previewBusy && !s.previewError && !result.problem && (result.rows || []).length > 0 ? table(ctx, result.rows) : null,
            h('p', { class: 'cap-note', text: capNote(result ? result.cap : (s.doc.maxResponsesPerRun || DEFAULT_CAP)) })
        ]);
    }

    function capNote(cap) {
        return 'A check answers at most ' + cap + ' invites. If it would answer more, it answers none and tells you here. One answer for a whole series counts as one.';
    }

    // The sentence or notice above the table.
    function outcome(ctx, result) {
        const s = ctx.state;
        if (s.previewBusy) {
            return h('p', { class: 'summary', text: 'Checking your calendar…' });
        }
        if (s.previewError) {
            return h('p', { class: 'notice', text: s.previewError });
        }
        if (!result) {
            return null;
        }
        if (result.problem) {
            return h('p', { class: 'notice', text: SIGN_IN_TEXT[result.signIn] || 'The check couldn’t run: ' + result.problem });
        }
        const parts = h('div', null, [h('p', { class: 'summary', text: summary(ctx, result) })]);
        if (result.overCap) {
            parts.appendChild(h('p', { class: 'notice', text: 'The next check would answer ' + result.wouldAnswer + ' of them. That is more than '
                + result.cap + ', so it answers none. Check your working hours in Outlook, or raise Answer at most on the General page if that many is expected.' }));
        }
        return parts;
    }

    function summary(ctx, result) {
        const need = result.needAnswer;
        const would = result.wouldAnswer;
        const checked = 'Checked at ' + ctx.fmt.at(result.checkedAtUtc) + '. ';
        if (need === 0) {
            return checked + 'No invites in the next ' + result.horizonDays + ' days need an answer from you.';
        }
        const invites = need === 1
            ? '1 invite in the next ' + result.horizonDays + ' days needs an answer from you.'
            : need + ' invites in the next ' + result.horizonDays + ' days need an answer from you.';
        const answers = result.overCap ? ''
            : would === 0 ? ' The next check answers none of them.'
            : need === 1 ? ' The next check answers it.'
            : ' The next check answers ' + would + ' of them.';
        return checked + invites + answers;
    }

    function table(ctx, rows) {
        return h('div', { class: 'table-box' }, h('table', { class: 'preview-table' }, [
            h('thead', null, h('tr', null, ['When', 'Invite', 'Would', 'Why'].map(function (name) {
                return h('th', { scope: 'col', text: name });
            }))),
            h('tbody', null, rows.map(function (row) { return rowOf(ctx, row); }))
        ]));
    }

    function rowOf(ctx, row) {
        const would = WOULD[row.action] || { text: row.action, kind: 'wait' };
        return h('tr', null, [
            h('td', { class: 'when', text: when(row) }),
            h('td', null, [
                h('div', { class: 'invite-title', text: row.subject || '(no title)' }),
                h('div', { class: 'invite-from', text: (row.series ? 'Series from ' : 'From ') + (row.organizer || 'an unknown organizer') })
            ]),
            h('td', null, h('span', { class: 'pill ' + would.kind, text: would.text })),
            h('td', { class: 'why', text: why(ctx, row) })
        ]);
    }

    // The start in this computer's time. An all-day invite starts at midnight UTC, so its date is read in UTC.
    function when(row) {
        const date = new Date(row.startUtc);
        if (isNaN(date.getTime())) {
            return '';
        }
        if (row.allDay) {
            return date.toLocaleDateString([], { weekday: 'short', month: 'short', day: 'numeric', timeZone: 'UTC' }) + ', all day';
        }
        return date.toLocaleString([], { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
    }

    // Why the check would answer the row this way.
    function why(ctx, row) {
        if (row.action === 'Wait') {
            return 'Sent before after-hours decline first started.';
        }
        const time = row.time ? ctx.fmt.clock(row.time) : '';
        if (row.series && row.reason === 'NotWorkingDay') {
            return 'Every meeting in the series is on a ' + (row.day || 'day') + ', which is not a working day.';
        }
        const phrase = row.reason === 'NotWorkingDay' ? (row.day || 'This day') + ' is not a working day.'
            : row.reason === 'AfterHours' ? 'After your working day ends at ' + time + '.'
            : row.reason === 'BeforeHours' ? 'Before your working day starts at ' + time + '.'
            : row.reason === 'PartlyOutside' ? 'Partly outside your hours.'
            : row.reason === 'Unavailable' ? 'During your unavailable hours.'
            : 'Outside your working hours.';
        return row.series ? 'Every meeting in the series is ' + phrase.charAt(0).toLowerCase() + phrase.slice(1) : phrase;
    }

    root.AhdViews = root.AhdViews || {};
    root.AhdViews.preview = render;
})(window);
