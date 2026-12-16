// The Never answer page: people, organizations and title words whose invites are left alone.
(function (root) {
    'use strict';

    const D = root.AhdDom;
    const h = D.h;

    const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
    const EMAIL_NOTE = 'Enter an email address, like name@example.com.';

    const LISTS = [
        {
            field: 'organizers',
            title: 'People',
            text: 'Invites from these email addresses.',
            label: 'Email address',
            placeholder: 'name@example.com',
            wide: true
        },
        {
            field: 'domains',
            title: 'Organizations',
            text: 'Invites from anyone at these email domains. List each subdomain on its own.',
            label: 'Email domain',
            placeholder: 'example.com'
        },
        {
            field: 'titleContains',
            title: 'Titles',
            text: 'Invites whose title contains any of these words.',
            label: 'Word in the title',
            placeholder: 'Word in the title'
        }
    ];

    function render(ctx) {
        return h('div', null, [
            h('h1', { text: 'Never answer' }),
            h('p', { class: 'lead', text: 'Invites that match anything on this page are left alone, whatever the time. Matching ignores upper and lower case.' }),
            h('div', { class: 'grid' }, LISTS.map(function (list) { return listCard(ctx, list); }))
        ]);
    }

    function entries(ctx, field) {
        const allow = ctx.state.doc.allow || {};
        return (allow[field] || []).slice();
    }

    function setEntries(d, field, values) {
        d.allow = d.allow || {};
        d.allow[field] = values;
    }

    function listCard(ctx, list) {
        const path = 'allow.' + list.field;
        const titleId = D.newId('l');
        const textId = titleId + '-text';
        const inputId = titleId + '-input';
        const noteId = titleId + '-note';
        const errorId = titleId + '-error';
        const values = entries(ctx, list.field);
        const inputKey = 'add-' + list.field;
        const note = h('span', { class: 'list-note', id: noteId, 'aria-live': 'polite' });
        const input = h('input', {
            id: inputId,
            type: 'text',
            class: 'input',
            key: inputKey,
            'data-path': path,
            placeholder: list.placeholder,
            autocomplete: 'off',
            spellcheck: 'false',
            'aria-describedby': textId + ' ' + noteId + ' ' + errorId,
            oninput: function () { note.textContent = ''; },
            onkeydown: function (e) {
                if (e.key === 'Enter') {
                    e.preventDefault();
                    add();
                }
            }
        });

        function add() {
            const value = input.value.trim();
            if (value === '') {
                input.focus();
                return;
            }
            if (list.field === 'organizers' && !EMAIL_PATTERN.test(value)) {
                note.textContent = EMAIL_NOTE;
                input.focus();
                return;
            }
            const current = entries(ctx, list.field);
            if (current.some(function (v) { return String(v).toLowerCase() === value.toLowerCase(); })) {
                note.textContent = value + ' is already in the list.';
                return;
            }
            input.value = '';
            ctx.edit(function (d) { setEntries(d, list.field, current.concat([value])); }, { render: true, focus: inputKey, clearErrors: path });
        }

        function remove(index) {
            const current = entries(ctx, list.field);
            current.splice(index, 1);
            const focus = current.length === 0 ? inputKey
                : 'remove-' + list.field + '-' + Math.min(index, current.length - 1);
            ctx.edit(function (d) { setEntries(d, list.field, current); }, { render: true, focus: focus, clearErrors: path });
        }

        return h('section', { class: list.wide ? 'card span-all' : 'card', 'aria-labelledby': titleId }, [
            h('h2', { id: titleId, text: list.title }),
            h('p', { class: 'card-text', id: textId, text: list.text }),
            values.length === 0 ? null : h('ul', { class: 'chips', 'aria-labelledby': titleId }, values.map(function (value, i) {
                return h('li', { class: 'chip' }, [
                    h('span', { text: String(value) }),
                    h('button', {
                        type: 'button',
                        class: 'chip-remove',
                        key: 'remove-' + list.field + '-' + i,
                        'aria-label': 'Remove ' + value,
                        onclick: function () { remove(i); }
                    }, h('span', { 'aria-hidden': 'true', text: '✕' }))
                ]);
            })),
            h('div', { class: 'add-line' }, [
                h('label', { class: 'visually-hidden', for: inputId, text: list.label }),
                input,
                h('button', {
                    type: 'button',
                    class: 'btn outline add-button',
                    key: 'add-button-' + list.field,
                    'aria-label': 'Add ' + list.label.toLowerCase(),
                    onclick: add
                }, 'Add')
            ]),
            note,
            D.errorSlot(path, errorId)
        ]);
    }

    root.AhdViews = root.AhdViews || {};
    root.AhdViews.never = render;
})(window);
