// The Account page: the Outlook account whose invites get answered, its sign-in, what it may do, and the connection values.
(function (root) {
    'use strict';

    const D = root.AhdDom;
    const h = D.h;

    function render(ctx) {
        const a = ctx.state.account;
        const protection = a && a.protection ? ' Your sign-in is saved on this computer and protected by ' + a.protection + '.' : '';
        return h('div', null, [
            h('h1', { text: 'Account' }),
            h('p', { class: 'lead', text: 'The Outlook account whose invites get answered.' + protection }),
            accountCard(ctx),
            h('section', { class: 'card roomy', 'aria-labelledby': 'can-do-title' }, [
                h('h2', { id: 'can-do-title', text: 'What it can do in your account' }),
                h('ul', { class: 'can-do' }, [
                    h('li', { text: 'Read your calendar invites and answer them.' }),
                    h('li', { text: 'Read your working hours and time zone from your Outlook settings.' })
                ]),
                h('p', { class: 'can-not', text: 'It does not read your email or change anything else.' })
            ]),
            connection(ctx)
        ]);
    }

    // The sign-in line: whether it can be used and when the working hours were last read.
    function signInView(ctx, a) {
        if (ctx.state.accountError) {
            return { tone: 'bad', text: 'The saved sign-in can’t be read: ' + ctx.state.accountError, signedIn: false };
        }
        if (!a) {
            return { tone: null, text: 'Reading the saved sign-in…', signedIn: false };
        }
        switch (a.signIn) {
            case 'missing':
                return { tone: null, text: 'Not signed in. Sign in so after-hours decline can read and answer your invites.', signedIn: !!a.signedIn };
            case 'expired':
                return { tone: 'bad', text: 'The sign-in has expired. Sign in again.', signedIn: !!a.signedIn, again: true };
            case 'mismatch':
                return { tone: 'bad', text: 'The saved sign-in was made with another app ID or tenant. Sign in again.', signedIn: !!a.signedIn, again: true };
            default:
                return {
                    tone: 'ok',
                    text: 'Signed in to Outlook.' + (a.hoursReadAtUtc ? ' Working hours read at ' + ctx.fmt.at(a.hoursReadAtUtc) + '.' : ''),
                    signedIn: !!a.signedIn
                };
        }
    }

    function accountCard(ctx) {
        const s = ctx.state;
        const a = s.account;
        const view = signInView(ctx, a);
        const buttons = [];
        if (s.signingIn) {
            buttons.push(D.button({ text: 'Cancel sign-in', key: 'account-sign', onclick: function () { ctx.actions.cancelSignIn(); } }));
        } else {
            const signText = view.again ? 'Sign in again' : view.signedIn ? 'Sign in with another account' : 'Sign in';
            buttons.push(D.button({
                text: signText,
                kind: view.signedIn && !view.again ? 'outline' : 'primary',
                key: 'account-sign',
                disabled: !a && !s.accountError,
                onclick: function () { ctx.actions.signIn(); }
            }));
            if (view.signedIn) {
                buttons.push(D.button({ text: 'Sign out', key: 'account-sign-out', onclick: function () { ctx.actions.signOut(); } }));
            }
        }
        return h('section', { class: 'card roomy account-card', 'aria-labelledby': 'account-title' }, [
            h('div', null, [
                h('div', { class: 'account-title', id: 'account-title', text: a && a.personal ? 'Outlook account' : 'Work account' }),
                a && a.username ? h('div', { class: 'account-user', text: a.username }) : null,
                h('div', {
                    class: 'account-state' + (view.tone ? ' ' + view.tone : ''),
                    text: s.signingIn ? 'Finish signing in with your browser.' : view.text
                })
            ]),
            h('div', { class: 'button-row' }, buttons)
        ]);
    }

    // The app ID and tenant. A value set by an environment variable is shown read-only, with the variable named.
    function connection(ctx) {
        const s = ctx.state;
        const env = (s.account && s.account.connectionEnvironment) || [];
        function field(label, prop, key, placeholder) {
            const set = env.find(function (e) { return e.field === prop; });
            return D.field({
                label: label,
                key: key,
                path: 'connection.' + prop,
                width: 'full',
                placeholder: placeholder,
                readonly: !!set,
                value: set ? set.value : (s.doc.connection || {})[prop],
                note: set ? { text: 'Set on this computer by ' + set.variable + ', so it can’t be changed here.', value: null } : null,
                oninput: set ? null : function (e) {
                    const text = e.target.value;
                    ctx.edit(function (d) {
                        d.connection = d.connection || {};
                        d.connection[prop] = text;
                    }, { clearErrors: 'connection.' + prop });
                }
            });
        }
        return h('section', { class: 'card roomy', 'aria-labelledby': 'connection-title' }, [
            h('h2', { id: 'connection-title', text: 'Connection' }),
            h('p', { class: 'card-text wide', text: 'Your IT admin registers the app in Microsoft Entra and gives you these two values. Personal Outlook.com accounts use "consumers" as the tenant.' }),
            h('div', { class: 'grid' }, [
                field('Application (client) ID', 'microsoftClientId', 'conn-ms-id', '00000000-0000-0000-0000-000000000000'),
                field('Directory (tenant) ID', 'microsoftTenant', 'conn-ms-tenant', 'organizations')
            ])
        ]);
    }

    root.AhdViews = root.AhdViews || {};
    root.AhdViews.account = render;
})(window);
