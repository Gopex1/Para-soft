/* ==========================================================================
   PARALLAX SIGNATURE — interface
   Échange avec le programme par messages (WebView2) :
   - reçoit « state », « result », « toast », « navigate »
   - envoie « ready », « read », « targetZone », « decode », « setSystem »,
     « saveSettings », « hotkeyCapture », « browseLog », etc.
   ========================================================================== */
(() => {
    'use strict';

    const host = window.chrome && window.chrome.webview;
    const send = (type, data = {}) => { if (host) host.postMessage({ type, ...data }); };

    const $ = (s, r = document) => r.querySelector(s);
    const $$ = (s, r = document) => [...r.querySelectorAll(s)];
    const nf = new Intl.NumberFormat('fr-FR');
    const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const KINDS = ['good', 'warn', 'info'];
    const kindOf = (k) => (typeof k === 'number' ? KINDS[k] : String(k || 'info').toLowerCase());
    const timeOf = (iso) => { const d = new Date(iso); return isNaN(d) ? '' : d.toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit' }); };

    let state = null;
    let settingsDirty = false;
    let oreSystem = '';
    let seenRefinery = 0;
    const pending = { read: null, zone: null, refinery: null, value: null, valueZone: null, sos: null, cible: null, soins: null, transport: null, readyYes: null, readyNo: null };
    let joyPending = {};          // boutons de manette modifiés (non encore enregistrés)
    let joyWaiting = null;        // action qui attend un bouton
    let statsData = null;
    let statsPeriod = 'week';

    /* ---------------- navigation ---------------- */
    let curPage = null;
    function go(page) {
        curPage = page;
        $$('.side-link[data-page]').forEach((b) => b.classList.toggle('is-active', b.dataset.page === page));
        if (page !== 'site') $$('.side-link[data-site]').forEach((b) => b.classList.remove('is-active'));
        document.querySelector('.main').classList.toggle('is-site', page === 'site');
        $$('.page').forEach((p) => p.classList.toggle('is-active', p.dataset.page === page));
        $('.main').scrollTop = 0;
        if (page === 'raffinage' && state) { seenRefinery = state.refinery.length; renderBadge(); }
        if (page === 'stats') send('statsLoad');
        send('corpoView', { on: page === 'corpo' });
        if (page === 'alertes') { send('alertsLoad'); renderAlertsPage(); }
        send('raidView', { on: page === 'raid' });
        if (page === 'hud') window.ParallaxHud?.show();
    }
    $$('.side-link[data-page]').forEach((b) => b.addEventListener('click', () => go(b.dataset.page)));

    /* ---------------- rendu général ---------------- */
    function render() {
        if (!state) return;
        const s = state.settings;
        $$('[data-role="read-key"]').forEach((k) => { k.textContent = s.readLabel; });
        $$('[data-role="zone-key"]').forEach((k) => { k.textContent = s.zoneLabel; });
        $$('[data-role="refinery-key"]').forEach((k) => { k.textContent = s.refineryLabel; });
        $$('[data-role="value-key"]').forEach((k) => { k.textContent = s.valueLabel; });
        $('[data-role="consent"]').hidden = s.shareStats === true || s.shareStats === false;
        $('[data-role="share-toggle"]').checked = s.shareStats === true;
        $('[data-role="side-keys"]').innerHTML = `<kbd>${esc(s.readLabel)}</kbd> lire · <kbd>${esc(s.zoneLabel)}</kbd> cibler`;

        const zone = $('[data-role="status-zone"]');
        zone.classList.toggle('is-ok', state.zoneSet);
        zone.classList.toggle('is-warn', !state.zoneSet);
        const zones = state.zones || [];
        $('[data-role="zone-value"]').textContent = zones.length
            ? `${zones.length} zone${zones.length > 1 ? 's' : ''} ciblée${zones.length > 1 ? 's' : ''}` : 'Pas encore ciblée';
        $('[data-role="zone-ships"]').textContent = zones.length
            ? `${zones.join(', ')}. Chaque cockpit affiche la signature ailleurs : ciblez une fois par vaisseau.`
            : 'Ciblez la signature une fois dans chaque vaisseau.';
        $('[data-role="clear-zones"]').hidden = !zones.length;
        zone.querySelector('.btn').textContent = state.currentShip ? `Cibler pour le ${state.currentShip}` : zones.length ? 'Ajouter une zone' : 'Cibler la zone';

        const version = (state.data.version || '').split('-')[0];
        $('[data-role="data-version"]').textContent = version ? `Version ${version}` : 'Copie intégrée';
        $('[data-role="data-count"]').textContent = `${state.data.count} minerais${state.data.updatedAt ? ` · mis à jour le ${state.data.updatedAt}` : ''}`;

        const ocr = $('[data-role="status-ocr"]');
        ocr.classList.toggle('is-ok', state.ocr);
        ocr.classList.toggle('is-warn', !state.ocr);
        $('[data-role="ocr-value"]').textContent = state.ocr ? 'Prêt' : 'Indisponible';
        $('[data-role="ocr-sub"]').textContent = state.ocr ? 'Lecture faite sur votre PC' : 'Ajoutez la langue « English (United States) » à Windows';

        renderAuth();
        renderSystems();
        renderHistory();
        renderOres();
        renderRefinery();
        $('[data-role="elevation-banner"]').hidden = !state.elevation?.mismatch;
        if (!settingsDirty) renderSettings();
        renderTelemetrySettings();
        $$('[data-role="live-toggle"]').forEach((i) => { i.checked = !!state.settings?.shareLive; });
        $$('[data-role="auto-update-toggle"]').forEach((i) => { i.checked = state.settings?.autoUpdate !== false; });
        $$('[data-role="raid-stats-toggle"]').forEach((i) => { i.checked = state.settings?.shareRaidStats === true; i.disabled = state.settings?.shareRaidStats == null; });
        renderAlertsPage();
        $$('[data-role="balance-toggle"]').forEach((i) => { i.checked = !!state.settings?.shareBalance; i.disabled = !state.settings?.shareLive; });
        renderTelemetry(lastTel);
        $('[data-role="app-version"]').textContent = state.appVersion;
        $('[data-role="data-line"]').textContent = `Signatures : données du jeu ${state.data.version || '?'} (Star Citizen Wiki), ${state.data.count} minerais${state.data.updatedAt ? `, mises à jour le ${state.data.updatedAt}` : ', copie intégrée au programme'}.`;
    }

    /* ---------------- connexion ---------------- */
    const GRADES = { membre: 'Membre', officier: 'Officier', direction: 'Direction' };

    /* ---------------- site de la corpo dans la fenêtre ----------------
       Les pages du site s'ouvrent dans un cadre. La première fois, le programme
       demande un ticket de connexion à usage unique (pas de nouvelle connexion Discord) ;
       ensuite le site garde sa propre session. Le menu est relu sur le site. */
    const SITE = 'https://parallax-solutions.org';
    const GRADE_RANK = { membre: 1, officier: 2, direction: 3 };
    // Déjà dans le programme, relié au scanner : pas en double dans le menu
    const SITE_SKIP = new Set(['cassable.html']);
    let siteMenu = window.SITE_MENU || [];
    let siteLogged = false;      // le cadre a déjà une session
    let sitePath = '/espace/index.html';
    let siteWaiting = false;
    const ICON_TAGS = new Set(['path', 'rect', 'circle', 'ellipse', 'line', 'polyline', 'polygon']);
    const ICON_ATTRS = new Set(['d', 'x', 'y', 'width', 'height', 'rx', 'ry', 'cx', 'cy', 'r', 'points', 'x1', 'y1', 'x2', 'y2']);
    // Icône venant du site : seulement des formes simples (aucun script, aucun lien)
    function cleanIcon(markup) {
        const doc = new DOMParser().parseFromString(`<svg xmlns="http://www.w3.org/2000/svg">${markup}</svg>`, 'image/svg+xml');
        return [...doc.documentElement.children].filter((n) => ICON_TAGS.has(n.localName)).map((n) =>
            `<${n.localName} ${[...n.attributes].filter((a) => ICON_ATTRS.has(a.name) && /^[\w\s.,\-]*$/.test(a.value)).map((a) => `${a.name}="${a.value}"`).join(' ')}/>`).join('');
    }
    function siteMenuFromHtml(html) {
        try {
            const doc = new DOMParser().parseFromString(html, 'text/html');
            const groups = [];
            doc.querySelectorAll('.side-label').forEach((label) => {
                const ul = label.nextElementSibling;
                if (!ul || !ul.classList.contains('side-nav')) return;
                const box = label.closest('[data-min-grade]');
                groups.push({
                    label: label.textContent.trim(),
                    minGrade: box ? box.dataset.minGrade : null,
                    links: [...ul.querySelectorAll('a.side-link')].map((a) => ({
                        href: a.getAttribute('href') || '',
                        text: [...a.childNodes].filter((n) => n.nodeType === 3).map((n) => n.textContent).join(' ').replace(/\s+/g, ' ').trim(),
                        icon: a.querySelector('svg')?.innerHTML || ''
                    })).filter((l) => /^[\w\-]+\.html$/.test(l.href) && l.text && !SITE_SKIP.has(l.href))
                });
            });
            if (groups.some((g) => g.links.length)) { siteMenu = groups; renderSiteMenu(); }
        } catch { /* on garde le menu intégré */ }
    }
    function renderSiteMenu() {
        const grade = GRADE_RANK[state?.auth?.grade] || 0;
        const ok = state?.auth?.state === 'ok';
        $('[data-role="site-nav-wrap"]').innerHTML = !ok ? '' : siteMenu
            .filter((g) => !g.minGrade || grade >= (GRADE_RANK[g.minGrade] || 9))
            .map((g) => `<p class="side-section">Site · ${esc(g.label)}</p><nav class="side-nav">${g.links.filter((l) => !SITE_SKIP.has(l.href)).map((l) =>
                `<button class="side-link" type="button" data-site="/espace/${esc(l.href)}"><svg viewBox="0 0 24 24">${cleanIcon(l.icon)}</svg>${esc(l.text)}</button>`).join('')}</nav>`).join('');
        highlightSite();
    }
    function highlightSite() {
        $$('.side-link[data-site]').forEach((b) => b.classList.toggle('is-active', $('.page[data-page="site"]').classList.contains('is-active') && b.dataset.site === sitePath));
    }
    function siteCover(text, retry = false) {
        const cover = $('[data-role="site-cover"]');
        cover.hidden = !text;
        if (text) $('[data-role="site-cover-text"]').textContent = text;
        cover.querySelector('.site-spin').hidden = retry;
        cover.querySelector('[data-action="site-retry"]').hidden = !retry;
    }
    function openSite(path) {
        sitePath = path;
        go('site');
        highlightSite();
        if (!siteLogged) {
            if (!siteWaiting) { siteWaiting = true; send('siteTicket', { next: path }); }
            siteCover('Ouverture du site…');
            return;
        }
        siteCover('Chargement…');
        $('[data-role="site-frame"]').src = SITE + path;
    }
    function siteTicket(p) {
        siteWaiting = false;
        if (!p.ok) { siteCover(`Impossible d’ouvrir le site : ${p.error || 'pas de réponse'}.`, true); return; }
        siteCover('Connexion au site…');
        const hash = new URLSearchParams({ t: p.t, u: p.u || '', next: p.next || sitePath });
        $('[data-role="site-frame"]').src = `${SITE}/app.html#${hash}`;
    }
    $('[data-role="site-frame"]').addEventListener('load', () => setTimeout(() => { if (siteLogged) siteCover(''); }, 150));
    window.addEventListener('message', (e) => {
        if (e.origin !== SITE || e.data?.source !== 'parallax-site') return;
        const d = e.data;
        if (d.type === 'page') {
            siteLogged = true;
            siteCover('');
            if (typeof d.path === 'string' && d.path.startsWith('/')) sitePath = d.path;
            $('[data-role="site-title"]').textContent = String(d.title || 'Site de la corpo').replace(/\s*·\s*Parallax Solutions\s*$/, '');
            highlightSite();
        } else if (d.type === 'login') {
            // Session du site expirée : nouveau ticket, puis retour sur la même page
            siteLogged = false;
            if (!siteWaiting) { siteWaiting = true; send('siteTicket', { next: sitePath }); }
            siteCover('Connexion au site…');
        } else if (d.type === 'binds') {
            // Onglet « Binds » de Mon profil : le site demande, le programme lit/écrit les touches du jeu
            const str = (v) => (typeof v === 'string' ? v.slice(0, 120) : '');
            send('binds', { op: str(d.op), map: str(d.map), action: str(d.action), dev: str(d.dev), input: str(d.input), name: str(d.name) });
        } else if (d.type === 'error') {
            siteLogged = false;
            siteCover('Connexion au site impossible pour le moment.', true);
        }
    });
    document.addEventListener('click', (e) => {
        const b = e.target.closest('.side-link[data-site]');
        if (b) { openSite(b.dataset.site); return; }
        const a = e.target.closest('[data-action^="site-"]');
        if (!a) return;
        const frame = $('[data-role="site-frame"]');
        if (a.dataset.action === 'site-reload') { if (siteLogged) { siteCover('Chargement…'); frame.src = SITE + sitePath; } else openSite(sitePath); }
        else if (a.dataset.action === 'site-back') { try { frame.contentWindow.history.back(); } catch { /* rien */ } }
        else if (a.dataset.action === 'site-external') window.open(SITE + sitePath, '_blank');
        else if (a.dataset.action === 'site-retry') { siteLogged = false; openSite(sitePath); }
    });
    let siteMenuAsked = false;
    function renderAuth() {
        const a = state.auth || { state: 'checking' };
        renderSiteMenu();
        if (a.state === 'ok' && !siteMenuAsked) { siteMenuAsked = true; send('siteMenu'); }
        const ok = a.state === 'ok';
        $('[data-role="gate"]').hidden = ok;
        const account = $('[data-role="account"]');
        account.hidden = !a.name;
        if (a.name) {
            $('[data-role="account-name"]').textContent = a.name;
            $('[data-role="account-grade"]').textContent = GRADES[a.grade] || 'Accès non validé';
            document.querySelectorAll('[data-role="dir-only"]').forEach((el) => { el.hidden = a.grade !== 'direction'; });
            $('[data-role="account-avatar"]').innerHTML = a.avatar
                ? `<img src="${esc(a.avatar)}" alt="">`
                : esc(a.name.charAt(0).toUpperCase());
        }
        if (ok) return;

        const checking = a.state === 'checking' || a.busy;
        const blocked = ['pending', 'refused', 'revoked', 'forbidden'].includes(a.state);
        $('[data-role="gate-title"]').textContent = checking
            ? (a.state === 'checking' ? 'Vérification de votre accès…' : 'Connexion en cours…')
            : blocked ? 'Accès non autorisé' : 'Connexion requise';
        $('[data-role="gate-text"]').textContent = checking
            ? (a.state === 'checking' ? 'Un instant.' : 'Terminez la connexion dans la fenêtre Discord.')
            : blocked
                ? 'Parallax Signature est réservé aux membres de la corporation.'
                : 'Parallax Signature est réservé aux membres de Parallax Solutions. Connectez-vous avec votre compte Discord, comme sur le site.';
        const err = $('[data-role="gate-error"]');
        const message = a.state === 'signed_out' && !a.message?.startsWith('Connectez') ? a.message : (a.state !== 'signed_out' ? a.message : '');
        err.hidden = checking || !message;
        err.textContent = message || '';
        $('[data-role="gate-login"]').hidden = checking;
        $('[data-role="gate-login-text"]').textContent = blocked ? 'Se connecter avec un autre compte' : a.state === 'expired' ? 'Revérifier avec Discord' : 'Se connecter avec Discord';
        $('[data-role="gate-retry"]').hidden = checking || a.state !== 'offline';
        $('[data-role="gate-logout"]').hidden = checking || !a.name;
        $('[data-role="gate-hint"]').hidden = checking || blocked;
    }

    function renderSystems() {
        const current = state.settings.starSystem || '';
        $('[data-role="systems"]').innerHTML = ['', ...state.systems].map((x) =>
            `<button class="chip${current === x ? ' is-on' : ''}" type="button" data-system="${esc(x)}">${esc(x || 'Tous')}</button>`).join('');
    }
    $('[data-role="systems"]').addEventListener('click', (e) => {
        const chip = e.target.closest('[data-system]');
        if (!chip) return;
        send('setSystem', { system: chip.dataset.system });
        decodeManual(false);
    });

    /* ---------------- résultat ---------------- */
    function resultHtml(v, big, image) {
        if (!v) return '';
        return `${image ? `<img class="result-img${big ? '' : ' small'}" src="${esc(image)}" alt="" onerror="this.remove()">` : ''}<p class="result-title">${esc(v.title)}</p>
            <ul class="result-lines">${(v.lines || []).map((l) => `<li>${esc(l)}</li>`).join('')}</ul>
            ${v.note ? `<p class="result-note">${esc(v.note)}</p>` : ''}
            ${big ? `<p class="result-meta">${esc(timeOf(v.at))} · ${v.source === 'manuel' ? 'saisie à la main' : 'lecture en jeu'}</p>` : ''}`;
    }

    function showResult(view, preview, image) {
        const panel = $('[data-role="result"]');
        panel.dataset.kind = kindOf(view.kind);
        $('[data-role="result-body"]').innerHTML = resultHtml(view, true, image);
        const fig = $('[data-role="preview"]');
        fig.hidden = !preview;
        if (preview) $('[data-role="preview-img"]').src = preview;
    }

    function renderHistory() {
        const list = state.history || [];
        $('[data-role="history-count"]').textContent = list.length ? `(${list.length})` : '';
        $('[data-role="history"]').innerHTML = list.length
            ? list.map((h) => `<li>
                    <time>${esc(timeOf(h.at))}</time>
                    <span><strong>${esc(h.title)}</strong><span class="sub">${esc((h.lines || [])[0] || '')}</span></span>
                    <span class="tag ${kindOf(h.kind)}">${h.source === 'manuel' ? 'à la main' : 'en jeu'}</span>
                </li>`).join('')
            : '<li class="empty-row"><span class="empty">Les lectures apparaîtront ici.</span></li>';
    }

    /* ---------------- saisie à la main ---------------- */
    const manual = $('[data-role="manual"]');
    let manualTimer = null;
    function decodeManual(store) {
        const value = manual.value.replace(/\D/g, '');
        if (!value) { $('[data-role="manual-result"]').innerHTML = ''; return; }
        send('decode', { value, store });
    }
    manual.addEventListener('input', () => { clearTimeout(manualTimer); manualTimer = setTimeout(() => decodeManual(false), 120); });
    manual.addEventListener('keydown', (e) => {
        if (e.key === 'Enter') { decodeManual(true); }
        if (e.key === 'Escape') { manual.value = ''; decodeManual(false); }
    });

    /* ---------------- minerais ---------------- */
    function renderOres() {
        const systems = ['', ...state.systems];
        $('[data-role="ore-systems"]').innerHTML = systems.map((x) =>
            `<button class="chip${oreSystem === x ? ' is-on' : ''}" type="button" data-ore-system="${esc(x)}">${esc(x || 'Tous')}</button>`).join('');
        const q = $('[data-role="ore-search"]').value.trim().toLowerCase();
        const debris = { name: 'Débris (salvage)', systems: ['Tous'], signature: 2000 };
        const ores = [...state.data.ores, debris].filter((o) =>
            (!q || o.name.toLowerCase().includes(q)) && (!oreSystem || o === debris || (o.systems || []).includes(oreSystem)));
        $('[data-role="ores"]').innerHTML = ores.length
            ? ores.map((o) => `<tr>
                    <td class="name">${esc(o.name)}</td>
                    <td class="sys">${esc((o.systems || []).join(', '))}</td>
                    ${[1, 2, 3, 4, 5, 6].map((n) => `<td class="num${n > 1 ? ' multi' : ''}">${nf.format(o.signature * n)}</td>`).join('')}
                </tr>`).join('')
            : '<tr><td colspan="8" class="sys">Aucun minerai.</td></tr>';
    }
    $('[data-role="ore-search"]').addEventListener('input', renderOres);
    $('[data-role="ore-systems"]').addEventListener('click', (e) => {
        const chip = e.target.closest('[data-ore-system]');
        if (!chip) return;
        oreSystem = chip.dataset.oreSystem;
        renderOres();
    });


    /* ---------------- télémétrie du jeu ---------------- */
    let lastTel = null;
    function renderTelemetrySettings() {
        const t = state.telemetry;
        if (!t) return;
        $$('[data-tel]').forEach((i) => { i.checked = !!t[i.dataset.tel]; i.disabled = i.dataset.tel !== 'enabled' && !t.enabled; });
        const tag = $('[data-role="tel-tag"]');
        const st = { Connected: ['Activée · connecté', 'good'], WaitingTelemetry: ['Activée · en attente du jeu', 'warn'], BadPassphrase: ['Phrase de passe refusée', 'bad'], WaitingGame: ['Activée · jeu fermé', 'info'], Off: ['Désactivée', ''] }[t.enabled ? t.status : 'Off'];
        tag.textContent = st[0];
        tag.className = `tag ${st[1]}`;
        const folders = (t.folders || []);
        const lines = [];
        if (!folders.length) lines.push('Dossier de Star Citizen introuvable : indiquez le fichier Game.log plus bas (Journal du jeu).');
        else lines.push(`Versions du jeu : ${folders.map((f) => `${f.name} ${f.on ? '(ligne présente)' : '(ligne absente)'}`).join(', ')}.`);
        if (t.enabled && t.status === 'Connected') lines.push(`Flux reçu du jeu sur ${t.endpoint || '127.0.0.1'}.`);
        if (t.enabled && t.status === 'BadPassphrase') lines.push(t.passSource === 'manuelle'
            ? 'Le jeu refuse la phrase de passe saisie : recopiez-la depuis Options > Comms, FOIP, VR & Head Tracking.'
            : t.passSource === 'jeu' ? 'Le jeu refuse la phrase de passe trouvée dans votre profil : recopiez-la depuis le jeu et collez-la ci-dessus.'
            : 'Phrase de passe introuvable dans le profil du jeu : copiez-la depuis Options > Comms, FOIP, VR & Head Tracking et collez-la ci-dessus.');
        else if (t.enabled && t.passSource) lines.push(t.passSource === 'manuelle' ? 'Phrase de passe : celle saisie ici.' : 'Phrase de passe : trouvée dans le profil du jeu.');
        $('[data-role="tel-pass"]').placeholder = t.passManual ? '•••••••• (saisie enregistrée)' : 'Trouvée automatiquement dans le profil du jeu';
        $('[data-role="tel-pass-clear"]').hidden = !t.passManual;
        $('[data-role="tel-pass"]').disabled = !t.enabled;
        if (t.raidShare && t.raids?.length) lines.push(`Position partagée avec : ${t.raids.join(', ')}.`);
        else if (t.raidShare) lines.push('Aucun raid en cours où vous êtes inscrit : rien n’est partagé.');
        $('[data-role="tel-state"]').textContent = lines.join(' ');
        const manual = $('[data-role="tel-manual"]');
        manual.hidden = !(t.enabled && t.failed?.length);
        $('[data-role="tel-folders"]').innerHTML = (t.failed || []).map((f) =>
            `<button class="btn btn-ghost btn-small" type="button" data-open-folder="${esc(f)}">Ouvrir ${esc(f.split(/[\\/]/).pop())}</button>`).join('');
        $('[data-role="tel-badge"]').hidden = !(t.enabled && t.status === 'Connected');
    }
    $$('[data-tel]').forEach((i) => i.addEventListener('change', (e) => send('setTelemetry', { key: e.target.dataset.tel, on: e.target.checked })));
    $('[data-role="tel-pass"]').addEventListener('keydown', (e) => {
        if (e.key !== 'Enter') return;
        e.preventDefault();
        send('setTelemetryPassphrase', { value: e.target.value });
        e.target.value = '';
    });
    document.addEventListener('click', (e) => {
        const b = e.target.closest('[data-open-folder]');
        if (b) send('openGameFolder', { path: b.dataset.openFolder });
    });

    let telTab = 'perso';
    let telView = 'tableau';
    try { const v = localStorage.getItem('parallax-tel-view'); if (['tableau', 'mini', 'jeu'].includes(v)) telView = v; } catch { /* stockage indisponible */ }
    window.addEventListener('parallax-tel-redraw', () => renderTelemetry(lastTel));
    const TCOL = (k) => (state.telemetry?.colors || {})[k] || '#C9CED6';
    const ticon = (key, color, x, y, size) => {
        const d = (state.telemetry?.icons || {})[key];
        if (!d) return '';
        return `<g transform="translate(${x},${y}) scale(${size / 24})"><path d="${esc(d)}" stroke="${color}" stroke-width="2" fill="none" stroke-linecap="round" stroke-linejoin="round"/></g>`;
    };
    function gaugeSvg(c, size) {
        const col = TCOL(c.color);
        const r = size / 2 - 6, cx = size / 2;
        const pt = (deg) => [cx + r * Math.cos(deg * Math.PI / 180), cx + r * Math.sin(deg * Math.PI / 180)];
        const ratio = c.ratio == null ? 0 : Math.max(0, Math.min(1, c.ratio));
        const [x0, y0] = pt(135), [x1, y1] = pt(45), [xe, ye] = pt(135 + 270 * ratio);
        const track = `<path d="M${x0.toFixed(1)} ${y0.toFixed(1)} A${r} ${r} 0 1 1 ${x1.toFixed(1)} ${y1.toFixed(1)}" stroke="#2a2f36" stroke-width="5" fill="none" stroke-linecap="round"/>`;
        const arc = ratio > 0.005 ? `<path d="M${x0.toFixed(1)} ${y0.toFixed(1)} A${r} ${r} 0 ${270 * ratio > 180 ? 1 : 0} 1 ${xe.toFixed(1)} ${ye.toFixed(1)}" stroke="${col}" stroke-width="5" fill="none" stroke-linecap="round"/><circle cx="${xe.toFixed(1)}" cy="${ye.toFixed(1)}" r="3.2" fill="#fff"/>` : '';
        const isz = size * 0.32;
        return `<svg width="${size}" height="${size}" viewBox="0 0 ${size} ${size}" aria-hidden="true">${track}${arc}${ticon(c.icon, col, cx - isz / 2, cx - isz / 2, isz)}</svg>`;
    }
    function ringSvg(c) {
        const col = TCOL(c.color);
        const r = 15, circ = 2 * Math.PI * r;
        const ratio = c.ratio == null ? 0 : Math.max(0, Math.min(1, c.ratio));
        const fill = ratio > 0.005 ? `<circle cx="18" cy="18" r="${r}" stroke="${col}" stroke-width="3" fill="none" stroke-dasharray="${(circ * ratio).toFixed(1)} ${circ.toFixed(1)}" transform="rotate(-90 18 18)" stroke-linecap="round"/>` : '';
        return `<svg width="36" height="36" viewBox="0 0 36 36" aria-hidden="true"><circle cx="18" cy="18" r="${r}" stroke="#2a2f36" stroke-width="3" fill="none"/>${fill}${ticon(c.icon, col, 9, 9, 18)}</svg>`;
    }
    function cardHtml(c, kind, extra = '') {
        const text = c.text == null ? '—' : c.text;
        if (kind === 'cartes' || kind.startsWith('jauge'))
            return `<div class="gcard ${c.text == null ? 'is-empty' : ''} ${extra}" data-card="${esc(c.id)}" title="${esc(c.label)}"><h4>${esc(c.label)}</h4>${gaugeSvg(c, kind === 'cartes' ? 74 : 56)}<b>${esc(text)}</b></div>`;
        return `<div class="mcard ${c.text == null ? 'is-empty' : ''} ${extra}" data-card="${esc(c.id)}" title="${esc(c.label)}">${ringSvg(c)}<div><span>${esc(c.label)}</span><b>${esc(text)}</b></div></div>`;
    }
    const sampleCard = () => ({ id: 'sample', label: 'Santé', icon: 'heart', color: 'g', text: '86 / 100', ratio: 0.86 });

    function renderTelemetry(p) {
        if (!state || !state.telemetry) return;
        const t = state.telemetry;
        const status = t.enabled ? (p?.status || t.status) : 'Off';
        const live = status === 'Connected' && p?.inGame && (p.cards || []).length > 0;
        const badge = $('[data-role="tel-status"]');
        badge.className = `tel-status ${status === 'Connected' ? 'is-live' : ''}`;
        badge.textContent = { Connected: 'Connecté au jeu', WaitingTelemetry: 'En attente du jeu', BadPassphrase: 'Phrase de passe refusée', WaitingGame: 'Jeu fermé', Off: 'Désactivée' }[status] || '';
        $('[data-role="tel-badge"]').hidden = status !== 'Connected';
        $('[data-role="tel-off"]').hidden = t.enabled;
        const wait = $('[data-role="tel-wait"]');
        wait.hidden = !t.enabled || live;
        $('[data-role="tel-live"]').hidden = !live;
        if (t.enabled && !live) {
            const [title, text] = status === 'BadPassphrase'
                ? ['Le jeu refuse la phrase de passe', 'Star Citizen protège sa télémétrie par une phrase de passe. Dans le jeu, ouvrez Options > Comms, FOIP, VR & Head Tracking, copiez la phrase de passe, puis collez-la dans Réglages > Télémétrie du jeu.']
                : status === 'WaitingGame'
                ? ['Star Citizen n’est pas lancé', 'Les données apparaîtront ici dès que vous serez en jeu.']
                : status === 'Connected'
                    ? ['Connecté, en attente des données', 'Le jeu est dans les menus ou en cours de chargement : les cartes apparaîtront une fois en jeu.']
                    : ['En attente de la télémétrie du jeu', 'Le jeu tourne mais n’envoie rien. Si vous venez d’activer la télémétrie, quittez complètement Star Citizen (et le RSI Launcher) puis relancez-le, ou activez « Game Telemetry » dans Options > Comms, FOIP, VR & Head Tracking. Vérifiez aussi dans Réglages que la ligne est bien présente pour la version du jeu que vous utilisez (LIVE ou PTU).'];
            $('[data-role="tel-wait-title"]').textContent = title;
            $('[data-role="tel-wait-text"]').textContent = text;
        }
        if (!live) return;

        const cards = p.cards;
        // Onglets avec le nombre de cartes
        $('[data-role="tel-tabs"]').innerHTML = (t.categories || []).map((c) =>
            `<button type="button" class="${c.id === telTab ? 'on' : ''}" data-tab="${c.id}">${esc(c.label)} <i>${cards.filter((x) => x.cat === c.id).length}</i></button>`).join('');
        $$('[data-view]').forEach((b) => b.classList.toggle('on', b.dataset.view === telView));
        // Vue Tableau : pas d'onglets de catégories (tout est affiché)
        $('[data-role="tel-tabs"]').hidden = telView === 'tableau';

        // Zone de signature choisie selon le vaisseau
        const zoneNote = $('[data-role="t-zone"]');
        if (telTab === 'vaisseau' && p.vehicle && p.shipKey && t.autoZone) {
            const has = (state.zones || []).includes(p.shipKey);
            zoneNote.hidden = false;
            zoneNote.innerHTML = has
                ? `Zone de signature utilisée : <strong>${esc(p.shipKey)}</strong> (choisie automatiquement)`
                : `Pas encore de zone de signature pour le <strong>${esc(p.shipKey)}</strong> : ciblez-la une fois avec <kbd>${esc(state.settings.zoneLabel)}</kbd>.`;
            zoneNote.classList.toggle('warn', !has);
        } else zoneNote.hidden = true;

        const mine = cards.filter((c) => c.cat === telTab);
        const sections = [...new Set(mine.map((c) => c.sec))];
        const overlay = $('[data-role="tel-overlay"]');
        const box = $('[data-role="tel-cards"]');
        if (telView === 'jeu') {
            box.innerHTML = '';
            overlay.hidden = false;
            renderOverlay(t, cards, mine);
            return;
        }
        overlay.hidden = true;
        if (telView === 'tableau' && window.ParallaxHud?.telBoard && p.hud) {
            let mode = 'auto';
            try { mode = localStorage.getItem('parallax-tel-mode') || 'auto'; } catch { /* stockage indisponible */ }
            const onFoot = mode === 'pied' || (mode === 'auto' && !p.vehicle);
            box.innerHTML = window.ParallaxHud.telBoard(p, cards, onFoot ? injuryPanel() : '');
            return;
        }
        box.innerHTML = (telTab === 'perso' ? injuryBlock() : '') + sections.map((sec) =>
            `<p class="sec">${esc(sec)}</p><div class="${telView === 'cartes' ? 'ggrid' : 'mgrid'}">${mine.filter((c) => c.sec === sec).map((c) => cardHtml(c, telView)).join('')}</div>`).join('');
    }

    function renderOverlay(t, cards, mine) {
        const ov = t.overlay || { cards: [], style: 'mini-fond', corner: 'bas-gauche', scale: 100, opacity: 90 };
        const chosen = ov.cards || [];
        $('[data-role="ov-count"]').textContent = `${chosen.length} choisie${chosen.length > 1 ? 's' : ''}`;
        $('[data-role="ov-pick"]').innerHTML = mine.map((c) => {
            const idx = chosen.indexOf(c.id);
            return cardHtml(c, 'mini', idx >= 0 ? 'sel' : 'off').replace('<div class="mcard', `<div data-order="${idx >= 0 ? idx + 1 : ''}" class="mcard pick`);
        }).join('') || '<p class="hint">Aucune carte dans cet onglet pour le moment.</p>';
        $$('[data-style]').forEach((b) => b.classList.toggle('on', b.dataset.style === ov.style));
        $$('[data-pv]').forEach((el) => {
            const kind = el.dataset.pv;
            el.innerHTML = cardHtml(sampleCard(), kind.startsWith('jauge') ? 'jauge' : 'mini', kind.endsWith('transparent') ? 'clear' : '');
        });
        $$('[data-corner]').forEach((b) => b.classList.toggle('is-on', b.dataset.corner === ov.corner));
        const editing = !!ov.editing;
        $('[data-role="ov-place"]').classList.toggle('is-editing', editing);
        $('[data-role="ov-place-text"]').textContent = editing
            ? 'Placement en cours sur l’écran du jeu : faites glisser les cartes, puis validez (ici ou sur l’écran).'
            : ov.placed ? `${ov.placed} carte${ov.placed > 1 ? 's' : ''} placée${ov.placed > 1 ? 's' : ''} librement. Déverrouillez pour les déplacer à nouveau.`
            : 'Déverrouillez les cartes : elles apparaissent sur l’écran du jeu, faites-les glisser à la souris, puis validez pour les verrouiller.';
        $('[data-role="ov-place-start"]').hidden = editing;
        $('[data-role="ov-place-save"]').hidden = !editing;
        $('[data-role="ov-place-cancel"]').hidden = !editing;
        $('[data-role="ov-place-reset"]').hidden = editing || !ov.placed;
        $('[data-role="ov-corner-note"]').textContent = ov.placed ? '(pour les cartes pas encore placées)' : '';
        const scale = $('[data-role="ov-scale"]'), opacity = $('[data-role="ov-opacity"]');
        if (document.activeElement !== scale) scale.value = ov.scale;
        if (document.activeElement !== opacity) opacity.value = ov.opacity;
        $('[data-role="ov-scale-v"]').textContent = `${scale.value} %`;
        $('[data-role="ov-opacity-v"]').textContent = `${opacity.value} %`;
        // Fond des cartes : seulement pour les styles avec fond
        const bg = $('[data-role="ov-bg"]');
        if (document.activeElement !== bg) bg.value = ov.cardBg ?? 100;
        $('[data-role="ov-bg-v"]').textContent = `${bg.value} %`;
        $('[data-role="ov-bg-wrap"]').hidden = ov.style.endsWith('transparent');
        // Corpo en direct en jeu : vignettes ou mode Raid
        $('[data-role="ov-corpo"]').hidden = !chosen.includes('corpo');
        const cMode = ov.corpoMode || 'vignettes';
        $$('[data-corpo-mode]').forEach((b) => b.classList.toggle('is-on', b.dataset.corpoMode === cMode));
        $('[data-role="ov-corpo-cols"]').hidden = cMode !== 'raid';
        $$('[data-corpo-cols]').forEach((b) => b.classList.toggle('is-on', Number(b.dataset.corpoCols) === (ov.corpoCols || 2)));
        $('[data-role="ov-corpo-scale-wrap"]').hidden = cMode === 'raid';
        $('[data-role="ov-corpo-scale-note"]').hidden = cMode === 'raid';
        const cs = $('[data-role="ov-corpo-scale"]');
        if (document.activeElement !== cs) cs.value = ov.corpoScale ?? 130;
        $('[data-role="ov-corpo-scale-v"]').textContent = `${cs.value} %`;
        // Aperçu : les cartes choisies, avec leurs vraies valeurs
        const byId = new Map(cards.map((c) => [c.id, c]));
        const shown = chosen.map((id) => byId.get(id)).filter((c) => c && c.text != null);
        const kind = ov.style.startsWith('jauge') ? 'jauge' : 'mini';
        const pv = $('[data-role="ov-preview"]');
        pv.dataset.corner = ov.corner;
        pv.innerHTML = `<div class="ov-cards ${kind} ${ov.style.endsWith('transparent') ? 'clear' : ''}" style="transform:scale(${(scale.value / 100) * 0.62});opacity:${opacity.value / 100};--ov-bg:${(ov.cardBg ?? 100) / 100}">${shown.map((c) => cardHtml(c, kind)).join('') || '<p class="hint">Choisissez des cartes à gauche.</p>'}</div>`;
        const corner = ov.corner || 'bas-gauche';
        const inner = pv.firstElementChild;
        inner.style.transformOrigin = `${corner.startsWith('haut') ? 'top' : 'bottom'} ${corner.endsWith('droite') ? 'right' : 'left'}`;
    }

    function sendOverlay(patch) {
        const t = state.telemetry;
        t.overlay = { ...(t.overlay || {}), ...patch };
        send('setOverlay', patch);
        renderTelemetry(lastTel);
    }
    document.addEventListener('click', (e) => {
        const tab = e.target.closest('[data-tab]');
        if (tab) { telTab = tab.dataset.tab; renderTelemetry(lastTel); return; }
        const view = e.target.closest('[data-view]');
        if (view) { telView = view.dataset.view; try { localStorage.setItem('parallax-tel-view', telView); } catch { /* stockage indisponible */ } renderTelemetry(lastTel); return; }
        const pick = e.target.closest('[data-role="ov-pick"] .mcard.pick');
        if (pick) {
            const id = pick.dataset.card;
            const list = [...(state.telemetry.overlay?.cards || [])];
            const i = list.indexOf(id);
            if (i >= 0) list.splice(i, 1); else list.push(id);
            sendOverlay({ cards: list });
            return;
        }
        const st = e.target.closest('[data-style]');
        if (st) { sendOverlay({ style: st.dataset.style }); return; }
        const cm = e.target.closest('[data-corpo-mode]');
        if (cm) { sendOverlay({ corpoMode: cm.dataset.corpoMode }); return; }
        const cc = e.target.closest('[data-corpo-cols]');
        if (cc) { sendOverlay({ corpoCols: Number(cc.dataset.corpoCols) }); return; }
        const co = e.target.closest('[data-corner]');
        if (co) sendOverlay({ corner: co.dataset.corner });
    });
    [['ov-scale', 'scale'], ['ov-opacity', 'opacity'], ['ov-bg', 'cardBg'], ['ov-corpo-scale', 'corpoScale']].forEach(([role, key]) => {
        const el = $(`[data-role="${role}"]`);
        el.addEventListener('input', () => { $(`[data-role="${role}-v"]`).textContent = `${el.value} %`; });
        el.addEventListener('change', () => sendOverlay({ [key]: Number(el.value) }));
    });

    /* ---------------- raffinage ---------------- */
    function renderBadge() {
        const n = Math.max(0, (state?.refinery.length || 0) - seenRefinery);
        const badge = $('[data-role="refinery-badge"]');
        badge.hidden = n === 0;
        badge.textContent = String(n);
    }
    function renderRefinery() {
        $('[data-role="refinery-toggle"]').checked = state.settings.refineryAlerts;
        $('[data-role="log-path"]').textContent = state.log.path || 'Non trouvé';
        const st = $('[data-role="log-state"]');
        st.className = `log-state ${state.log.found ? 'ok' : 'bad'}`;
        st.textContent = state.log.found
            ? 'Fichier trouvé : les alertes fonctionnent.'
            : 'Fichier introuvable : indiquez le Game.log du dossier StarCitizen\\LIVE.';
        $('[data-role="refinery"]').innerHTML = state.refinery.length
            ? state.refinery.map((r) => `<li><time>${esc(timeOf(r.at))}</time><span><strong>${esc(r.message)}</strong></span><span class="tag good">terminé</span></li>`).join('')
            : '<li class="empty-row"><span class="empty">Aucune alerte depuis le lancement du programme.</span></li>';
        if ($('.page.is-active')?.dataset.page === 'raffinage') seenRefinery = state.refinery.length;
        renderBadge();
    }
    $('[data-role="refinery-toggle"]').addEventListener('change', (e) => send('saveSettings', { refineryAlerts: e.target.checked }));

    /* ---------------- réglages ---------------- */
    const keyName = (e) => {
        if (/^F\d{1,2}$/.test(e.key)) return e.key;
        if (e.code && /^Numpad(\d|Decimal|Multiply|Add|Subtract|Divide)$/.test(e.code)) {
            const n = e.code.slice(6);
            return `Pavé ${({ Decimal: ',', Multiply: '*', Add: '+', Subtract: '-', Divide: '/' })[n] ?? n}`;
        }
        const names = { ' ': 'Espace', ArrowUp: 'Haut', ArrowDown: 'Bas', ArrowLeft: 'Gauche', ArrowRight: 'Droite', Insert: 'Inser', Delete: 'Suppr', Home: 'Début', End: 'Fin', PageUp: 'Pg préc', PageDown: 'Pg suiv', Pause: 'Pause', ScrollLock: 'Arrêt défil' };
        if (names[e.key]) return names[e.key];
        return e.key.length === 1 ? e.key.toUpperCase() : e.key;
    };
    const labelOf = (key, mods, name) => [mods & 2 ? 'Ctrl' : '', mods & 1 ? 'Alt' : '', mods & 4 ? 'Maj' : '', name].filter(Boolean).join(' + ');

    function renderSettings() {
        const s = state.settings;
        pending.read = { key: s.readKey, mods: s.readModifiers, label: s.readLabel };
        pending.zone = { key: s.zoneKey, mods: s.zoneModifiers, label: s.zoneLabel };
        pending.refinery = { key: s.refineryKey, mods: s.refineryModifiers, label: s.refineryLabel };
        $('[data-key="refinery"]').value = s.refineryLabel;
        pending.value = { key: s.valueKey, mods: s.valueModifiers, label: s.valueLabel };
        pending.valueZone = { key: s.valueZoneKey, mods: s.valueZoneModifiers, label: s.valueZoneLabel };
        $('[data-key="value"]').value = s.valueLabel;
        $('[data-key="valueZone"]').value = s.valueZoneLabel;
        $('[data-role="value-auto"]').checked = s.valueAuto;
        ['sos', 'cible', 'soins', 'transport', 'readyYes', 'readyNo'].forEach((k) => {
            pending[k] = { key: s[`${k}Key`], mods: s[`${k}Modifiers`], label: s[`${k}Label`] };
            $(`[data-key="${k}"]`).value = s[`${k}Label`] || '';
        });
        joyPending = {};
        renderJoy();
        $('[data-role="refine-method"]').innerHTML = (state.refineMethods || []).map((m) =>
            `<option value="${esc(m.name)}"${m.name === s.refineMethod ? ' selected' : ''}>${esc(m.name)} (rendement ≈ ${m.yieldPct} %)</option>`).join('');
        const rz = state.resultZones || [];
        const card = $('[data-role="value-card"]');
        card.classList.toggle('is-set', rz.length > 0);
        $('[data-role="value-title"]').textContent = rz.length
            ? `Panneau localisé pour ${rz.length} vaisseau${rz.length > 1 ? 'x' : ''}` : 'Localisez le panneau RESULTS';
        $('[data-role="value-text"]').textContent = rz.length
            ? `${rz.join(', ')}. Le panneau n’est pas au même endroit dans chaque vaisseau : localisez-le une fois dans chacun.${s.valueAuto ? '' : ' Lecture automatique désactivée (Réglages) : utilisez la touche.'}`
            : 'À faire une fois par vaisseau de minage, pour afficher ce que rapporte chaque caillou scanné une fois raffiné.';
        card.querySelector('.btn').textContent = state.currentShip
            ? `Localiser le panneau pour le ${state.currentShip} (dans 3 s)` : 'Localiser le panneau RESULTS (dans 3 s)';
        $('[data-role="clear-result-zones"]').hidden = !rz.length;
        $$('[data-role="value-zone-key"]').forEach((k) => { k.textContent = s.valueZoneLabel; });
        $('[data-key="read"]').value = s.readLabel;
        $('[data-key="zone"]').value = s.zoneLabel;
        $$('[data-role="position"] button').forEach((b) => b.classList.toggle('is-on', b.dataset.value === s.overlayPosition));
        $('[data-role="seconds"]').value = s.overlaySeconds;
        $('[data-role="seconds-label"]').textContent = `${s.overlaySeconds} s`;
        $('[data-role="start-minimized"]').checked = s.startMinimized;
        $('[data-role="start-with-windows"]').checked = s.startWithWindows;
        $('[data-role="open-on-game"]').checked = s.openOnGameStart;
        $('[data-role="diagnostic"]').checked = s.diagnostic;
    }

    /* ---- boutons de manette ---- */
    function joyLabelOf(which) {
        if (which in joyPending) return joyPending[which]?.label || null;
        return state?.settings?.joy?.[which] || null;
    }
    function renderJoy() {
        $$('[data-joy]').forEach((b) => {
            const which = b.dataset.joy;
            const label = joyLabelOf(which);
            const waiting = joyWaiting === which;
            b.classList.toggle('is-set', !!label);
            b.classList.toggle('is-capturing', waiting);
            $(`[data-joy-label="${which}"]`).textContent = waiting ? 'Appuyez sur un bouton…' : (label || 'Bouton manette…');
            b.title = waiting ? 'Appuyez sur un bouton de votre joystick, HOTAS ou manette (Échap ou clic pour annuler)' : (label || 'Associer un bouton de joystick, HOTAS ou manette');
            $(`[data-joy-clear="${which}"]`).hidden = !label || waiting;
        });
    }
    function stopJoyWait() {
        if (!joyWaiting) return;
        joyWaiting = null;
        send('joyCancel');
        renderJoy();
    }
    $$('[data-joy]').forEach((b) => b.addEventListener('click', () => {
        if (joyWaiting === b.dataset.joy) { stopJoyWait(); return; }
        joyWaiting = b.dataset.joy;
        send('joyCapture', { which: joyWaiting });
        renderJoy();
    }));
    $$('[data-joy-clear]').forEach((b) => b.addEventListener('click', () => {
        joyPending[b.dataset.joyClear] = null;
        settingsDirty = true;
        renderJoy();
    }));
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && joyWaiting) stopJoyWait(); });

    $$('.key-input').forEach((input) => {
        const which = input.dataset.key;
        input.addEventListener('focus', () => { input.classList.add('is-capturing'); input.value = 'Appuyez sur une touche…'; send('hotkeyCapture', { on: true }); });
        input.addEventListener('blur', () => { input.classList.remove('is-capturing'); input.value = pending[which]?.label || ''; send('hotkeyCapture', { on: false }); });
        input.addEventListener('keydown', (e) => {
            e.preventDefault();
            if (['Control', 'Shift', 'Alt', 'Meta'].includes(e.key)) return;
            if (e.key === 'Escape') { input.blur(); return; }
            const mods = (e.ctrlKey ? 2 : 0) | (e.altKey ? 1 : 0) | (e.shiftKey ? 4 : 0);
            // Pavé numérique : même touche quel que soit le Verr. Num (Pavé 7 et pas « Début »)
            const PAD = { Numpad0: 96, Numpad1: 97, Numpad2: 98, Numpad3: 99, Numpad4: 100, Numpad5: 101, Numpad6: 102, Numpad7: 103, Numpad8: 104, Numpad9: 105, NumpadDecimal: 110, NumpadMultiply: 106, NumpadAdd: 107, NumpadSubtract: 109, NumpadDivide: 111 };
            const code = PAD[e.code] ?? e.keyCode;
            if (e.code === 'NumpadEnter') { toast('Entrée du pavé numérique : choisissez une autre touche.', 'error'); input.blur(); return; }
            pending[which] = { key: code, mods, label: labelOf(code, mods, keyName(e)) };
            settingsDirty = true;
            input.blur();
        });
    });
    $('[data-role="position"]').addEventListener('click', (e) => {
        const b = e.target.closest('button[data-value]');
        if (!b) return;
        $$('[data-role="position"] button').forEach((x) => x.classList.toggle('is-on', x === b));
        settingsDirty = true;
    });
    $('[data-role="seconds"]').addEventListener('input', (e) => { $('[data-role="seconds-label"]').textContent = `${e.target.value} s`; settingsDirty = true; });
    $('[data-role="start-minimized"]').addEventListener('change', () => { settingsDirty = true; });
    $('[data-role="start-with-windows"]').addEventListener('change', () => { settingsDirty = true; });
    $('[data-role="open-on-game"]').addEventListener('change', () => { settingsDirty = true; });
    $('[data-role="value-auto"]').addEventListener('change', (e) => send('saveSettings', { valueAuto: e.target.checked }));
    $('[data-role="refine-method"]').addEventListener('change', (e) => send('saveSettings', { refineMethod: e.target.value }));
    // Le mode diagnostic s'applique tout de suite (sans « Enregistrer »)
    $('[data-role="diagnostic"]').addEventListener('change', (e) => send('setDiagnostic', { on: e.target.checked }));

    $('[data-role="settings"]').addEventListener('submit', (e) => {
        e.preventDefault();
        const keys = [pending.read, pending.zone, pending.refinery, pending.value, pending.valueZone, pending.sos, pending.cible, pending.soins, pending.transport, pending.readyYes, pending.readyNo].map((k) => `${k.key}:${k.mods}`);
        if (new Set(keys).size < keys.length) {
            toast('Chaque action doit avoir sa propre touche.', 'error');
            return;
        }
        settingsDirty = false;
        send('saveSettings', {
            readKey: pending.read.key, readModifiers: pending.read.mods,
            zoneKey: pending.zone.key, zoneModifiers: pending.zone.mods,
            refineryKey: pending.refinery.key, refineryModifiers: pending.refinery.mods,
            valueKey: pending.value.key, valueModifiers: pending.value.mods,
            valueZoneKey: pending.valueZone.key, valueZoneModifiers: pending.valueZone.mods,
            sosKey: pending.sos.key, sosModifiers: pending.sos.mods,
            cibleKey: pending.cible.key, cibleModifiers: pending.cible.mods,
            soinsKey: pending.soins.key, soinsModifiers: pending.soins.mods,
            transportKey: pending.transport.key, transportModifiers: pending.transport.mods,
            readyYesKey: pending.readyYes.key, readyYesModifiers: pending.readyYes.mods,
            readyNoKey: pending.readyNo.key, readyNoModifiers: pending.readyNo.mods,
            joy: joyPending,
            overlayPosition: $('[data-role="position"] .is-on')?.dataset.value || 'top',
            overlaySeconds: Number($('[data-role="seconds"]').value),
            startMinimized: $('[data-role="start-minimized"]').checked,
            startWithWindows: $('[data-role="start-with-windows"]').checked,
            openOnGameStart: $('[data-role="open-on-game"]').checked,
            diagnostic: state.settings.diagnostic
        });
    });

    /* ---------------- actions ---------------- */
    const ACTIONS = {
        read: () => send('read'),
        'target-zone': () => send('targetZone'),
        'clear-zones': () => send('clearZones'),
        'clear-history': () => send('clearHistory'),
        'browse-log': () => send('browseLog'),
        'open-diagnostic': () => send('openDiagnostic'),
        'export-diagnostic': () => send('exportDiagnostic'),
        'clear-diagnostic': () => send('clearDiagnostic'),
        'refresh-data': () => send('refreshData'),
        'open-site': () => send('openUrl', { url: 'https://parallax-solutions.org/espace/minage.html' }),
        'check-update': () => send('checkUpdate'),
        'read-refinery': () => send('readRefinery'),
        'target-results': () => send('targetResults'),
        'clear-result-zones': () => send('clearResultZones'),
        'go-scanner': () => go('scanner'),
        'restart-admin': () => send('restartAdmin'),
        'close-modal': () => { $$('.modal-back').forEach((m) => { m.hidden = true; }); },
        'share-on': () => send('setShareStats', { on: true }),
        'share-off': () => send('setShareStats', { on: false }),
        'install-update': () => send('installUpdate'),
        'desktop-shortcut': () => send('desktopShortcut'),
        'extract-fonts': () => send('extractFonts'),
        quit: () => send('quit'),
        login: () => send('login'),
        logout: () => send('logout'),
        'retry-auth': () => send('retryAuth'),
        'tel-enable': () => send('setTelemetry', { key: 'enabled', on: true }),
        'tel-copy': () => send('copyTelemetryLine'),
        'place-cards': () => send('placeCards'),
        'corpo-pick': () => { const p = $('[data-role="corpo-picker"]'); p.hidden = !p.hidden; renderCorpoPicker(); },
        'corpo-reset': () => { state.settings.corpoCards = CORPO_DEFAULT; send('setCorpoCards', { cards: state.settings.corpoCards }); renderCorpoPicker(); renderCorpo(); },
        'place-save': () => send('placeCardsDone', { save: true }),
        'place-cancel': () => send('placeCardsDone', { save: false }),
        'place-reset': () => send('resetCardPositions'),
        'tel-pass-save': () => { const i = $('[data-role="tel-pass"]'); send('setTelemetryPassphrase', { value: i.value }); i.value = ''; },
        'tel-pass-clear': () => send('setTelemetryPassphrase', { value: '' }),
        'go-reglages': () => go('reglages')
    };
    document.addEventListener('click', (e) => {
        const el = e.target.closest('[data-action]');
        if (el && ACTIONS[el.dataset.action]) ACTIONS[el.dataset.action]();
    });

    /* ---------------- raffinage ---------------- */
    const METHOD_LABELS = {
        dinyx: 'Dinyx Solventation', ferron: 'Ferron Exchange', pyrometric: 'Pyrometric Chromalysis',
        thermonatic: 'Thermonatic Deposition', electrostarolysis: 'Electrostarolysis', gaskin: 'Gaskin Process',
        kazen: 'Kazen Winnowing', cormack: 'Cormack Method', xcr: 'XCR Reaction'
    };
    const dateFr = (iso) => { const d = new Date(iso); return isNaN(d) ? '' : d.toLocaleString('fr-FR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }); };
    const num = (v) => { const n = Number(String(v ?? '').replace(/\s/g, '').replace(',', '.')); return Number.isFinite(n) && String(v ?? '').trim() !== '' ? n : null; };
    let saving = false;

    function openRefinery(p) {
        const form = $('[data-role="refinery-form"]');
        const ctx = { commodities: p.commodities || [], terminals: p.terminals || [] };
        const r = window.ParallaxRefinery ? window.ParallaxRefinery.parse(p.texts || [], ctx) : {};
        $('[data-role="refinery-splits"]').innerHTML = (p.splits || []).length
            ? '<option value="">Choisir la sortie…</option>' + p.splits.map((s) =>
                `<option value="${esc(s.id)}">${esc(s.name)}${s.orders ? ` · ${s.orders} ordre${s.orders > 1 ? 's' : ''}` : ''}</option>`).join('')
            : '<option value="">Aucune sortie en cours : créez-la d’abord sur le site</option>';
        if ((p.splits || []).length === 1) form.split.value = p.splits[0].id;
        $('[data-role="refinery-stations"]').innerHTML = '<option value="">Choisir…</option>' + (p.terminals || []).map((t) =>
            `<option value="${esc(t)}">${esc(String(t).split(' - ').pop())}</option>`).join('');
        $('[data-role="refinery-methods"]').innerHTML = '<option value="">—</option>' + Object.entries(METHOD_LABELS).map(([k, v]) =>
            `<option value="${esc(v)}">${esc(v)}</option>`).join('');
        $('[data-role="refinery-materials"]').innerHTML = (p.commodities || []).map((c) => `<option value="${esc(c.name)}">`).join('');
        form.station.value = r.terminal || '';
        form.method.value = r.method ? METHOD_LABELS[r.method] : '';
        form.material.value = r.material?.name || '';
        form.rawScu.value = r.qtyScu ? String(r.qtyScu).replace('.', ',') : '';
        form.yieldPct.value = r.yieldPct ? String(r.yieldPct).replace('.', ',') : '';
        form.cost.value = r.cost ? String(r.cost) : '';
        form.hours.value = r.durationMinutes ? String(Math.floor(r.durationMinutes / 60)) : '';
        form.minutes.value = r.durationMinutes ? String(r.durationMinutes % 60) : '';
        const found = [r.terminal && 'raffinerie', r.method && 'méthode', r.material && 'minerai', r.qtyScu && 'quantité', r.cost && 'coût', r.durationMinutes && 'durée'].filter(Boolean);
        $('[data-role="refinery-found"]').textContent = found.length
            ? `Lu à l’écran : ${found.join(', ')}. Vérifiez et complétez si besoin.`
            : 'Rien n’a pu être lu sur cet écran : complétez à la main, ou relancez la lecture avec l’écran récapitulatif de l’ordre affiché.';
        $('[data-role="refinery-raw"]').textContent = (p.texts || []).map((t, i) => `--- lecture ${i + 1} ---\n${t}`).join('\n\n');
        $('[data-role="refinery-modal"]').hidden = false;
    }

    $('[data-role="refinery-form"]').addEventListener('submit', (e) => {
        e.preventDefault();
        if (saving) return;
        const f = e.currentTarget;
        const duration = (num(f.hours.value) || 0) * 60 + (num(f.minutes.value) || 0);
        if (!f.split.value) return toast('Choisissez la sortie.', 'error');
        if (!f.station.value) return toast('Choisissez la raffinerie.', 'error');
        if (duration < 1) return toast('Indiquez la durée du raffinage.', 'error');
        saving = true;
        send('refinerySave', {
            splitId: f.split.value, station: f.station.value, method: f.method.value, material: f.material.value.trim(),
            rawScu: num(f.rawScu.value), yieldPct: num(f.yieldPct.value), cost: num(f.cost.value), duration
        });
    });

    function openChoose(p) {
        const list = p.candidates && p.candidates.length ? p.candidates : (p.splits || []).map((s) => ({ splitId: s.id, name: s.name, expectedAt: s.gainAvailableAt }));
        $('[data-role="choose-text"]').textContent = p.candidates && p.candidates.length
            ? `« ${p.message} » : plusieurs de vos sorties raffinent à ${p.station}. Laquelle est terminée ?`
            : `« ${p.message} » : aucune de vos sorties n’a d’ordre enregistré à ${p.station}. Choisissez la sortie concernée, ou ignorez.`;
        $('[data-role="choose-list"]').innerHTML = list.length
            ? list.map((c) => `<li><button class="choose" type="button" data-split="${esc(c.splitId)}" data-station="${esc(p.station)}">
                    <strong>${esc(c.name)}</strong>
                    <span>${c.material ? esc(c.material) + ' · ' : ''}${c.expectedAt ? 'fin prévue ' + esc(dateFr(c.expectedAt)) : 'sans heure de fin'}</span>
                </button></li>`).join('')
            : '<li class="empty">Aucune sortie en cours.</li>';
        $('[data-role="choose-modal"]').hidden = false;
        go('raffinage');
    }
    $('[data-role="choose-list"]').addEventListener('click', (e) => {
        const b = e.target.closest('[data-split]');
        if (!b) return;
        send('refineryComplete', { splitId: b.dataset.split, station: b.dataset.station });
    });

    /* ---------------- stats ---------------- */
    const hm = (sec) => { const h = Math.floor(sec / 3600); const m = Math.round((sec % 3600) / 60); return h >= 100 ? `${nf.format(h)} h` : `${h} h ${String(m).padStart(2, '0')}`; };
    // Tuiles : fun stats du site (f) et compteurs du programme (p)
    const KPIS = [
        ['f', 'play_seconds', 'Temps de jeu', hm],
        ['f', 'sessions', 'Sessions'],
        ['f', 'days_played', 'Jours joués'],
        ['f', 'best_streak', 'Plus longue série', (v) => `${nf.format(v)} jour${v > 1 ? 's' : ''}`, 'all'],
        ['f', 'fav_ship_name', 'Vaisseau favori', null, 'all'],
        ['f', 'contracts_ok', 'Contrats réussis'],
        ['f', 'contracts_fail', 'Contrats échoués'],
        ['f', 'quantum', 'Sauts quantiques'],
        ['f', 'ships_destroyed', 'Vaisseaux détruits'],
        ['f', 'ships_lost', 'Vaisseaux perdus'],
        ['f', 'crashes', 'Crashs'],
        ['f', 'deaths', 'Morts'],
        ['f', 'prison', 'Séjours à Klescher'],
        ['f', 'crimestat', 'CrimeStat reçus'],
        ['p', 'missions_accepted', 'Missions acceptées'],
        ['p', 'refinery_orders', 'Raffinages terminés']
    ];
    function renderStats() {
        const data = statsData?.[statsPeriod] || {};
        const fun = (statsPeriod === 'all' ? statsData?.funAll : statsData?.funWeek) || {};
        $('[data-role="kpis"]').innerHTML = KPIS.filter((k) => !k[4] || k[4] === statsPeriod).map(([src, k, label, fmt]) => {
            const raw = src === 'f' ? fun[k] : data[k];
            const text = typeof raw === 'string' ? raw : (fmt ? fmt(Number(raw || 0)) : nf.format(Math.round(Number(raw || 0))));
            return `<article class="kpi"><span class="status-label">${esc(label)}</span><strong>${esc(text || '—')}</strong></article>`;
        }).join('');
        const sync = statsData?.sync;
        const syncEl = $('[data-role="stats-sync"]');
        syncEl.hidden = !sync || !sync.sessions;
        if (sync && sync.sessions) {
            const site = sync.sessions - (sync.from_program || 0);
            const ago = sync.last_import ? Math.max(0, Math.round((Date.now() - new Date(sync.last_import).getTime()) / 60000)) : null;
            syncEl.innerHTML = `<b>Synchronisé avec le site</b> · ${nf.format(sync.sessions)} session${sync.sessions > 1 ? 's' : ''} (${nf.format(site)} importée${site > 1 ? 's' : ''} sur le site, ${nf.format(sync.from_program || 0)} ajoutée${(sync.from_program || 0) > 1 ? 's' : ''} par le programme)`
                + (ago != null ? ` · dernière mise à jour ${ago < 1 ? 'à l’instant' : ago < 60 ? `il y a ${ago} min` : ago < 1440 ? `il y a ${Math.round(ago / 60)} h` : `il y a ${Math.round(ago / 1440)} j`}` : '');
        }
        const bars = (prefix, el) => {
            const rows = Object.entries(data).filter(([k]) => k.startsWith(prefix)).map(([k, v]) => [k.slice(prefix.length), Number(v)]).sort((a, b) => b[1] - a[1]).slice(0, 8);
            const max = Math.max(1, ...rows.map((r) => r[1]));
            $(el).innerHTML = rows.length
                ? rows.map(([name, v]) => `<li><span>${esc(name)}</span><span class="bar"><i style="width:${Math.round((v / max) * 100)}%"></i></span><b>${nf.format(v)}</b></li>`).join('')
                : '<li class="empty">Rien pour l’instant.</li>';
        };
        bars('system:', '[data-role="stat-systems"]');
        bars('ship:', '[data-role="stat-ships"]');
        const share = state?.settings?.shareStats;
        $('[data-role="stats-note"]').textContent = share === true
            ? 'Partagé avec la corpo : chaque session de jeu est ajoutée aux fun stats de votre profil du site (toutes les 5 minutes et à la fermeture du jeu), ainsi que vos anciennes sessions du dossier logbackups.'
            : 'Non partagé : les totaux restent sur votre PC et ne sont pas affichés ici tant que le partage est désactivé.';
    }
    $('[data-role="stats-period"]').addEventListener('click', (e) => {
        const b = e.target.closest('button[data-value]');
        if (!b) return;
        statsPeriod = b.dataset.value;
        $$('[data-role="stats-period"] button').forEach((x) => x.classList.toggle('is-on', x === b));
        renderStats();
    });
    $('[data-role="share-toggle"]').addEventListener('change', (e) => send('setShareStats', { on: e.target.checked }));
    const syncBtn = $('[data-action="sync-stats"]');
    syncBtn.addEventListener('click', () => {
        if (syncBtn.disabled) return;
        syncBtn.disabled = true;
        syncBtn.classList.add('is-busy');
        syncBtn.querySelector('span').textContent = 'Envoi en cours…';
        send('syncStatsNow');
    });
    window.__statsSyncDone = () => {
        syncBtn.disabled = false;
        syncBtn.classList.remove('is-busy');
        syncBtn.querySelector('span').textContent = 'Envoyer mes stats maintenant';
    };

    /* ---------------- corpo en direct ---------------- */
    let corpo = null;
    let corpoFilter = 'jeu';
    // Affichage « Réduit » : une vignette par joueur (pseudo, vaisseau ou à pied, zone, bonhomme, points de vie)
    let corpoView = 'normal';
    try { const v = localStorage.getItem('parallax-corpo-view'); corpoView = ['compact', 'raid'].includes(v) ? v : 'normal'; } catch { /* stockage indisponible */ }
    const fresh = (r, now) => now - new Date(r.updated_at).getTime() < 120000;
    /* ---------------- blessures : bonhomme vu de face (sa droite à gauche de l'image) ---------------- */
    const INJ_ZONES = [['head', 'Tête'], ['torso', 'Torse'], ['rightArm', 'Bras droit'], ['leftArm', 'Bras gauche'], ['rightLeg', 'Jambe droite'], ['leftLeg', 'Jambe gauche']];
    const INJ_COL = { 1: '#E50914', 2: '#F97316', 3: '#FDBA74' };
    const INJ_WORD = { 1: 'grave', 2: 'moyenne', 3: 'légère' };
    // Dégradé (haut, bas) et contour lumineux de chaque état
    const INJ_FILL = { 0: ['#6CF51E', '#1FA300', '#8BFF3C'], 3: ['#FFD3A1', '#FB923C', '#FFE2BF'], 2: ['#FF9A3D', '#C2410C', '#FFB36B'], 1: ['#FF5A5F', '#B0060F', '#FF8A8E'] };
    const INJ_SHAPES = {
        head: 'M56.8 1 52.6 1.8 47.4 3.8 43.2 6.6 39.4 10.2 37.2 13.2 35.2 17 33.8 22 33.4 27.6 33.8 31.2 35.4 36.8 38 41.6 42.4 46.6 47.2 50 52.6 52.2 56.8 53 62 53 66 52.2 71 50.2 75.2 47.4 78.8 43.8 81.4 40 83.8 34.4 84.8 29.2 84.8 24.4 84 19.8 81.8 14.2 79.2 10.4 75.2 6.4 71.6 4 67 2 62.2 1Z',
        torso: 'M31.6 59.6 28.4 62 26.8 63.8 25.2 66.8 24.6 69.6 24.6 151 25.4 153.4 27.8 155.4 29.8 156 88.4 156 91.2 155 93 153 93.6 151.2 93.6 69.8 93.2 67.4 92.2 65 90.8 63 87 59.8 83 57.8 77.2 56.4 71.4 56.4 71.2 56.2 69.6 56.4 66.6 56.4 66.4 56.2 41.2 56.4 37.2 57.2 34.8 58Z',
        leftArm: 'M97 65.2 96.2 65.6 96 66 96.8 69.6 96.8 142.6 97.4 145 98.4 147 100.8 149.6 103 150.8 104.8 151.4 107 151.6 109.8 151 112.4 149.6 114 148 114.8 146.6 116 143.2 116.2 141.6 116.2 99.4 116 99.2 115.8 93.6 115.2 89.2 114 83.8 112.6 80 110.4 75.6 107.4 71.6 103.8 68.2 99.8 65.8Z',
        rightArm: 'M21.2 65 19 65.2 14.8 67.6 10.2 71.8 8.2 74.4 6.4 77.2 4.6 81.2 2.8 87.2 1.8 94.8 1.8 98 1.6 98.2 1.6 141.4 1.8 143 2.4 145.2 4 148 6.4 150.2 9.8 151.4 13.2 151.4 17 149.8 20 146.4 21 144 21.4 141.8 21.4 68.2 22 65.8Z',
        leftLeg: 'M63.8 159.2 62.6 160 62.2 161 62.2 260.6 62.4 261.4 64 264.2 66.4 265.6 67.8 266 71.2 266 71.4 266.2 72.2 266 90 266 90.2 266.2 95 266 97.6 265 99.2 263.4 100.2 261.6 100.4 258.4 100 256.8 98 253.2 95.2 250.4 92.2 248.2 91 246.8 91 160.8 90.6 160 89.4 159.2Z',
        rightLeg: 'M29 159.2 28.2 159.6 27.4 160.8 27.4 246.8 26.8 247.6 22.2 251.2 20 253.6 18 257.6 17.8 260.8 18.2 262.2 19 263.6 20.6 265 23 266 26 266 26.2 266.2 27.8 266 51 266 53.6 265 55.2 263.6 56.2 261.8 56.6 259.8 56.6 255 56.4 254.8 56.4 251.2 56.6 251 56.4 249.6 56.6 247.8 56.6 243.4 56.4 243.2 56.4 237.4 56.6 237.2 56.6 234.6 56.4 234.4 56.6 234.2 56.6 230.2 56.4 230 56.4 226 56.6 225.8 56.6 223.8 56.4 223.6 56.6 222.6 56.6 217.6 56.4 217.4 56.4 212.8 56.6 212.6 56.6 200.8 56.4 200.6 56.4 198.4 56.6 198.2 56.6 188 56.4 187.8 56.6 163 56.4 162.8 56.4 160.6 55.6 159.6 54.8 159.2Z'
    };
    let injFigN = 0;
    // zones : { leftArm: 2, ... } (niveau de soin : 1 grave, 2 moyenne, 3 légère)
    function injuryFig(zones, width = 70) {
        const z = zones || {};
        const id = `injf${++injFigN}`;
        const used = [...new Set(INJ_ZONES.map(([k]) => (INJ_FILL[z[k]] ? z[k] : 0)))];
        const defs = used.map((t) => `<linearGradient id="${id}-${t}" x1="0" y1="0" x2="0.35" y2="1"><stop offset="0" stop-color="${INJ_FILL[t][0]}"/><stop offset="1" stop-color="${INJ_FILL[t][1]}"/></linearGradient>`).join('');
        return `<svg class="inj-fig" viewBox="-4 -4 128 276" width="${width}" aria-hidden="true"><defs>${defs}</defs>${INJ_ZONES.map(([k]) => {
            const t = INJ_FILL[z[k]] ? z[k] : 0;
            return `<path d="${INJ_SHAPES[k]}" fill="url(#${id}-${t})" stroke="${INJ_FILL[t][2]}" stroke-width="2.2" stroke-linejoin="round"/>`;
        }).join('')}</svg>`;
    }
    function injuryList(zones) {
        const hurt = INJ_ZONES.filter(([k]) => zones && zones[k]).sort((a, b) => zones[a[0]] - zones[b[0]]);
        return hurt.length
            ? hurt.map(([k, label]) => `<div><b style="color:${INJ_COL[zones[k]]}">T${zones[k]}</b> ${label}</div>`).join('')
            : '<div class="inj-ok">Aucune</div>';
    }

    // Bloc « Blessures » de l'onglet Personnage
    function injuryBlock() {
        const inj = state?.injuries;
        if (!inj || !inj.available) return '';
        const z = Object.fromEntries(Object.entries(inj.zones || {}).map(([k, v]) => [k, v.t]));
        const tiles = INJ_ZONES.map(([k, label]) => {
            const t = z[k];
            const at = t && inj.zones[k].at ? new Date(inj.zones[k].at).toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit' }) : '';
            return `<div class="ztile"><span>${label}</span>${t
                ? `<div><b style="color:${INJ_COL[t]}">T${t}</b> · ${INJ_WORD[t]}${at ? ` <small>· depuis ${at}</small>` : ''}</div><button type="button" class="link" data-heal="${k}">Soigné</button>`
                : '<b class="inj-ok">Sain</b>'}</div>`;
        }).join('');
        const any = Object.keys(z).length > 0;
        return `<p class="sec">Blessures</p><div class="injbox">${injuryFig(z, 92)}<div><div class="zgrid">${tiles}</div>
            <p class="hint">${any ? 'Une zone redevient saine après un soin au lit médical, et tout redevient sain quand vous réapparaissez après une mort (télémétrie activée). Un soin au medgun n’est pas noté par le jeu : cliquez alors sur « Soigné ». ' : ''}Lu dans le journal du jeu, en anglais comme en français.</p>
            ${Object.keys(z).length > 1 ? '<button type="button" class="link" data-heal="*">Tout marquer comme soigné</button>' : ''}</div></div>`;
    }
    // Même chose, au style du tableau (la silhouette du tableau montre déjà les zones)
    function injuryPanel() {
        const inj = state?.injuries;
        if (!inj || !inj.available) return '';
        const z = Object.fromEntries(Object.entries(inj.zones || {}).map(([k, v]) => [k, v.t]));
        const rows = INJ_ZONES.map(([k, label]) => {
            const t = z[k];
            const at = t && inj.zones[k].at ? new Date(inj.zones[k].at).toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit' }) : '';
            return `<div class="tb-inj"><span>${label}${t && at ? `<small>depuis ${at}</small>` : ''}</span>${t
                ? `<b style="color:${INJ_COL[t]}">T${t} · ${INJ_WORD[t]}</b><button type="button" class="link-btn" data-heal="${k}">Soigné</button>`
                : '<b class="inj-ok">Sain</b><i></i>'}</div>`;
        }).join('');
        const n = Object.keys(z).length;
        return `<article class="panel hd-card tb-injp"><h2 class="hd-ct">Blessures ${n > 1 ? '<button type="button" class="link-btn" data-heal="*">Tout soigné</button>' : ''}</h2>${rows}
            <p class="hint">${n ? 'Un soin au medgun n’est pas noté par le jeu : cliquez sur « Soigné ». ' : ''}Lu dans le journal du jeu.</p></article>`;
    }
    document.addEventListener('click', (e) => {
        const b = e.target.closest('[data-heal]');
        if (!b) return;
        send('clearInjury', b.dataset.heal === '*' ? {} : { zone: b.dataset.heal });
    });

    function corpoStatus(r, now) {
        if (!r.online || !fresh(r, now)) return ['Hors ligne', 'off2'];
        if (r.in_game) return ['En jeu', 'on2'];
        if (r.menu) return ['Menus', 'menu2'];
        return ['En ligne', 'menu2'];
    }
    const ago = (iso, now) => {
        const m = Math.round((now - new Date(iso).getTime()) / 60000);
        return m < 1 ? 'à l’instant' : m < 60 ? `il y a ${m} min` : m < 1440 ? `il y a ${Math.round(m / 60)} h` : `il y a ${Math.round(m / 1440)} j`;
    };
    // Infos affichées sous chaque membre dans Corpo en direct (choisies par chacun ; n'ont aucun effet sur l'overlay en jeu)
    const CORPO_DEFAULT = ['hydrogene', 'carb_q', 'leurres', 'brouilleurs', 'solde', 'medpens', 'medgun'];
    // Infos propres à Corpo en direct (lues dans le journal du jeu, pas dans la télémétrie)
    const CORPO_EXTRA = [
        { id: 'medpens', cat: 'perso', section: 'Soins', label: 'Medpens', icon: 'heart', color: 'g' },
        { id: 'medgun', cat: 'perso', section: 'Soins', label: 'Medgun', icon: 'heart', color: 'g' }
    ];
    const CQT = { arret: 'Moteur coupé', pret: 'Prêt', chargement: 'Alignement', saut: 'En saut', refroidissement: 'Refroid.' };
    function renderCorpo() {
        if (!corpo) return;
        const lead = $('[data-role="corpo-lead"]');
        if (lead) lead.textContent = corpo.live
            ? 'Les membres qui ont Parallax Signature lancé et qui partagent leur état. En direct : chaque changement arrive tout de suite.'
            : 'Les membres qui ont Parallax Signature lancé et qui partagent leur état. Mis à jour toutes les 15 secondes (relais en direct injoignable).';
        $('[data-role="corpo-live"]')?.toggleAttribute('hidden', !corpo.live);
        const now = Date.now();
        const rows = (corpo.rows || []).map((r) => ({ ...r, st: corpoStatus(r, now) }));
        const playing = rows.filter((r) => r.st[0] === 'En jeu');
        $('[data-role="cf-jeu"]').textContent = playing.length;
        $('[data-role="cf-tous"]').textContent = rows.length;
        const badge = $('[data-role="corpo-badge"]');
        badge.hidden = !playing.length;
        badge.textContent = playing.length;
        $$('[data-cf]').forEach((b) => b.classList.toggle('on', b.dataset.cf === corpoFilter));
        const order = { 'En jeu': 0, Menus: 1, 'En ligne': 2, 'Hors ligne': 3 };
        const list = (corpoFilter === 'jeu' ? playing : rows).sort((a, b) => order[a.st[0]] - order[b.st[0]] || (a.profiles?.pseudo || '').localeCompare(b.profiles?.pseudo || '', 'fr'));
        const compact = corpoView !== 'normal';
        $$('[data-cv]').forEach((b) => b.classList.toggle('on', b.dataset.cv === corpoView));
        $('[data-role="corpo-list"]').classList.toggle('compact', corpoView === 'compact');
        $('[data-role="corpo-list"]').classList.toggle('raid', corpoView === 'raid');
        // Choix des infos : seulement pour le tableau de bord
        $('[data-role="corpo-pick-btn"]').hidden = corpoView !== 'normal';
        if (corpoView !== 'normal') $('[data-role="corpo-picker"]').hidden = true;
        $('[data-role="corpo-list"]').classList.toggle('board', corpoView === 'normal' || corpoView === 'compact');
        $('[data-role="corpo-list"]').classList.toggle('compact', false);
        if (corpoView === 'normal') {
            // Tableau de bord : membres en jeu (cartes détaillées), puis les autres en liste simple si « Tous »
            const others = corpoFilter === 'tous' ? list.filter((r) => r.st[0] !== 'En jeu') : [];
            $('[data-role="corpo-list"]').innerHTML = window.ParallaxHud.board(rows, corpo.mine, corpo.me, state?.settings?.corpoCards || CORPO_DEFAULT)
                + (others.length ? `<section class="lb-group lb-off"><h3>Hors jeu <span>${others.length}</span></h3><div class="lb-offlist">${others.map((r) => compactMate(r, now)).join('')}</div></section>` : '');
            return;
        }
        if (corpoView === 'raid') { $('[data-role="corpo-list"]').innerHTML = list.length ? list.map((r) => raidFrame(r)).join('') : `<p class="hint">${corpoFilter === 'jeu' ? 'Personne n’est en jeu en ce moment.' : 'Aucun membre ne partage son état pour l’instant.'}</p>`; return; }
        if (corpoView === 'compact') {
            // Réduit : même tableau de bord, en cartes plus petites
            const others = corpoFilter === 'tous' ? list.filter((r) => r.st[0] !== 'En jeu') : [];
            $('[data-role="corpo-list"]').innerHTML = window.ParallaxHud.board(rows, corpo.mine, corpo.me, [], true)
                + (others.length ? `<section class="lb-group lb-off"><h3>Hors jeu <span>${others.length}</span></h3><div class="lb-offlist">${others.map((r) => compactMate(r, now)).join('')}</div></section>` : '');
            return;
        }
        if (compact) { $('[data-role="corpo-list"]').innerHTML = list.length ? list.map((r) => compactMate(r, now)).join('') : `<p class="hint">${corpoFilter === 'jeu' ? 'Personne n’est en jeu en ce moment.' : 'Aucun membre ne partage son état pour l’instant.'}</p>`; return; }
        $('[data-role="corpo-list"]').innerHTML = list.length ? list.map((r) => {
            const name = r.profiles?.pseudo || 'Membre';
            const av = r.profiles?.avatar_url ? `<img class="av" src="${esc(r.profiles.avatar_url)}" alt="">` : `<span class="av">${esc(name[0] || '?')}</span>`;
            const live = r.st[0] === 'En jeu';
            const line1 = !live ? (r.st[0] === 'Hors ligne' ? `Vu ${ago(r.updated_at, now)}` : r.st[0] === 'Menus' ? 'Dans les menus du jeu' : r.telemetry ? 'Programme lancé' : 'Programme lancé, télémétrie désactivée')
                : r.ship ? `${r.ship}${r.qt_state === 'saut' && r.qt_destination ? ` · En saut → ${r.qt_destination}` : ''}` : ({ 1: 'À pied', 2: 'En EVA', 3: 'Assis' }[r.locomotion] || 'En jeu');
            const line2 = live ? [r.location, r.system].filter(Boolean).filter((x, i, a) => a.indexOf(x) === i).join(', ') : '';
            const chosen = state?.settings?.corpoCards || CORPO_DEFAULT;
            const picked = live && r.cards ? chosen.filter((id) => id !== 'blessures').map((id) => r.cards[id] && { id, label: r.cards[id].l, icon: r.cards[id].i, color: r.cards[id].c, text: r.cards[id].t, ratio: r.cards[id].r }).filter(Boolean) : null;
            const g = (id, label, icon, color, v, text) => v == null ? '' : cardHtml({ id, label, icon, color: v < 0.25 ? 'r' : v < 0.5 ? 'o' : color, text: text ?? `${Math.round(v * 100)} %`, ratio: v }, 'mini');
            const cards = !live ? '' : picked ? picked.map((c) => cardHtml(c, 'mini')).join('') : r.ship
                ? g('h', 'Santé', 'heart', 'g', r.health, r.health != null ? `${Math.round(r.health * 100)}` : null)
                  + g('c', 'Coque', 'hull', 'g', r.hull) + (r.qt_state ? cardHtml({ id: 'q', label: 'Saut Q.', icon: 'qt', color: r.qt_state === 'pret' ? 'g' : r.qt_state === 'saut' ? 'b' : 'o', text: CQT[r.qt_state] || r.qt_state, ratio: r.qt_state === 'pret' || r.qt_state === 'saut' ? 1 : 0.5 }, 'mini') : g('s', 'Boucliers', 'shield', 'b', r.shield))
                : g('h', 'Santé', 'heart', 'g', r.health, r.health != null ? `${Math.round(r.health * 100)}` : null)
                  + g('f', 'Faim', 'food', 'o', r.hunger, r.hunger != null ? `${Math.round(r.hunger * 100)}` : null)
                  + g('t', 'Soif', 'drop', 'b', r.thirst, r.thirst != null ? `${Math.round(r.thirst * 100)}` : null);
            // Cadre selon la santé : orange sous 50 %, orange foncé sous 20 %, rouge si mort
            const hp = live ? r.health : null;
            const dead = hp != null && hp <= 0.001;
            const hpCls = hp == null ? '' : dead ? 'hp-dead' : hp < 0.2 ? 'hp-crit' : hp < 0.5 ? 'hp-low' : '';
            const pill = dead ? '<span class="st2 dead2">Mort</span>' : `<span class="st2 ${r.st[1]}">${r.st[0]}</span>`;
            const GRADES = { membre: 'Membre', officier: 'Officier', direction: 'Direction' };
            const bz = live && r.cards?.blessures ? (r.cards.blessures.z || {}) : null;
            const fig = bz ? `<div class="fig">${injuryFig(bz)}<small>Blessures</small><div class="inj">${injuryList(bz)}</div></div>` : '';
            return `<article class="mate ${r.st[0] === 'Hors ligne' ? 'off' : ''} ${hpCls} ${fig ? 'has-fig' : ''}"><div class="info">
                <div class="mh">${av}<div><strong>${esc(name)}</strong><small>${esc(GRADES[r.profiles?.grade] || r.profiles?.grade || '')}</small></div>${pill}</div>
                <div class="loc">${esc(line1)}${line2 ? `<br><span>${esc(line2)}</span>` : ''}</div>
                ${cards ? `<div class="mrow">${cards}</div>` : ''}
            </div>${fig}</article>`;
        }).join('') : `<p class="hint">${corpoFilter === 'jeu' ? 'Personne n’est en jeu en ce moment.' : 'Aucun membre ne partage son état pour l’instant.'}</p>`;
    }
    // Mode Raid : pseudo en gras, vie en fond, badge de la blessure la plus grave, mini-bonhomme
    const TIER_COL = { 1: '#FF3B42', 2: '#FF8A1F', 3: '#FFC86B' };
    function miniBody(z) {
        const c = (k) => (!z ? 'rgba(255,255,255,.1)' : z[k] ? TIER_COL[z[k]] : 'rgba(255,255,255,.3)');
        return `<svg class="rd-body" viewBox="0 0 14 22" aria-hidden="true"><circle cx="7" cy="3" r="2.6" fill="${c('head')}"/><rect x="4.2" y="6.4" width="5.6" height="7.2" rx="1.2" fill="${c('torso')}"/><rect x="1.2" y="6.6" width="2.3" height="6.6" rx="1.1" fill="${c('rightArm')}"/><rect x="10.5" y="6.6" width="2.3" height="6.6" rx="1.1" fill="${c('leftArm')}"/><rect x="4.3" y="14.3" width="2.4" height="7.2" rx="1.1" fill="${c('rightLeg')}"/><rect x="7.3" y="14.3" width="2.4" height="7.2" rx="1.1" fill="${c('leftLeg')}"/></svg>`;
    }
    function raidFrame(r) {
        const name = r.profiles?.pseudo || 'Membre';
        const live = r.st[0] === 'En jeu';
        const hp = live ? r.health : null;
        const dead = hp != null && hp <= 0.001;
        const col = hp == null ? '#6b7280' : dead ? '#E50914' : hp < 0.2 ? '#F97316' : hp < 0.5 ? '#F5A524' : '#3DD68C';
        const z = live && r.cards?.blessures ? (r.cards.blessures.z || {}) : null;
        const tiers = z ? Object.values(z).filter((t) => TIER_COL[t]) : [];
        const worst = tiers.length ? Math.min(...tiers) : 0;
        const cls = !live ? 'off' : dead ? 'dead' : hp < 0.2 ? 'crit' : hp < 0.5 ? 'low' : '';
        return `<div class="rd ${cls}" title="${esc(name)}${live && r.ship ? ` · ${esc(r.ship)}` : ''}">
            <i class="rd-fill" style="width:${hp == null || dead ? 0 : Math.max(0, Math.min(100, hp * 100))}%;background:${col}"></i>
            <b class="rd-name">${esc(name)}</b>
            ${worst && !dead ? `<span class="rd-tx t${worst}">T${worst}</span>` : ''}
            <span class="rd-hp">${!live ? (r.st[0] === 'Hors ligne' ? 'hors ligne' : '—') : dead ? 'MORT' : hp == null ? '' : Math.round(hp * 100)}</span>
            ${miniBody(z)}
        </div>`;
    }
    // Absence déclarée par le membre sur le site (Mon profil)
    function awayLabel(p) {
        if (!p?.absent_from || !p?.absent_to) return null;
        const today = new Date().toISOString().slice(0, 10);
        if (p.absent_to < today) return null;
        const f = (d) => new Date(d + 'T12:00:00').toLocaleDateString('fr-FR', { day: 'numeric', month: 'long' });
        return p.absent_from <= today ? `Absent jusqu'au ${f(p.absent_to)}` : `Absent du ${f(p.absent_from)} au ${f(p.absent_to)}`;
    }
    function compactMate(r, now) {
        const name = r.profiles?.pseudo || 'Membre';
        const live = r.st[0] === 'En jeu';
        const away = !live ? awayLabel(r.profiles) : null;
        const what = away ? away : !live ? (r.st[0] === 'Hors ligne' ? `Vu ${ago(r.updated_at, now)}` : r.st[0] === 'Menus' ? 'Dans les menus' : 'Programme lancé')
            : r.ship ? r.ship : ({ 1: 'À pied', 2: 'En EVA', 3: 'Assis' }[r.locomotion] || 'En jeu');
        const where = live ? [r.location, r.system].filter(Boolean).filter((x, i, a) => a.indexOf(x) === i).join(', ') : '';
        const hp = live ? r.health : null;
        const dead = hp != null && hp <= 0.001;
        const hpCls = hp == null ? '' : dead ? 'hp-dead' : hp < 0.2 ? 'hp-crit' : hp < 0.5 ? 'hp-low' : '';
        const bz = live && r.cards?.blessures ? (r.cards.blessures.z || {}) : null;
        const fig = live ? `<div class="cm-fig${bz ? '' : ' unk'}" title="${bz ? 'Blessures' : 'Blessures non partagées'}">${injuryFig(bz || {}, 44)}</div>` : '';
        const hurt = bz ? INJ_ZONES.filter(([k]) => bz[k]).map(([k]) => bz[k]) : [];
        const worst = hurt.length ? Math.min(...hurt) : 0;
        const hpCol = hp == null ? '' : dead ? '#E50914' : hp < 0.2 ? '#F97316' : hp < 0.5 ? '#F5A524' : '#4ADE80';
        const bar = hp == null ? '' : `<div class="cm-hp"><span class="cm-bar"><i style="width:${Math.max(0, Math.min(100, hp * 100))}%;background:${hpCol}"></i></span><b style="color:${hpCol}">${dead ? 'Mort' : `${Math.round(hp * 100)} PV`}</b></div>`;
        return `<article class="cmate ${r.st[0] === 'Hors ligne' ? 'off' : ''} ${away ? 'away' : ''} ${hpCls}" title="${esc(name)}${away && r.profiles?.absent_note ? ` · ${esc(r.profiles.absent_note)}` : ''}">
            <strong class="cm-name">${esc(name)}</strong>
            <span class="cm-what">${esc(what)}</span>
            ${where ? `<span class="cm-where">${esc(where)}</span>` : ''}
            ${fig}
            ${!live ? '' : worst ? `<span class="cm-inj" style="color:${INJ_COL[worst]}">T${worst} · ${hurt.length} zone${hurt.length > 1 ? 's' : ''}</span>` : `<span class="cm-inj ${bz ? 'inj-ok' : 'muted'}">${bz ? 'Aucune blessure' : 'Blessures ?'}</span>`}
            ${bar}
        </article>`;
    }
    document.addEventListener('click', (e) => {
        const v = e.target.closest('[data-cv]');
        if (v) {
            corpoView = v.dataset.cv;
            try { localStorage.setItem('parallax-corpo-view', corpoView); } catch { /* stockage indisponible */ }
            if (corpoView === 'compact') $('[data-role="corpo-picker"]').hidden = true;
            renderCorpo();
            return;
        }
        const b = e.target.closest('[data-cf]');
        if (b) { corpoFilter = b.dataset.cf; renderCorpo(); return; }
        const tab = e.target.closest('[data-cptab]');
        if (tab) { cpTab = tab.dataset.cptab; renderCorpoPicker(); return; }
        const card = e.target.closest('[data-role="cp-grid"] .mcard.pick');
        if (card) {
            const list = [...(state.settings.corpoCards || CORPO_DEFAULT)];
            const i = list.indexOf(card.dataset.card);
            if (i >= 0) list.splice(i, 1);
            else if (list.length < 12) list.push(card.dataset.card);
            else { toast('12 cartes au maximum.', 'error'); return; }
            state.settings.corpoCards = list;
            send('setCorpoCards', { cards: list });
            renderCorpoPicker();
            renderCorpo();
        }
    });

    // Choix des cartes affichées pour chaque membre
    let cpTab = 'perso';
    function renderCorpoPicker() {
        const box = $('[data-role="corpo-picker"]');
        if (box.hidden || !state?.telemetry) return;
        const t = state.telemetry;
        const chosen = state.settings.corpoCards || CORPO_DEFAULT;
        $('[data-role="cp-count"]').textContent = `${chosen.length} / 12`;
        $('[data-role="cp-tabs"]').innerHTML = (t.categories || []).filter((c) => c.id !== 'corpo').map((c) =>
            `<button type="button" class="${c.id === cpTab ? 'on' : ''}" data-cptab="${c.id}">${esc(c.label)}</button>`).join('');
        // Exemple de valeur : la mienne si je suis en jeu
        const mine = new Map((lastTel?.cards || []).map((c) => [c.id, c]));
        $('[data-role="cp-grid"]').innerHTML = [...(t.catalog || []), ...CORPO_EXTRA].filter((c) => c.cat === cpTab).map((c) => {
            const idx = chosen.indexOf(c.id);
            const v = mine.get(c.id);
            return cardHtml({ ...c, text: v?.text ?? '—', ratio: v?.ratio ?? null, color: v?.color || c.color }, 'mini', idx >= 0 ? 'sel' : 'off')
                .replace('<div class="mcard', `<div data-order="${idx >= 0 ? idx + 1 : ''}" class="mcard pick`);
        }).join('');
    }
    $$('[data-role="live-toggle"]').forEach((i) => i.addEventListener('change', (e) => send('setShareLive', { on: e.target.checked })));
    $$('[data-role="auto-update-toggle"]').forEach((i) => i.addEventListener('change', (e) => send('setAutoUpdate', { on: e.target.checked })));
    $$('[data-role="raid-stats-toggle"]').forEach((i) => i.addEventListener('change', (e) => send('setRaidStats', { on: e.target.checked })));
    $$('[data-role="balance-toggle"]').forEach((i) => i.addEventListener('change', (e) => send('setShareBalance', { on: e.target.checked })));
    // Liste de la corpo relue seulement quand la page Corpo est affichée
    setInterval(() => {
        if (curPage === 'corpo' && !document.hidden && state?.auth?.state === 'ok') send('corpoLoad');
    }, 15000);

    /* ---------------- mises à jour ---------------- */
    function renderUpdate(u) {
        const available = u.state === 'available' || u.state === 'downloading';
        const pct = Math.round((u.progress || 0) * 100);
        const banner = $('[data-role="update-banner"]');
        banner.hidden = !(available || (u.state === 'error' && u.banner));
        banner.classList.toggle('is-error', u.state === 'error');
        $('[data-role="update-title"]').textContent = u.state === 'error'
            ? 'Mise à jour'
            : u.state === 'downloading' ? `Téléchargement de la version ${u.version}…` : `Nouvelle version ${u.version} disponible`;
        $('[data-role="update-sub"]').textContent = u.state === 'error' ? u.error : u.state === 'downloading' ? `${pct} %` : (u.autoNote || `Vous avez la version ${u.current}.`);
        $$('[data-action="install-update"]').forEach((b) => { b.hidden = u.state !== 'available'; });
        [$('[data-role="update-progress"]'), $('[data-role="update-progress-2"]')].forEach((bar) => {
            bar.hidden = u.state !== 'downloading';
            bar.firstElementChild.style.width = `${pct}%`;
        });
        $('[data-role="update-status"]').textContent = {
            idle: `Version installée : ${u.current}.`,
            checking: 'Recherche en cours…',
            none: `Vous avez la dernière version (${u.current}).`,
            available: `La version ${u.version} est disponible (vous avez la ${u.current}).${u.autoNote ? ' ' + u.autoNote : ''}`,
            downloading: `Téléchargement de la version ${u.version} : ${pct} %`,
            error: u.error || 'Erreur.'
        }[u.state] || '';
        const notes = $('[data-role="update-notes"]');
        notes.hidden = !(available && u.notes);
        notes.textContent = u.notes || '';
    }

    /* ---------------- notification ---------------- */
    let toastTimer = null;
    function toast(text, kind = 'info') {
        const t = $('[data-role="toast"]');
        t.className = `toast ${kind}`;
        t.textContent = text;
        t.hidden = false;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => { t.hidden = true; }, 3800);
    }

    /* ---------------- Alertes : SOS, marqueurs, ordres et messages d'officiers ---------------- */
    let alertsData = { feed: [], live: false, officer: false, raids: [], me: null };
    let alertSeen = 0;
    const AL_LABEL = { sos: 'SOS', cible: 'Cible', soins: 'Soins', transport: 'Transport', ordre: 'Ordre', message: 'Message' };
    function alertAgo(iso) {
        const s = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 1000));
        return s < 60 ? `il y a ${s} s` : s < 3600 ? `il y a ${Math.round(s / 60)} min` : `il y a ${Math.round(s / 3600)} h`;
    }
    function alertDetail(a) {
        if (a.kind === 'ordre') return [a.title, a.text].filter(Boolean).join(' · ') + (a.raid ? ` (${a.raid})` : '');
        if (a.kind === 'message') return a.text || '';
        return [a.ship, a.location || a.system].filter(Boolean).join(' · ') || 'lieu inconnu';
    }
    function renderAlertsPage() {
        const d = alertsData || {};
        const s = state?.settings || {};
        $$('[data-role="alerts-toggle"]').forEach((i) => { i.checked = s.alertsInGame !== false; });
        const vol = $('[data-role="call-volume"]');
        if (vol && document.activeElement !== vol) { vol.value = s.callVolume ?? 20; $('[data-role="call-volume-label"]').textContent = `${vol.value} %`; }
        const hv = $('[data-role="helmet-volume"]');
        if (hv && document.activeElement !== hv) { hv.value = s.helmetVolume ?? 100; $('[data-role="helmet-volume-label"]').textContent = `${hv.value} %`; }
        const sosv = $('[data-role="sos-volume"]');
        if (sosv && document.activeElement !== sosv) { sosv.value = s.sosVolume ?? 20; $('[data-role="sos-volume-label"]').textContent = `${sosv.value} %`; }
        ['sos', 'cible', 'soins', 'transport'].forEach((k) => { const el = $(`[data-role="al-key-${k}"]`); if (el) el.textContent = s[`${k}Label`] || ''; });
        $('[data-role="al-offline"]').hidden = !!d.live;
        $$('[data-alert]').forEach((b) => { b.disabled = !d.live; });
        // Boutons de la page Alertes seulement : ceux de la page Raid suivent l'état du raid (renderRaid)
        $$('.al-send:not([data-action^="rp-"])').forEach((b) => { b.disabled = !d.live; });
        const feed = d.feed || [];
        $('[data-role="al-feed"]').innerHTML = feed.length
            ? feed.slice(0, 12).map((a) => `<div class="al-item"><span class="al-tag ${esc(a.kind)}">${esc(AL_LABEL[a.kind] || a.kind)}</span><b>${esc(a.pseudo || '')}</b><span class="d">${esc(alertDetail(a))}</span><span class="w">${alertAgo(a.at)}</span></div>`).join('')
            : '<p class="hint">Aucune alerte pour le moment.</p>';
        const off = $('[data-role="al-officer"]');
        off.hidden = !d.officer;
        if (d.officer) {
            const sel = $('[data-role="al-to"]');
            const keep = sel.value;
            sel.innerHTML = '<option value="">Tous les membres en jeu</option>' + (d.raids || []).map((r) => `<option value="${esc(r.id)}">Participants de « ${esc(r.title)} » (${r.count})</option>`).join('');
            if ([...sel.options].some((o) => o.value === keep)) sel.value = keep;
            const mine = feed.filter((a) => a.from === d.me && (a.kind === 'ordre' || a.kind === 'message'));
            $('[data-role="al-sent-hint"]').textContent = mine.length ? `Dernier envoi : ${AL_LABEL[mine[0].kind].toLowerCase()} ${alertAgo(mine[0].at)}.` : '';
        }
        // Pastille : nouvelles alertes depuis la dernière visite de la page
        const fresh = feed.filter((a) => a.from !== d.me).length - alertSeen;
        const badge = $('[data-role="alert-badge"]');
        if (curPage === 'alertes') alertSeen = feed.filter((a) => a.from !== d.me).length;
        badge.hidden = curPage === 'alertes' || fresh <= 0;
        badge.textContent = fresh > 0 ? fresh : '';
    }
    $$('[data-alert]').forEach((b) => b.addEventListener('click', () => send('sendAlert', { kind: b.dataset.alert })));
    $$('[data-role="alerts-toggle"]').forEach((i) => i.addEventListener('change', (e) => send('setAlertsInGame', { on: e.target.checked })));
    $('[data-role="call-volume"]').addEventListener('input', (e) => { $('[data-role="call-volume-label"]').textContent = `${e.target.value} %`; });
    $('[data-role="call-volume"]').addEventListener('change', (e) => {
        if (state?.settings) state.settings.callVolume = Number(e.target.value);   // gardé tout de suite, sans attendre le programme
        send('setCallVolume', { value: Number(e.target.value) });
    });
    $('[data-role="sos-volume"]').addEventListener('input', (e) => { $('[data-role="sos-volume-label"]').textContent = `${e.target.value} %`; });
    $('[data-role="sos-volume"]').addEventListener('change', (e) => {
        if (state?.settings) state.settings.sosVolume = Number(e.target.value);
        send('setSosVolume', { value: Number(e.target.value) });
    });
    $('[data-role="helmet-volume"]').addEventListener('input', (e) => { $('[data-role="helmet-volume-label"]').textContent = `${e.target.value} %`; });
    $('[data-role="helmet-volume"]').addEventListener('change', (e) => {
        if (state?.settings) state.settings.helmetVolume = Number(e.target.value);
        send('setHelmetVolume', { value: Number(e.target.value) });
    });
    $('[data-action="test-helmet-sound"]').addEventListener('click', () => {
        if (state?.settings) state.settings.helmetVolume = Number($('[data-role="helmet-volume"]').value);
        send('setHelmetVolume', { value: Number($('[data-role="helmet-volume"]').value), test: true });
    });
    $('[data-action="test-sos-sound"]').addEventListener('click', () => send('setSosVolume', { value: Number($('[data-role="sos-volume"]').value), test: true }));
    $('[data-action="test-call-sound"]').addEventListener('click', () => {
        if (state?.settings) state.settings.callVolume = Number($('[data-role="call-volume"]').value);
        send('setCallVolume', { value: Number($('[data-role="call-volume"]').value), test: true });
    });
    $('[data-role="al-presets"]').addEventListener('click', (e) => {
        const b = e.target.closest('[data-preset]');
        if (!b) return;
        $$('[data-preset]').forEach((x) => x.classList.toggle('on', x === b));
    });
    const alTarget = () => {
        const id = $('[data-role="al-to"]').value;
        const r = (alertsData.raids || []).find((x) => x.id === id);
        return r ? { raid: r.title, raid_id: r.id, to: r.members } : {};
    };
    $('[data-action="send-order"]').addEventListener('click', () => {
        const preset = $('[data-preset].on')?.dataset.preset || 'regroupement';
        send('sendAlert', { kind: 'ordre', preset, text: $('[data-role="al-order-text"]').value.trim(), ttl: Number($('[data-role="al-ttl"]').value), ...alTarget() });
    });
    $('[data-action="send-message"]').addEventListener('click', () => {
        const text = $('[data-role="al-msg"]').value.trim();
        if (!text) { toast('Écrivez un message.', 'error'); return; }
        send('sendAlert', { kind: 'message', text, ttl: Number($('[data-role="al-ttl"]').value), ...alTarget() });
        $('[data-role="al-msg"]').value = '';
    });
    setInterval(() => { if (curPage === 'alertes') renderAlertsPage(); }, 5000);

    /* ---------------- Raid en cours : opération, équipages par vaisseau, journal ---------------- */
    let raidData = { raids: [] };
    let raidSel = null;
    const raidPrev = {};      // raid -> { membre: en jeu ? } pour noter arrivées et départs
    const raidLocal = {};     // raid -> entrées locales du journal
    const PHASES = ['Préparation', 'Trajet', 'Objectif', 'Combat', 'Repli', 'Retour'];
    const FRESH = 120000;
    const LOG_LABEL = { appel: 'Appel', pret: 'Prêt', pas_pret: 'Pas prêt', debut: 'Début', pause: 'Pause', reprise: 'Reprise', phase: 'Phase', fin: 'Fin', sos: 'SOS', cible: 'Cible', soins: 'Soins', transport: 'Transport', ordre: 'Ordre', message: 'Message', arrivee: 'Arrivée', depart: 'Départ' };
    function opClock(op) {
        if (!op?.started_at) return { text: '00:00:00', paused: false };
        const end = op.ended_at ? new Date(op.ended_at).getTime() : op.paused_at ? new Date(op.paused_at).getTime() : Date.now();
        const ms = Math.max(0, end - new Date(op.started_at).getTime() - (op.paused_ms || 0));
        const t = Math.floor(ms / 1000);
        return { text: `${String(Math.floor(t / 3600)).padStart(2, '0')}:${String(Math.floor(t / 60) % 60).padStart(2, '0')}:${String(t % 60).padStart(2, '0')}`, paused: !!op.paused_at };
    }
    function raidGroups(raid) {
        const rows = new Map((raid.rows || []).map((r) => [r.profile_id, r]));
        const groups = new Map();
        for (const m of raid.members || []) {
            const r = rows.get(m.id);
            const fresh = r && r.in_game && Date.now() - new Date(r.updated_at).getTime() < FRESH;
            let key, kind;
            if (!fresh) { key = '~off'; kind = 'off'; }
            else if (r.ship) { key = `s:${r.ship}|${r.location || ''}`; kind = 'ship'; }
            else { key = `p:${r.location || ''}`; kind = 'foot'; }
            if (!groups.has(key)) groups.set(key, { key, kind, lead: r, members: [] });
            const g = groups.get(key);
            // Le vaisseau affiché est celui du membre le plus touché (coque la plus basse)
            if (kind === 'ship' && (r.hull ?? 1) < (g.lead?.hull ?? 1)) g.lead = r;
            g.members.push({ m, r: fresh ? r : null });
        }
        const fireOf = (g) => g.kind === 'ship' && g.members.some((x) => x.r && window.ParallaxHud.underFire(x.r));
        return [...groups.values()].sort((a, b) => (a.kind === 'off') - (b.kind === 'off') || fireOf(b) - fireOf(a) || a.key.localeCompare(b.key, 'fr'));
    }
    function trackArrivals(raid) {
        const now = new Set((raid.rows || []).filter((r) => r.in_game && Date.now() - new Date(r.updated_at).getTime() < FRESH).map((r) => r.profile_id));
        const prev = raidPrev[raid.id];
        const log = (raidLocal[raid.id] ||= []);
        if (prev) {
            for (const m of raid.members || []) {
                if (now.has(m.id) && !prev.has(m.id)) log.push({ at: new Date().toISOString(), kind: 'arrivee', text: `${m.pseudo} est en jeu`, by: null });
                if (!now.has(m.id) && prev.has(m.id)) log.push({ at: new Date().toISOString(), kind: 'depart', text: `${m.pseudo} a quitté le jeu`, by: null });
            }
            if (log.length > 40) log.splice(0, log.length - 40);
        }
        raidPrev[raid.id] = now;
    }
    function renderRaid() {
        const root = $('[data-role="raid-root"]');
        if (document.activeElement?.matches?.('[data-role="op-phase"]')) return;   // liste de phases ouverte : on ne la referme pas
        const raids = raidData.raids || [];
        const badge = $('[data-role="raid-badge"]');
        const running = raids.filter((r) => r.op && r.op.started_at && !r.op.ended_at);
        badge.hidden = !running.length; badge.textContent = running.length ? '●' : '';
        if (!raidData.live || !raids.length) $('[data-role="rp-orders"]').hidden = true;
        if (!raidData.live) { root.innerHTML = '<div class="page-head"><div><p class="eyebrow">Corpo en direct</p><h1>Raid en cours</h1></div></div><p class="al-warn">Relais de la corpo injoignable : le raid en direct reprendra dès qu’il répond.</p>'; return; }
        if (!raids.length) { root.innerHTML = '<div class="page-head"><div><p class="eyebrow">Corpo en direct</p><h1>Raid en cours</h1><p class="lead">Aucune sortie en cours où vous êtes inscrit. La page s’active 30 minutes avant le début d’une sortie (présent ou peut-être).</p></div></div>'; return; }
        raids.forEach(trackArrivals);
        if (!raids.some((r) => r.id === raidSel)) raidSel = (running[0] || raids[0]).id;
        const raid = raids.find((r) => r.id === raidSel);
        const op = raid.op;
        const clock = opClock(op);
        const groups = raidGroups(raid);
        const inGame = (raid.members || []).filter((m) => (raid.rows || []).some((r) => r.profile_id === m.id && r.in_game && Date.now() - new Date(r.updated_at).getTime() < FRESH)).length;
        const rowsLive = (raid.rows || []).filter((r) => r.in_game);
        const fireN = groups.filter((g) => g.kind === 'ship' && g.members.some((x) => x.r && window.ParallaxHud.underFire(x.r))).length;
        const dead = rowsLive.filter((r) => r.health != null && r.health <= 0.001).length;
        const hurt = rowsLive.filter((r) => Object.values(r.cards?.blessures?.z || {}).some((t) => t >= 1 && t <= 3) && !(r.health != null && r.health <= 0.001)).length;
        const lastOrder = (alertsData.feed || []).find((a) => a.kind === 'ordre' && (a.raid_id === raid.id || a.raid === raid.title));
        const leader = (raid.members || []).find((m) => m.id === raid.leader_id);
        const sub = [raid.mission_type, raid.star_system, raid.meeting_point ? `Rendez-vous ${raid.meeting_point}` : '', leader ? `chef : ${leader.pseudo}` : ''].filter(Boolean).map(esc).join(' · ');
        const pct = (v) => (v == null ? '—' : `${Math.round(v * 100)} %`);
        const hpCol = (v) => (v == null ? '#858A91' : v <= 0.001 ? '#FF3B42' : v < 0.5 ? '#F5A524' : '#3DD68C');
        const bar = (label, v, col) => `<div class="lb-bar"><span>${label}</span><i><b style="width:${Math.round(Math.max(0, Math.min(1, v ?? 0)) * 100)}%;background:${col}"></b></i><em>${pct(v)}</em></div>`;
        const ships = groups.map((g) => {
            const crew = g.members.map(({ m, r }) => {
                const hp = r?.health;
                const label = !r ? 'hors jeu' : hp != null && hp <= 0.001 ? 'MORT' : pct(hp);
                return `<div class="rp-m"><span class="dot" style="background:${r ? hpCol(hp) : '#555'}"></span><b>${esc(m.pseudo)}${m.id === raid.leader_id ? ' ★' : ''}</b><span class="role">${esc(m.seat || m.role || '')}</span><span class="hp" style="color:${r ? hpCol(hp) : '#858A91'}">${label}</span></div>`;
            }).join('');
            if (g.kind === 'off') return `<article class="rp-ship off"><div><div class="rp-sh"><b>Hors jeu</b><span class="lb-chip">${g.members.length}</span></div><div class="rp-crew">${crew}</div></div></article>`;
            const r = g.lead;
            if (g.kind === 'foot') return `<article class="rp-ship foot"><div><div class="rp-sh"><b>À pied</b><span class="lb-chip green">${g.members.length}</span></div><div class="rp-loc">${esc([r.location, r.system].filter(Boolean).join(' · '))}</div><div class="rp-crew">${crew}</div></div></article>`;
            const v = window.ParallaxHud.shipVis(r);
            const chip = v.fire ? '<span class="lb-chip red blink">Sous le feu</span>' : r.qt_state === 'saut' ? '<span class="lb-chip blue">En saut</span>' : '<span class="lb-chip blue">En vol</span>';
            const loc = r.qt_state === 'saut' && r.qt_destination ? `→ ${r.qt_destination}` : [r.location, r.system].filter(Boolean).join(' · ');
            return `<article class="rp-ship ${v.fire ? 'fire' : ''}"><div class="rp-vis">${v.svg}</div><div>
              <div class="rp-sh"><b>${esc(r.ship)}</b>${chip}</div><div class="rp-loc">${esc(loc)}</div>
              ${v.fire ? `<div class="rp-fire">TIRS : ${esc(v.where.toUpperCase())}</div>` : ''}
              ${bar('Coque', r.hull, hpCol(r.hull))}${bar('Boucliers', r.shield, '#328BFF')}
              <div class="rp-crew">${crew}</div></div></article>`;
        }).join('');
        const log = [...(op?.log || []), ...(raidLocal[raid.id] || [])].sort((a, b) => b.at.localeCompare(a.at)).slice(0, 25);
        const can = raid.can_control;
        const call = op?.call;
        $('[data-role="rp-orders"]').hidden = !can;
        $$('[data-action^="rp-send"]').forEach((b) => { b.disabled = false; });
        const lead = !can ? '' : !op?.started_at || op.ended_at
            ? `<div class="rp-lead"><button class="btn btn-primary" type="button" data-op="start">${op?.ended_at ? 'Relancer l’opération' : 'Lancer l’opération'}</button><button class="btn btn-ghost" type="button" data-op="call">${call ? 'Refaire l’appel' : 'Appel'}</button></div>`
            : `<div class="rp-lead"><button class="btn btn-ghost" type="button" data-op="call">${call ? 'Refaire l’appel' : 'Appel'}</button><button class="btn btn-ghost" type="button" data-op="${op.paused_at ? 'resume' : 'pause'}">${op.paused_at ? 'Relancer le chrono' : 'Mettre le chrono en pause'}</button>
                <select class="input" data-role="op-phase">${PHASES.map((p) => `<option${p === op.phase ? ' selected' : ''}>${p}</option>`).join('')}</select>
                <button class="btn btn-ghost danger" type="button" data-op="end">Terminer l’opération</button></div>`;
        // Appel : qui est prêt
        const callBlock = call ? (() => {
            const ans = call.answers || {};
            const n = (raid.members || []).length, yes = Object.values(ans).filter((a) => a.a === 'pret').length, no = Object.values(ans).filter((a) => a.a === 'pas_pret').length;
            return `<div class="rp-call"><h3>Appel · ${yes} prêt${yes > 1 ? 's' : ''}, ${no} pas prêt${no > 1 ? 's' : ''}, ${n - yes - no} sans réponse<span>par ${esc(call.by || '')} · ${alertAgo(call.at)}</span></h3>
              <div class="rp-call-list">${(raid.members || []).map((m) => { const a = ans[m.id]?.a; return `<span class="rp-ans ${a || 'wait'}">${a === 'pret' ? '✓ ' : a === 'pas_pret' ? '✕ ' : '… '}${esc(m.pseudo)}</span>`; }).join('')}</div></div>`;
        })() : '';
        root.innerHTML = `
          ${raids.length > 1 ? `<div class="rp-tabs">${raids.map((r) => `<button type="button" data-raid-tab="${esc(r.id)}" class="${r.id === raid.id ? 'on' : ''}">${esc(r.title)}${r.op?.started_at && !r.op.ended_at ? ' ●' : ''}</button>`).join('')}</div>` : ''}
          <div class="rp-head">
            <div><h1>${esc(raid.title)}</h1><div class="sub">${sub}</div></div>
            <div class="rp-timer ${clock.paused ? 'paused' : ''}" data-role="op-clock"><small>${!op?.started_at ? 'Pas encore lancée' : op.ended_at ? 'Opération terminée' : clock.paused ? 'Chrono en pause' : `En cours · ${esc(op.phase || '')}`}</small>${clock.text}</div>
            <div class="rp-kpis"><div class="rp-k"><b>${inGame}/${(raid.members || []).length}</b><span>en jeu</span></div><div class="rp-k ${fireN ? 'r' : ''}"><b>${fireN}</b><span>sous le feu</span></div><div class="rp-k ${hurt ? 'o' : ''}"><b>${hurt}</b><span>blessés</span></div><div class="rp-k ${dead ? 'd' : ''}"><b>${dead}</b><span>morts</span></div></div>
          </div>
          ${lastOrder ? `<div class="rp-order"><i>⚑</i><b>${esc(lastOrder.title || 'Ordre')}${lastOrder.text ? ' — ' + esc(lastOrder.text) : ''}</b><span>ordre de ${esc(lastOrder.pseudo)} · ${alertAgo(lastOrder.at)}</span></div>` : ''}
          <div class="rp-body"><div><div class="rp-ships">${ships}</div>${lead}${callBlock}</div>
            <div class="rp-feed"><h3>Journal de l’opération</h3>${log.length ? log.map((e) => `<div class="rp-fi"><span class="al-tag ${esc(e.kind)}">${esc(LOG_LABEL[e.kind] || e.kind)}</span><span class="t">${e.by ? `<b>${esc(e.by)}</b> · ` : ''}${esc(e.text || '')}</span><span class="w">${alertAgo(e.at)}</span></div>`).join('') : '<p class="hint">Rien pour l’instant.</p>'}</div>
          </div>`;
    }
    $('[data-role="raid-root"]').addEventListener('click', (e) => {
        const t = e.target.closest('[data-raid-tab]');
        if (t) { raidSel = t.dataset.raidTab; renderRaid(); return; }
        const b = e.target.closest('[data-op]');
        if (b) {
            if (b.dataset.op === 'end' && !confirm('Terminer l’opération pour tous les participants ?')) return;
            send('raidOp', { raid: raidSel, action: b.dataset.op });
            return;
        }
        if (e.target.closest('[data-go-alerts]')) $('[data-role="rp-orders"]').scrollIntoView({ behavior: 'smooth', block: 'start' });
    });
    $$('[data-call-answer]').forEach((b) => b.addEventListener('click', () => {
        $('[data-role="call-modal"]').hidden = true;
        send('raidOp', { action: 'answer', answer: b.dataset.callAnswer });
    }));
    // Ordres et messages de la page Raid : toujours vers les participants de la sortie affichée
    $('[data-role="rp-presets"]').addEventListener('click', (e) => {
        const b = e.target.closest('[data-rp-preset]');
        if (b) $$('[data-rp-preset]').forEach((x) => x.classList.toggle('on', x === b));
    });
    const rpTarget = () => {
        const raid = (raidData.raids || []).find((r) => r.id === raidSel);
        return raid ? { raid: raid.title, raid_id: raid.id, to: (raid.members || []).map((m) => m.id) } : null;
    };
    $('[data-action="rp-send-order"]').addEventListener('click', () => {
        const t = rpTarget();
        if (!t) { toast('Aucune sortie sélectionnée.', 'error'); return; }
        send('sendAlert', { kind: 'ordre', preset: $('[data-rp-preset].on')?.dataset.rpPreset || 'regroupement', text: $('[data-role="rp-order-text"]').value.trim(), ttl: Number($('[data-role="rp-ttl"]').value), ...t });
    });
    $('[data-action="rp-send-message"]').addEventListener('click', () => {
        const t = rpTarget();
        const text = $('[data-role="rp-msg"]').value.trim();
        if (!t) { toast('Aucune sortie sélectionnée.', 'error'); return; }
        if (!text) { toast('Écrivez un message.', 'error'); return; }
        send('sendAlert', { kind: 'message', text, ttl: Number($('[data-role="rp-ttl"]').value), ...t });
        $('[data-role="rp-msg"]').value = '';
    });
    $('[data-role="raid-root"]').addEventListener('change', (e) => {
        if (e.target.matches('[data-role="op-phase"]')) send('raidOp', { raid: raidSel, action: 'phase', phase: e.target.value });
    });
    // Le chrono avance tout seul entre deux mises à jour
    setInterval(() => {
        if (curPage !== 'raid') return;
        const raid = (raidData.raids || []).find((r) => r.id === raidSel);
        const el = $('[data-role="op-clock"]');
        if (raid?.op?.started_at && el) el.lastChild.textContent = opClock(raid.op).text;
    }, 1000);

    /* ---------------- messages du programme ---------------- */
    function receive(msg) {
        if (!msg || !msg.type) return;
        const p = msg.payload || {};
        if (msg.type === 'state') {
            state = p; render(); window.ParallaxHud?.injuries(p.injuries);
        }
        else if (msg.type === 'result') {
            if (p.store && p.view && p.view.source !== 'manuel') showResult(p.view, p.preview, p.image);
            if (!p.view) { $('[data-role="manual-result"]').innerHTML = ''; }
            else if (p.view.source === 'manuel') {
                $('[data-role="manual-result"]').innerHTML = resultHtml(p.view, false, p.image);
                if (p.store) { manual.value = ''; toast('Ajouté à l’historique.', 'success'); }
            }
        }
        else if (msg.type === 'toast') toast(p.text, p.kind);

        else if (msg.type === 'telemetry') { lastTel = p; renderTelemetry(p); window.ParallaxHud?.telemetry(p); }
        else if (msg.type === 'update') renderUpdate(p);
        else if (msg.type === 'alerts') { alertsData = p; renderAlertsPage(); }
        else if (msg.type === 'raid') { raidData = p; renderRaid(); }
        else if (msg.type === 'callPrompt') {
            $('[data-role="call-title"]').textContent = 'Êtes-vous prêt ?';
            $('[data-role="call-sub"]').textContent = `${p.by} fait l’appel pour « ${p.title} ».`;
            $('[data-role="call-keys"]').textContent = `En jeu : ${p.yes} pour prêt, ${p.no} pour pas prêt.`;
            $('[data-role="call-modal"]').hidden = false;
        }
        else if (msg.type === 'callDone') $('[data-role="call-modal"]').hidden = true;
        else if (msg.type === 'refineryCapture') openRefinery(p);
        else if (msg.type === 'refinerySaved') { if (p.ok) $('[data-role="refinery-modal"]').hidden = true; saving = false; }
        else if (msg.type === 'refineryChoose') openChoose(p);
        else if (msg.type === 'refineryDone') $('[data-role="choose-modal"]').hidden = true;
        else if (msg.type === 'stats') { statsData = p; renderStats(); }
        else if (msg.type === 'siteTicket') siteTicket(p);
        else if (msg.type === 'siteMenu') siteMenuFromHtml(p.html);
        else if (msg.type === 'statsSyncDone') window.__statsSyncDone?.();
        else if (msg.type === 'corpo') { corpo = p; renderCorpo(); }
        else if (msg.type === 'injuries') { if (state) state.injuries = p; renderTelemetry(lastTel); window.ParallaxHud?.injuries(p); }
        else if (msg.type === 'navigate') go(p.page);
        else if (msg.type === 'binds') {
            try { $('[data-role="site-frame"]').contentWindow.postMessage({ source: 'parallax-app', type: 'binds', ...p }, SITE); } catch { /* site pas ouvert */ }
        }
        else if (msg.type === 'joyCaptured') {
            if (joyWaiting !== p.which) return;
            joyWaiting = null;
            // Le même bouton ne peut servir qu'à une action
            Object.keys(pending).forEach((w) => { if (w !== p.which && joyLabelOf(w) === p.label) joyPending[w] = null; });
            joyPending[p.which] = { id: p.id, label: p.label };
            settingsDirty = true;
            renderJoy();
            toast(`${p.label} associé. Pensez à enregistrer.`, 'success');
        }
    }
    if (host) host.addEventListener('message', (e) => receive(e.data));
    window.__parallaxReceive = receive; // utilisé pour les tests de rendu

    document.addEventListener('contextmenu', (e) => { if (!e.target.closest('input')) e.preventDefault(); });
    send('ready');
})();
