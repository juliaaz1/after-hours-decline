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

    const DAYS = [
        { value: 'mon', label: 'Mon' }, { value: 'tue', label: 'Tue' }, { value: 'wed', label: 'Wed' },
        { value: 'thu', label: 'Thu' }, { value: 'fri', label: 'Fri' }, { value: 'sat', label: 'Sat' }, { value: 'sun', label: 'Sun' }
    ];
    const NEW_BLOCK = { days: ['mon', 'tue', 'wed', 'thu', 'fri'], start: '12:00', end: '13:00' };
    const END_OF_DAY = '24:00';
    const MIDNIGHT = '00:00';
    const UNAVAILABLE = 'unavailable';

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
                h('div', null, [line, h('div', { class: 'hours-note', text: 'These come from Outlook. Change them there.' })]),
                h('button', { type: 'button', class: 'link', key: 'hours-help', onclick: function () { ctx.actions.openHelp(); } }, 'How to change them')
            ]),
            timeline(ctx, hours),
            unavailableSection(ctx)
        ]);
    }

    function blocks(ctx) {
        const list = ctx.state.doc[UNAVAILABLE];
        return Array.isArray(list) ? list : [];
    }

    function dayList(block) {
        return (Array.isArray(block.days) ? block.days : []).map(function (d) { return String(d).toLowerCase(); });
    }

    // "24:00" is shown as 00:00, and a To of 00:00 is saved as 24:00.
    function shownEnd(value) {
        return value === END_OF_DAY ? MIDNIGHT : (value == null ? '' : String(value));
    }

    function savedEnd(value) {
        return value === MIDNIGHT ? END_OF_DAY : value;
    }

    // The blocks that fall on every working day, as minutes after midnight. Unknown working days count as Monday to Friday.
    function shadedBlocks(ctx, hours) {
        const working = hours && Array.isArray(hours.days)
            ? hours.days.map(function (d) { return String(d).toLowerCase().slice(0, 3); })
            : NEW_BLOCK.days;
        const result = [];
        blocks(ctx).forEach(function (block) {
            const start = ctx.fmt.parseMinutes(block.start);
            let end = ctx.fmt.parseMinutes(shownEnd(block.end));
            if (end === 0) {
                end = DAY_MINUTES;
            }
            const days = dayList(block);
            const everyWorkingDay = working.length > 0 && working.every(function (d) { return days.indexOf(d) >= 0; });
            if (everyWorkingDay && !isNaN(start) && !isNaN(end) && end > start) {
                result.push({ start: start, end: end });
            }
        });
        return result;
    }

    function unavailableSection(ctx) {
        const titleId = D.newId('u');
        const list = blocks(ctx);
        function change(mutate, focus) {
            ctx.edit(mutate, { render: true, focus: focus, clearErrors: UNAVAILABLE });
        }
        function add() {
            change(function (d) {
                d[UNAVAILABLE] = (Array.isArray(d[UNAVAILABLE]) ? d[UNAVAILABLE] : []).concat([{ days: NEW_BLOCK.days.slice(), start: NEW_BLOCK.start, end: NEW_BLOCK.end }]);
            }, 'unavailable-day-' + list.length + '-mon');
        }
        function remove(index) {
            change(function (d) {
                    d[UNAVAILABLE].splice(index, 1);
                    if (d[UNAVAILABLE].length === 0) {
                        delete d[UNAVAILABLE];
                    }
                },
                list.length === 1 ? 'unavailable-add' : 'unavailable-remove-' + Math.min(index, list.length - 2));
        }
        return h('div', { class: 'unavailable', 'aria-labelledby': titleId, role: 'group' }, [
            h('h2', { id: titleId, class: 'spaced', text: 'Unavailable hours' }),
            h('p', { class: 'card-text', text: 'Time you can\u2019t take meetings, even inside your Outlook hours. Invites here get the same answer as invites outside your hours.' }),
            list.map(function (block, i) { return unavailableRow(ctx, block, i, change, remove); }),
            h('button', { type: 'button', class: 'btn outline', key: 'unavailable-add', onclick: add }, 'Add unavailable hours')
        ]);
    }

    function unavailableRow(ctx, block, i, change, remove) {
        const path = UNAVAILABLE + '[' + i + ']';
        const errorId = D.newId('ue');
        const picked = dayList(block);
        function toggle(day) {
            change(function (d) {
                const row = d[UNAVAILABLE][i];
                const now = dayList(row);
                const next = now.indexOf(day) >= 0 ? now.filter(function (x) { return x !== day; }) : now.concat([day]);
                row.days = DAYS.map(function (x) { return x.value; }).filter(function (x) { return next.indexOf(x) >= 0; });
            }, 'unavailable-day-' + i + '-' + day);
        }
        function time(label, key, shown, setter) {
            return D.field({
                label: label,
                plain: true,
                type: 'time',
                key: 'unavailable-' + key + '-' + i,
                path: path + '.' + key,
                errorId: errorId,
                value: shown,
                oninput: function (e) {
                    const value = e.target.value;
                    ctx.edit(function (d) { setter(d[UNAVAILABLE][i], value); }, { clearErrors: path });
                }
            });
        }
        return h('div', { class: 'unavailable-row', role: 'group', 'aria-label': 'Unavailable hours ' + (i + 1) }, [
            h('div', { class: 'segmented', role: 'group', 'aria-label': 'Days', 'data-path': path + '.days', 'aria-describedby': errorId }, DAYS.map(function (day) {
                return h('button', {
                    type: 'button',
                    class: 'seg',
                    key: 'unavailable-day-' + i + '-' + day.value,
                    'aria-pressed': picked.indexOf(day.value) >= 0 ? 'true' : 'false',
                    onclick: function () { toggle(day.value); }
                }, day.label);
            })),
            h('div', { class: 'unavailable-line' }, [
                time('From', 'start', block.start, function (row, value) { row.start = value; }),
                time('To', 'end', shownEnd(block.end), function (row, value) { row.end = savedEnd(value); }),
                h('button', {
                    type: 'button',
                    class: 'chip-remove',
                    key: 'unavailable-remove-' + i,
                    'aria-label': 'Remove unavailable hours ' + (i + 1),
                    onclick: function () { remove(i); }
                }, h('span', { 'aria-hidden': 'true', text: '\u2715' }))
            ]),
            D.errorSlot([path, path + '.days', path + '.start', path + '.end'].join(' '), errorId)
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

    // True when some minute from start to end is outside every shaded block.
    function partlyVisible(shaded, start, end) {
        for (let m = start; m < end; m++) {
            if (!shaded.some(function (b) { return b.start <= m && b.end > m; })) {
                return true;
            }
        }
        return false;
    }

    // Where the 30-minute inside example starts: an hour into the day when that is free, else the first free
    // half hour that ends by limit. Null when no half hour is free.
    function insidePlace(shaded, day, limit) {
        function free(start) {
            return start + 30 <= limit && !shaded.some(function (b) { return b.start < start + 30 && b.end > start; });
        }
        const preferred = day.start + Math.min(60, Math.floor((day.end - day.start) / 4));
        if (free(preferred)) {
            return preferred;
        }
        for (let slot = Math.ceil(day.start / 30) * 30; slot + 30 <= limit; slot += 30) {
            if (free(slot)) {
                return slot;
            }
        }
        return null;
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
        const partlyStart = day.end - 30;
        const outsideStart = day.end + 180 <= to ? day.end + 120 : day.start - 90 >= from ? day.start - 90 : null;
        const inside = block('tl-event inside', day.start, 30);
        const partly = block('tl-event', partlyStart, 60);
        const outside = outsideStart == null ? null : block('tl-event', outsideStart, 60);
        const labels = [];
        for (let m = from; m <= to; m += 120) {
            labels.push(h('span', { text: ctx.fmt.hour(m % DAY_MINUTES) }));
        }
        const shade = h('div', { class: 'tl-shade' });
        const insideTitle = h('div', { class: 'example-title' });
        const insideExample = h('div', null, [
            insideTitle,
            h('div', { class: 'example-text', text: 'Inside your hours: no answer' })
        ]);
        const partlyText = h('div', { class: 'example-text' });
        const partlyExample = h('div', null, [
            h('div', { class: 'example-title', text: ctx.fmt.minutes(partlyStart) + ' Vendor call' }),
            partlyText
        ]);
        ctx.live(function () {
            const shaded = shadedBlocks(ctx, hours);
            shade.textContent = '';
            shaded.forEach(function (b) {
                const start = Math.max(b.start, from);
                const end = Math.min(b.end, to);
                if (end > start) {
                    shade.appendChild(block('tl-unavailable', start, end - start));
                }
            });
            const partlyShown = partlyVisible(shaded, partlyStart, day.end);
            const insideStart = insidePlace(shaded, day, partlyShown ? partlyStart : day.end);
            partly.hidden = !partlyShown;
            partlyExample.hidden = !partlyShown;
            inside.hidden = insideStart == null;
            insideExample.hidden = insideStart == null;
            if (insideStart != null) {
                inside.style.left = pct(insideStart);
                insideTitle.textContent = ctx.fmt.minutes(insideStart) + ' Planning';
            }
        });
        const drawing = h('div', { class: 'timeline', 'aria-hidden': 'true' }, [
            h('div', { class: 'tl-off' }),
            block('tl-hours', day.start, day.end - day.start),
            shade,
            inside,
            partly,
            outside,
            h('div', { class: 'tl-labels' }, labels)
        ]);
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
                insideExample,
                partlyExample,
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
