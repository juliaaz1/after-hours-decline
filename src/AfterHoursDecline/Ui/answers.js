// The Answers page: the working hours from Outlook, what happens to invites outside them, and the message to organizers.
(function (root) {
    'use strict';

    const D = root.AhdDom;
    const h = D.h;

    const FULL_CHOICES = [
        { value: 'decline', label: 'Decline' },
        { value: 'tentative', label: 'Answer tentative' }
    ];
    const PARTLY_CHOICES = [
        { value: 'ignore', label: 'Leave alone' },
        { value: 'tentative', label: 'Tentative' },
        { value: 'decline', label: 'Decline' }
    ];
    const WORDS = { decline: 'declined', tentative: 'answered tentative', ignore: 'left alone' };

    // The hours the drawing uses when Outlook's hours aren't known yet.
    const EXAMPLE_START = 9 * 60;
    const EXAMPLE_END = 17 * 60;
    const DAY_MINUTES = 24 * 60;

    function render(ctx) {
        return h('div', null, [
            h('h1', { text: 'Answers' }),
            h('p', { class: 'lead near', text: 'Invites outside your working hours get an answer, so the organizer can pick another time. Your working hours come from Outlook.' }),
            hoursCard(ctx),
            h('div', { class: 'grid' }, [
                choiceCard(ctx, {
                    title: 'Invites outside your hours',
                    text: 'The whole meeting is before or after your working day.',
                    path: 'action',
                    choices: FULL_CHOICES,
                    fallback: 'decline'
                }),
                choiceCard(ctx, {
                    title: 'Invites partly outside your hours',
                    text: 'The meeting starts or ends outside your working day.',
                    path: 'partlyOutside',
                    choices: PARTLY_CHOICES,
                    fallback: 'ignore'
                })
            ]),
            messageCard(ctx)
        ]);
    }

    function choiceOf(ctx, path, fallback) {
        const value = ctx.state.doc[path];
        return value == null ? fallback : String(value).toLowerCase();
    }

    function hoursCard(ctx) {
        const hours = ctx.hours();
        const line = hours
            ? h('div', null, [
                h('span', { class: 'hours-label', text: 'Working hours in Outlook:' }),
                ' ' + ctx.fmt.days(hours.days) + ', ' + ctx.fmt.clock(hours.start) + ' to ' + ctx.fmt.clock(hours.end) + ', ' + ctx.fmt.zone(hours.zone)
            ])
            : h('div', { text: 'Working hours appear here after the first check.' });
        return h('section', { class: 'card answers-hours', 'aria-label': 'Working hours' }, [
            h('div', { class: 'hours-line' }, [
                line,
                h('button', { type: 'button', class: 'link', key: 'hours-help', onclick: function () { ctx.actions.openHelp(); } }, 'How to change them')
            ]),
            timeline(ctx, hours)
        ]);
    }

    // The working day and the outside hours around it, from start to end in minutes after midnight.
    function span(ctx, hours) {
        const start = hours ? ctx.fmt.parseMinutes(hours.start) : NaN;
        let end = hours ? ctx.fmt.parseMinutes(hours.end) : NaN;
        if (end === 0) {
            end = DAY_MINUTES;
        }
        if (isNaN(start) || isNaN(end) || end <= start) {
            return { start: EXAMPLE_START, end: EXAMPLE_END };
        }
        return { start: start, end: end };
    }

    // Draws the working day, with an invite inside it, one that runs over its end and one after it.
    function timeline(ctx, hours) {
        const day = span(ctx, hours);
        let from = Math.max(0, Math.floor((day.start - 120) / 60) * 60);
        let to = Math.min(DAY_MINUTES, Math.ceil((day.end + 240) / 60) * 60);
        if (((to - from) / 60) % 2 === 1) {
            if (to + 60 <= DAY_MINUTES) {
                to += 60;
            } else if (from >= 60) {
                from -= 60;
            }
        }
        const width = to - from;
        const pct = function (minutes) { return ((minutes - from) / width * 100) + '%'; };
        function block(cls, start, length) {
            const el = h('div', { class: cls });
            el.style.left = pct(start);
            el.style.width = (length / width * 100) + '%';
            return el;
        }
        const insideStart = day.start + Math.min(60, Math.floor((day.end - day.start) / 4));
        const partlyStart = day.end - 30;
        const outsideStart = day.end + 180 <= to ? day.end + 120 : day.start - 90 >= from ? day.start - 90 : null;
        const partly = block('tl-event', partlyStart, 60);
        const outside = outsideStart == null ? null : block('tl-event', outsideStart, 60);
        const labels = [];
        for (let m = from; m <= to; m += 120) {
            labels.push(h('span', { text: ctx.fmt.hour(m % DAY_MINUTES) }));
        }
        const drawing = h('div', { class: 'timeline', 'aria-hidden': 'true' }, [
            h('div', { class: 'tl-off' }),
            block('tl-hours', day.start, day.end - day.start),
            block('tl-event inside', insideStart, 30),
            partly,
            outside,
            h('div', { class: 'tl-labels' }, labels)
        ]);
        const partlyText = h('div', { class: 'example-text' });
        const outsideText = h('div', { class: 'example-text' });
        ctx.live(function () {
            const full = choiceOf(ctx, 'action', 'decline');
            const part = choiceOf(ctx, 'partlyOutside', 'ignore');
            partly.className = 'tl-event ' + (WORDS[part] ? part : 'ignore');
            if (outside) {
                outside.className = 'tl-event ' + (full === 'tentative' ? 'tentative' : 'decline');
            }
            partlyText.textContent = 'Partly outside: ' + (WORDS[part] || WORDS.ignore);
            outsideText.textContent = 'Outside: ' + (full === 'tentative' ? WORDS.tentative : WORDS.decline);
        });
        return h('div', null, [
            drawing,
            h('div', { class: 'examples' }, [
                h('div', null, [
                    h('div', { class: 'example-title', text: ctx.fmt.minutes(insideStart) + ' Planning' }),
                    h('div', { class: 'example-text', text: 'Inside your hours: no answer' })
                ]),
                h('div', null, [
                    h('div', { class: 'example-title', text: ctx.fmt.minutes(partlyStart) + ' Vendor call' }),
                    partlyText
                ]),
                outsideStart == null ? null : h('div', null, [
                    h('div', { class: 'example-title', text: ctx.fmt.minutes(outsideStart % DAY_MINUTES) + ' Dinner sync' }),
                    outsideText
                ])
            ])
        ]);
    }

    // A card with a radio group drawn as joined buttons. Arrow keys move the choice, as in any radio group.
    function choiceCard(ctx, o) {
        const titleId = D.newId('t');
        const textId = titleId + '-text';
        const current = choiceOf(ctx, o.path, o.fallback);
        const known = o.choices.some(function (c) { return c.value === current; });
        function pick(index) {
            const value = o.choices[index].value;
            ctx.edit(function (d) { d[o.path] = value; }, { render: true, focus: o.path + '-' + value, clearErrors: o.path });
        }
        const buttons = o.choices.map(function (c, i) {
            const on = c.value === current;
            return h('button', {
                type: 'button',
                role: 'radio',
                class: 'seg',
                key: o.path + '-' + c.value,
                'aria-checked': on ? 'true' : 'false',
                tabindex: on || (!known && i === 0) ? '0' : '-1',
                onclick: function () { pick(i); }
            }, c.label);
        });
        const group = h('div', {
            role: 'radiogroup',
            class: 'segmented',
            'aria-labelledby': titleId,
            'aria-describedby': textId,
            'data-path': o.path,
            onkeydown: function (e) {
                const index = buttons.indexOf(e.target);
                if (index < 0) {
                    return;
                }
                const last = buttons.length - 1;
                const next = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? (index === last ? 0 : index + 1)
                    : e.key === 'ArrowLeft' || e.key === 'ArrowUp' ? (index === 0 ? last : index - 1)
                    : e.key === 'Home' ? 0
                    : e.key === 'End' ? last
                    : -1;
                if (next >= 0) {
                    e.preventDefault();
                    pick(next);
                }
            }
        }, buttons);
        return h('section', { class: 'card', 'aria-labelledby': titleId }, [
            h('h2', { id: titleId, text: o.title }),
            h('p', { class: 'card-text', id: textId, text: o.text }),
            group,
            D.errorSlot(o.path)
        ]);
    }

    function messageCard(ctx) {
        const s = ctx.state;
        const id = D.newId('m');
        const hintId = id + '-hint';
        const counterId = id + '-count';
        const errorId = id + '-error';
        const counter = h('span', { class: 'counter', id: counterId });
        const box = h('textarea', {
            id: id,
            class: 'message',
            rows: '2',
            key: 'message',
            'data-path': 'message',
            spellcheck: 'true',
            'aria-describedby': hintId + ' ' + counterId + ' ' + errorId,
            oninput: function (e) {
                const value = e.target.value;
                ctx.edit(function (d) { d.message = value; }, { clearErrors: 'message' });
            }
        });
        box.value = s.doc.message == null ? '' : String(s.doc.message);
        ctx.live(function () {
            const length = (s.doc.message || '').length;
            counter.textContent = length + ' of ' + ctx.maxMessage + ' characters';
            counter.className = length > ctx.maxMessage ? 'counter over' : 'counter';
        });
        return h('section', { class: 'card' }, [
            h('label', { class: 'message-label', for: id, text: 'Message to the organizer' }),
            h('div', { class: 'message-hint' }, [
                h('span', { id: hintId, text: 'Sent with every decline and tentative answer. Leave it empty to send no message.' }),
                counter
            ]),
            box,
            D.errorSlot('message', errorId)
        ]);
    }

    root.AhdViews = root.AhdViews || {};
    root.AhdViews.answers = render;
})(window);
