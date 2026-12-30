/* ==========================================================================
   Parallax Signature — page « Mémoire du jeu »
   Le programme envoie la quantité de mémoire prise par Star Citizen (comme le
   Gestionnaire des tâches) toutes les 30 secondes : jamais le contenu du jeu.
   ========================================================================== */
(function () {
    'use strict';
    const host = window.chrome && window.chrome.webview;
    const send = (type, data = {}) => { if (host) host.postMessage({ type, ...data }); };
    const $ = (s) => document.querySelector(s);
    const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const go = (n) => (n == null ? '—' : n.toLocaleString('fr-FR', { minimumFractionDigits: 1, maximumFractionDigits: 1 }) + ' Go');
    const hm = (d) => new Date(d).toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit' });
    const since = (d) => {
        const m = Math.max(0, Math.round((Date.now() - new Date(d)) / 60000));
        return m < 60 ? `il y a ${m} min` : `il y a ${Math.floor(m / 60)} h ${String(m % 60).padStart(2, '0')}`;
    };
    let data = null;

    function kpi(label, value, small, warn) {
        return `<article class="kpi${warn ? ' is-warn' : ''}"><span class="status-label">${esc(label)}</span><strong>${esc(value)}</strong><small>${esc(small || '')}</small></article>`;
    }

    function chart(d) {
        const pts = d.points || [];
        if (pts.length < 2) {
            return `<p class="mem-empty">${d.enabled ? (d.running ? 'Première lecture faite : la courbe apparaît dans une minute.' : 'Lancez Star Citizen : la courbe de la session apparaîtra ici.') : 'Surveillance désactivée.'}</p>`;
        }
        const W = 760, H = 220;
        const t0 = new Date(pts[0].t).getTime(), t1 = new Date(pts[pts.length - 1].t).getTime();
        const span = Math.max(1, t1 - t0);
        const top = Math.max(...pts.map((p) => p.gb), d.threshold || 0);
        const mx = Math.max(16, Math.ceil(top * 1.15 / 16) * 16);
        const x = (t) => ((new Date(t).getTime() - t0) / span * W).toFixed(1);
        const y = (g) => (H - g / mx * H).toFixed(1);
        const line = 'M' + pts.map((p) => `${x(p.t)},${y(p.gb)}`).join(' L');
        const stepG = mx / 4;
        let grid = '';
        for (let g = stepG; g <= mx + 0.01; g += stepG) grid += `<line x1="0" x2="${W}" y1="${y(g)}" y2="${y(g)}" class="mg"/><text x="${W + 8}" y="${+y(g) + 4}" class="mt">${Math.round(g)} Go</text>`;
        const th = d.threshold ? `<line x1="0" x2="${W}" y1="${y(d.threshold)}" y2="${y(d.threshold)}" class="mth"/><text x="6" y="${+y(d.threshold) - 6}" class="mtl">Seuil d’alerte ${d.threshold} Go</text>` : '';
        const marks = (d.jumps || []).map((j) => {
            const near = pts.reduce((a, p) => (Math.abs(new Date(p.t) - new Date(j.t)) < Math.abs(new Date(a.t) - new Date(j.t)) ? p : a), pts[0]);
            return `<circle cx="${x(near.t)}" cy="${y(near.gb)}" r="4" class="mk"><title>+${go(j.gb)} à ${hm(j.t)}${j.what ? ' · ' + esc(j.what) : ''}</title></circle>`;
        }).join('');
        const mid = new Date(t0 + span / 2);
        return `<svg class="mem-chart" viewBox="0 -12 ${W + 60} ${H + 38}" preserveAspectRatio="none">${grid}${th}
            <path d="${line} L${W},${H} L0,${H} Z" class="ma"/><path d="${line}" class="ml"/>${marks}
            <text x="0" y="${H + 20}" class="mt">${hm(t0)}</text><text x="${W / 2 - 16}" y="${H + 20}" class="mt">${hm(mid)}</text><text x="${W - 36}" y="${H + 20}" class="mt">${hm(t1)}</text></svg>`;
    }

    function render() {
        const d = data;
        if (!d) return;
        const over = d.enabled && d.running && d.nowGb != null && d.nowGb >= d.threshold;
        const badge = $('[data-role="mem-badge"]');
        if (badge) badge.hidden = !over;
        if (!$('[data-page="memoire"].page')) return;

        let eta = '';
        if (d.running && d.perHour > 0 && d.nowGb != null) {
            const h = (d.threshold - d.nowGb) / d.perHour;
            eta = h <= 0 ? 'seuil dépassé' : `seuil atteint dans ~${h < 1 ? Math.round(h * 60) + ' min' : h.toFixed(1).replace('.', ',') + ' h'}`;
        }
        const lowFree = d.pcFree != null && d.pcTotal > 0 && d.pcFree < d.pcTotal * 0.1;
        $('[data-role="mem-kpis"]').innerHTML = [
            kpi(d.running ? 'Utilisée par le jeu' : 'Dernière lecture', go(d.nowGb),
                d.nowGb != null && d.pcTotal ? (d.nowGb > d.pcTotal ? `sur ${Math.round(d.pcTotal)} Go de RAM : le reste est sur le disque` : `sur ${Math.round(d.pcTotal)} Go de RAM`) : (d.running ? '' : 'jeu fermé'), over),
            kpi('Au lancement', go(d.startGb), d.startedAt ? since(d.startedAt) : ''),
            kpi('Hausse moyenne', d.perHour == null ? '—' : `${d.perHour >= 0 ? '+' : ''}${d.perHour.toLocaleString('fr-FR')} Go / h`, eta || (d.perHour == null ? 'après 10 min de jeu' : '')),
            kpi('Mémoire libre du PC', go(d.pcFree), lowFree ? 'saccades probables' : '', lowFree)
        ].join('');

        $('[data-role="mem-alert"]').hidden = !over;
        if (over) $('[data-role="mem-alert-text"]').textContent = `Le jeu dépasse votre seuil de ${d.threshold} Go. Mettez-vous en sécurité (hangar, station, lit), quittez et relancez : la mémoire repart à zéro et les FPS reviennent.`;

        $('[data-role="mem-chart-title"]').textContent = d.running ? 'Session en cours' : (d.closedAt ? `Dernière session (jeu fermé à ${hm(d.closedAt)})` : 'Session en cours');
        $('[data-role="mem-chart"]').innerHTML = chart(d);
        $('[data-role="mem-events"]').innerHTML = (d.jumps || []).slice(-8).map((j) =>
            `<li><b>+${go(j.gb)}</b> à ${hm(j.t)}${j.what ? ' · ' + esc(j.what) : ''}</li>`).join('');

        const en = $('[data-role="mem-enabled"]');
        if (document.activeElement !== en) en.checked = !!d.enabled;
        const ov = $('[data-role="mem-overlay"]');
        if (document.activeElement !== ov) ov.checked = !!d.overlay;
        const th = $('[data-role="mem-threshold"]');
        if (document.activeElement !== th) th.value = d.threshold;
        $('[data-role="mem-th-hint"]').textContent = `Conseillé : la RAM de votre PC (${Math.round(d.pcTotal || 0)} Go) + 25 %, soit ${d.defaultThreshold} Go.`;
    }

    if (host) host.addEventListener('message', (e) => {
        const m = e.data;
        if (m && m.type === 'memory') { data = m.payload; render(); }
    });

    document.addEventListener('click', (e) => {
        if (e.target.closest('.side-link[data-page="memoire"]')) send('memoryGet');
        if (e.target.closest('[data-role="mem-th-auto"]')) send('setMemory', { threshold: 0 });
        if (e.target.closest('[data-role="mem-overlay-test"]')) send('setMemory', { overlayTest: true });
    });
    document.addEventListener('change', (e) => {
        if (e.target.matches('[data-role="mem-enabled"]')) send('setMemory', { enabled: e.target.checked });
        if (e.target.matches('[data-role="mem-overlay"]')) send('setMemory', { overlay: e.target.checked });
        if (e.target.matches('[data-role="mem-threshold"]')) {
            const v = parseInt(e.target.value, 10);
            if (v >= 4) send('setMemory', { threshold: v });
        }
    });
    send('memoryGet');
})();
