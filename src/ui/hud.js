/* ==========================================================================
   PARALLAX SIGNATURE — HUD Vol, HUD À pied et Radar de la corpo
   Affichage seulement : rien ici n'agit sur le jeu.
   Les hologrammes viennent des modèles 3D du jeu, avec l'accord de CIG (servis
   par le programme depuis « holo/… », jamais enregistrés ni envoyés ailleurs). Sans eux, on
   dessine nos propres silhouettes.
   ========================================================================== */
(() => {
    'use strict';
    const $ = (s, r = document) => r.querySelector(s);
    const $$ = (s, r = document) => [...r.querySelectorAll(s)];
    const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const nf0 = new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 0 });
    const nf1 = new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 1 });
    const nf2 = new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 2 });
    const pct = (r) => (r == null ? '—' : `${Math.round(r * 100)} %`);
    const clamp = (v) => Math.max(0, Math.min(1, v ?? 0));
    const hpCol = (h) => (h == null ? '#6b7280' : h <= 0.001 ? '#E50914' : h < 0.2 ? '#F97316' : h < 0.5 ? '#F5A524' : '#3DD68C');
    const TIER = { 1: '#FF3B42', 2: '#FF8A1F', 3: '#FFC86B' };
    const HOLO = '#5CC8FF';

    /* ---------- silhouettes maison (vaisseaux dont on n’a pas le modèle) ---------- */
    const SHAPES = {
        fighter: 'M50 4 L56 30 L60 34 L92 52 L92 60 L60 56 L58 74 L70 84 L70 90 L54 88 L50 96 L46 88 L30 90 L30 84 L42 74 L40 56 L8 60 L8 52 L40 34 L44 30 Z',
        cargo: 'M50 3 L60 12 L62 24 L74 26 L74 78 L64 80 L62 92 L38 92 L36 80 L26 78 L26 26 L38 24 L40 12 Z',
        mining: 'M50 4 L58 14 L60 30 L80 36 L84 48 L64 52 L64 84 L56 94 L44 94 L36 84 L36 52 L16 48 L20 36 L40 30 L42 14 Z'
    };
    function shapeOf(name) {
        const n = String(name || '').toLowerCase();
        if (/prospector|mole|golem|arrastra|orion|roc\b/.test(n)) return 'mining';
        if (/hull|caterpillar|freelancer|cutter|raft|c2|m2|a2|hercules|carrack|reclaimer|vulture|starfarer|corsair|mpuv|spirit|zeus|taurus|andromeda|constellation|nomad|clipper|intrepid|starlancer|hermes|polaris|idris|890|600i|400i|300i|315p|325a|350r|135c|100i/.test(n)) return 'cargo';
        return 'fighter';
    }
    function shapeSvg(name, w) {
        return `<svg viewBox="-6 -6 112 112" class="hd-holo-svg" style="width:${w}px"><path d="${SHAPES[shapeOf(name)]}" fill="${HOLO}" fill-opacity=".14" stroke="${HOLO}" stroke-width="1.6"/><path d="${SHAPES[shapeOf(name)]}" fill="none" stroke="${HOLO}" stroke-opacity=".35" stroke-width=".6" transform="translate(50 50) scale(.72) translate(-50 -50)"/></svg>`;
    }
    /** Hologramme d'un vaisseau : modèle du jeu si on l’a, sinon notre silhouette. */
    function shipHolo(id, name, view, w) {
        if (id) return `<img class="hd-holo-img" src="holo/${esc(id)}_${view}.webp" alt="" style="width:${w}px" onerror="this.replaceWith(document.createRange().createContextualFragment(this.dataset.f))" data-f="${esc(shapeSvg(name, Math.round(w * (view === 'top' ? 1 : 0.55))))}">`;
        return shapeSvg(name, Math.round(w * (view === 'top' ? 1 : 0.55)));
    }
    /** Hologramme du joueur (dessiné par Parallax) : chaque zone prend la couleur de sa blessure. */
    function bodySvg(z, w) {
        const f = (k) => (z && z[k] ? TIER[z[k]] : HOLO);
        const o = (k) => (z && z[k] ? 0.55 : 0.14);
        const part = (k, d) => `<path d="${d}" fill="${f(k)}" fill-opacity="${o(k)}" stroke="${f(k)}" stroke-width="1.4"/>`;
        return `<svg viewBox="0 0 100 200" class="hd-holo-svg" style="width:${w}px">
${part('head', 'M50 6 C59 6 63 13 63 21 C63 30 57 36 50 36 C43 36 37 30 37 21 C37 13 41 6 50 6 Z')}
${part('torso', 'M36 42 L64 42 C70 44 72 50 71 58 L68 98 L32 98 L29 58 C28 50 30 44 36 42 Z')}
${part('leftArm', 'M72 46 C78 48 81 54 82 62 L86 100 C86 104 80 105 79 101 L72 64 Z')}
${part('rightArm', 'M28 46 C22 48 19 54 18 62 L14 100 C14 104 20 105 21 101 L28 64 Z')}
${part('leftLeg', 'M52 102 L67 102 L66 150 L63 190 C63 194 55 194 55 190 L53 150 Z')}
${part('rightLeg', 'M48 102 L33 102 L34 150 L37 190 C37 194 45 194 45 190 L47 150 Z')}
<g stroke="${HOLO}" stroke-opacity=".25" stroke-width=".5" fill="none"><line x1="50" y1="42" x2="50" y2="98"/><line x1="32" y1="70" x2="68" y2="70"/></g></svg>`;
    }
    /** Hologramme du personnage tiré du jeu : silhouette + une couche par zone, teintée selon la blessure. */
    let bodyReady = false;
    function bodyHolo(z, w, key = 'nu') {
        if (!bodyReady) return bodySvg(z, Math.round(w * 0.62));
        const k0 = encodeURIComponent(key || 'nu');
        const layers = ['head', 'torso', 'leftArm', 'rightArm', 'leftLeg', 'rightLeg']
            .filter((k) => z && TIER[z[k]])
            .map((k) => `<i style="-webkit-mask-image:url(holo/char_${k0}_${k}.png);mask-image:url(holo/char_${k0}_${k}.png);background:${TIER[z[k]]}"></i>`).join('');
        return `<div class="hd-bodyh" style="width:${w}px"><img src="holo/char_${k0}_base.png" alt="" onerror="this.style.visibility='hidden'">${layers}</div>`;
    }
    const SLOT = { Armor_Helmet: 'Casque', Armor_Torso: 'Torse', Armor_Arms: 'Bras', Armor_Legs: 'Jambes', Armor_Undersuit: 'Sous-combinaison', backpack: 'Sac à dos' };
    const WSLOT = { weapon_attach_hand_right: 'EN MAIN', weapon_attach_hand_left: 'MAIN GAUCHE', wep_stocked_2: 'DOS', wep_stocked_3: 'DOS', wep_sidearm: 'CEINTURE', medPen_attach_1: 'MEDPEN', medPen_attach_2: 'MEDPEN', utility_attach_1: 'OUTIL', utility_attach_2: 'OUTIL', gadget_attach_1: 'GADGET' };
    function equipCards(eq) {
        if (!eq || !eq.length) return '';
        const armor = Object.keys(SLOT).map((s) => eq.find((e) => e.slot === s)).filter(Boolean)
            .map((e) => row(SLOT[e.slot], esc(e.name))).join('');
        const weps = eq.filter((e) => WSLOT[e.slot]).sort((a, b) => (a.slot === 'weapon_attach_hand_right' ? -1 : b.slot === 'weapon_attach_hand_right' ? 1 : 0))
            .map((e) => `<div class="hd-wep ${e.slot === 'weapon_attach_hand_right' ? 'on' : ''}"><span>${esc(e.name)}</span><i>${WSLOT[e.slot]}</i></div>`).join('');
        return { armor: armor ? `<article class="panel hd-card"><h2 class="hd-ct">Équipement <span>lu dans le journal du jeu</span></h2>${armor}</article>` : '',
            weps: weps ? `<article class="panel hd-card"><h2 class="hd-ct">Armes et objets</h2>${weps}</article>` : '' };
    }
    const ZONE_FR = { head: 'Tête', torso: 'Torse', leftArm: 'Bras gauche', rightArm: 'Bras droit', leftLeg: 'Jambe gauche', rightLeg: 'Jambe droite' };

    const bar = (r, c) => `<div class="hd-bar"><i style="width:${clamp(r) * 100}%;background:${c}"></i></div>`;
    const gauge = (label, r, c, txt) => `<div class="hd-g"><div class="hd-gv">${label}<span>${txt ?? pct(r)}</span></div>${bar(r, c)}</div>`;
    const row = (label, val, cls = '') => `<div class="hd-row">${label}<span class="${cls}">${val}</span></div>`;

    /* ================================ HUD ================================ */
    let hudTab = 'auto';
    try { hudTab = localStorage.getItem('parallax-hud-tab') || 'auto'; } catch { /* stockage indisponible */ }
    let lastTel = null;
    let injuries = null;


    function shieldRing(faces, level) {
        const f = faces && faces.length ? faces.slice(0, 4) : [level ?? 0, level ?? 0, level ?? 0, level ?? 0];
        while (f.length < 4) f.push(f[0]);
        const col = (v) => (v < 0.3 ? '#E50914' : v < 0.6 ? '#F5A524' : '#328BFF');
        const r = 66;
        let s = '';
        ['avant', 'droite', 'arrière', 'gauche'].forEach((n, i) => {
            const a0 = ((-135 + i * 90 + 6) * Math.PI) / 180, a1 = ((-45 + i * 90 - 6) * Math.PI) / 180;
            const v = clamp(f[i]);
            s += `<path d="M${80 + r * Math.cos(a0)} ${80 + r * Math.sin(a0)} A${r} ${r} 0 0 1 ${80 + r * Math.cos(a1)} ${80 + r * Math.sin(a1)}" fill="none" stroke="${col(v)}" stroke-width="${3 + v * 6}" stroke-linecap="round" opacity="${0.35 + v * 0.65}"><title>${n} ${Math.round(v * 100)} %</title></path>`;
        });
        return s;
    }

    function heading(deg) {
        const d0 = Math.round(deg ?? 0);
        let t = '';
        for (let d = d0 - 60; d <= d0 + 60; d++) {
            if (d % 5) continue;
            const x = ((d - (d0 - 60)) / 120) * 100;
            const n = ((d % 360) + 360) % 360;
            t += `<i style="left:${x}%;height:${n % 15 ? 4 : 8}px"></i>`;
            if (n % 30 === 0) t += `<span style="left:${x}%">${{ 0: 'N', 90: 'E', 180: 'S', 270: 'O' }[n] ?? n}</span>`;
        }
        return t;
    }

    const MODE = { 1: ['NAVIGATION', ''], 2: ['COMBAT', 'red'], 3: ['DISCRÉTION', 'warn'] };
    const GEAR = { 1: 'TRAIN RENTRÉ', 2: 'TRAIN : SORTIE', 3: 'TRAIN SORTI', 4: 'TRAIN : RENTRÉE' };
    const QT = { 1: 'Moteur quantique coupé', 2: 'Prêt', 3: 'Alignement…', 4: 'En saut', 5: 'Refroidissement' };
    const ANN = [['pwr', 'ALIM.'], ['thr', 'PROPULS.'], ['shld', 'BOUCLIER'], ['cool', 'REFROID.'], ['wpn', 'ARMES'], ['qdrv', 'QUANT.'], ['radr', 'RADAR'], ['prox', 'PROXIM.'], ['misl', 'MISSILES']];

    function renderFlight(h, holo) {
        const ann = h.ann || {};
        const annHtml = ANN.filter(([k]) => ann[k] != null).map(([k, l]) => {
            const v = ann[k];
            const cls = v >= 5 ? 'bad' : v >= 3 ? 'wa' : v === 2 ? 'off' : 'ok';
            return `<span class="${cls}">${l}</span>`;
        }).join('');
        const mode = MODE[h.mode];
        const couple = h.assists?.couple;
        const pills = [
            mode ? `<span class="pill ${mode[1]}">${mode[0]}</span>` : '',
            h.gear ? `<span class="pill">${GEAR[h.gear]}</span>` : '',
            `<span class="pill ${h.lights ? 'on' : ''}">${h.lights ? 'FEUX ALLUMÉS' : 'FEUX ÉTEINTS'}</span>`,
            couple ? `<span class="pill ${couple === 2 ? 'on' : ''}">${couple === 2 ? 'COUPLÉ' : 'DÉCOUPLÉ'}</span>` : '',
            h.doorLock ? `<span class="pill">${h.doorLock === 2 ? 'PORTES VERROUILLÉES' : 'PORTES OUVERTES'}</span>` : '',
            h.boosting ? '<span class="pill warn">BOOST</span>' : ''
        ].join('');
        const qtOn = h.qt >= 2;
        const qtRatio = h.qt === 4 ? 1 : h.qt === 3 ? clamp(h.qtSpool) : h.qt === 2 ? 1 : 0;
        const weapons = (h.weapons || []).slice(0, 8).map((w) => `<div class="hd-row">${esc(w.n)}<span class="${w.on ? 'ok' : 'mut'}">${w.on ? 'SOUS TENSION' : 'HORS TENSION'}</span></div>`).join('')
            || '<p class="hint">Aucune arme signalée.</p>';
        const vs = h.vs ?? 0;
        return `<div class="hd-grid">
<div class="hd-col">
 <article class="panel hd-card"><h2 class="hd-ct">Boucliers · coque</h2>
  <div class="hd-shield"><svg viewBox="0 0 160 160">${shieldRing(h.faces, h.shield)}<foreignObject x="34" y="34" width="92" height="92"><div xmlns="http://www.w3.org/1999/xhtml" class="hd-shield-in">${shipHolo(holo, h.ship, 'top', 92)}</div></foreignObject></svg></div>
  <div class="hd-two">${gauge('Coque', h.hull, '#3DD68C')}${gauge('Boucliers', h.shield, '#328BFF')}</div>
 </article>
 <article class="panel hd-card"><h2 class="hd-ct">Carburant</h2>
  ${gauge('Hydrogène', h.h2, HOLO)}${h.qf != null ? gauge('Quantique', h.qf, '#A78BFA') : ''}${h.boost >= 0 ? gauge('Réserve de boost', h.boost, '#F5A524') : ''}
 </article>
</div>
<article class="panel hd-center">
 <div class="hd-tape">${heading(h.heading)}</div><div class="hd-hd">${nf0.format(h.heading ?? 0)}°</div>
 <div class="hd-side l"><div class="hd-lbl">Vitesse</div><div class="hd-big">${nf0.format(h.speed ?? 0)}<span>m/s</span></div>
  ${h.g != null ? `<div class="hd-lbl" style="margin-top:20px">Accélération</div><div class="hd-big s">${nf1.format(h.g)}<span>G</span></div>${h.gMax ? `${bar(Math.abs(h.g) / h.gMax, Math.abs(h.g) / h.gMax > 0.8 ? '#E50914' : '#F5A524')}<small>max ${nf0.format(h.gMax)} G</small>` : ''}` : ''}</div>
 <div class="hd-ship">${shipHolo(holo, h.ship, '34', 300)}</div>
 <div class="hd-side r">${h.alt != null ? `<div class="hd-lbl">Altitude</div><div class="hd-big">${nf0.format(h.alt)}<span>m</span></div>` : ''}${h.radarAlt > 0 ? `<div class="hd-lbl">Sol à ${nf0.format(h.radarAlt)} m</div>` : ''}
  <div class="hd-lbl" style="margin-top:20px">Vit. verticale</div><div class="hd-big s" style="color:${vs > 0.5 ? '#3DD68C' : vs < -0.5 ? '#F5A524' : ''}">${vs > 0 ? '+' : ''}${nf0.format(vs)}<span>m/s</span></div></div>
 <div class="hd-pills">${pills}</div>
</article>
<div class="hd-col">
 <article class="panel hd-card"><h2 class="hd-ct">Saut quantique</h2>
  <div class="hd-qt"><svg viewBox="0 0 40 40"><circle cx="20" cy="20" r="16" fill="none" stroke="rgba(255,255,255,.1)" stroke-width="4"/><circle cx="20" cy="20" r="16" fill="none" stroke="#A78BFA" stroke-width="4" stroke-dasharray="${qtRatio * 100.5} 101" transform="rotate(-90 20 20)"/></svg>
  <div><div>${QT[h.qt] || '—'}</div>${qtOn && h.qtDest ? `<strong>${esc(h.qtDest)}</strong>` : ''}${h.qt === 4 && h.qtEta != null ? `<small>~${nf0.format(h.qtEta)} s</small>` : ''}</div></div>
 </article>
 <article class="panel hd-card"><h2 class="hd-ct">Armes ${h.preset ? `<span>${esc(h.preset)}</span>` : ''}</h2>${weapons}
  ${row('Cardans', h.gimbals ? 'VERROUILLÉS' : 'LIBRES')}
  <div class="hd-two">${h.decoys != null ? row('Leurres', nf0.format(h.decoys)) : ''}${h.noise != null ? row('Bruit', nf0.format(h.noise)) : ''}</div>
 </article>
 ${annHtml ? `<article class="panel hd-card"><h2 class="hd-ct">Voyants</h2><div class="hd-ann">${annHtml}</div></article>` : ''}
</div></div>`;
    }

    const LOCO = { 1: 'À pied', 2: 'En EVA', 3: 'Assis' };
    function renderFoot(h, p) {
        const eq = equipCards(p?.equip) || {};
        const z = {};
        Object.entries(injuries?.zones || {}).forEach(([k, v]) => { z[k] = v.t; });
        const tags = Object.entries(z).filter(([, t]) => TIER[t]).map(([k, t]) => `<span style="color:${TIER[t]}">${ZONE_FR[k] || k} · T${t}</span>`).join('');
        const col = (r, warnLow) => (r == null ? '#6b7280' : r < 0.2 ? '#E50914' : r < warnLow ? '#F97316' : '#3DD68C');
        return `<div class="hd-grid foot">
<div class="hd-col">
 <article class="panel hd-card"><h2 class="hd-ct">Vitalité</h2>
  ${gauge('Santé', h.health, hpCol(h.health))}${gauge('Oxygène', h.o2, HOLO)}${gauge('Faim', h.hunger, col(h.hunger, 0.4))}${gauge('Soif', h.thirst, col(h.thirst, 0.4))}
 </article>
 <article class="panel hd-card"><h2 class="hd-ct">Corps</h2>
  ${h.heart > 0 ? `<div class="hd-heart"><svg viewBox="0 0 24 22"><path d="M12 20 C5 14 2 11 2 7 a5 5 0 0 1 10-1 a5 5 0 0 1 10 1 c0 4-3 7-10 13Z" fill="rgba(229,9,20,.25)" stroke="#E50914" stroke-width="1.5"/></svg><div class="hd-big s">${nf0.format(h.heart)}<span>bpm</span></div></div>` : ''}
  ${h.bodyTemp > 0 ? row('Température du corps', `${nf1.format(h.bodyTemp)} °C`, h.bodyTemp > 39 || h.bodyTemp < 35 ? 'bad' : '') : ''}
  ${row('Ivresse', h.intox ? nf0.format(h.intox) : 'aucune')}
 </article>
 ${eq.armor || ''}
</div>
<article class="panel hd-center foot">
 <div class="hd-flags">${h.armistice ? '<span class="pill">ZONE D’ARMISTICE</span>' : '<span></span>'}<span class="pill ${h.crime ? 'red' : 'on'}">CRIMESTAT ${nf0.format(h.crime || 0)}</span></div>
 <div class="hd-body">${bodyHolo(z, 250, p?.charKey)}<div class="hd-base"></div></div>
 <div class="hd-tags">${tags || (injuries?.available ? '<span class="mut">Aucune blessure</span>' : '<span class="mut">Blessures : journal du jeu non trouvé</span>')}</div>
 <p class="hd-cap">${esc(LOCO[h.loco] || 'En jeu')}${h.place ? ` · ${esc(h.place)}` : ''}</p>
</article>
<div class="hd-col">
 ${h.helmet ? '<div class="hd-alert">CASQUE !</div>' : ''}
 <article class="panel hd-card"><h2 class="hd-ct">Environnement</h2>
  ${row('Air respirable', h.breathable ? 'oui' : 'non', h.breathable ? 'ok' : 'bad')}
  ${row('Température extérieure', `${nf0.format(h.extTemp ?? 0)} °C`)}
  ${row('Pression', nf2.format(h.pressure ?? 0))}
  ${row('Gravité', `${nf2.format(h.gravity ?? 0)} G`)}
  ${row('Radiation', nf2.format(h.rad ?? 0), h.rad > 1 ? 'bad' : '')}
  ${h.jurisdiction ? row('Juridiction', esc(h.jurisdiction)) : ''}
 </article>
 ${eq.weps || ''}
 ${h.contract ? `<article class="panel hd-card"><h2 class="hd-ct">Mission</h2><strong>${esc(h.contract)}</strong>${h.objective ? `<p class="hint">${esc(h.objective)}</p>` : ''}</article>` : ''}
</div></div>`;
    }

    function renderHud() {
        const box = $('[data-role="hud-body"]');
        if (!box) return;
        const p = lastTel;
        const h = p?.hud;
        const live = p?.status === 'Connected' && p.inGame && h;
        $('[data-role="hud-wait"]').hidden = !!live;
        box.hidden = !live;
        $$('[data-hud]').forEach((b) => b.classList.toggle('on', b.dataset.hud === hudTab));
        if (!live) return;
        const view = hudTab === 'auto' ? (p.vehicle ? 'vol' : 'pied') : hudTab;
        $('[data-role="hud-title"]').textContent = view === 'vol' ? `HUD Vol${h.ship ? ` · ${h.ship}` : ''}` : `HUD À pied${h.place ? ` · ${h.place}` : ''}`;
        if (view === 'vol' && !p.vehicle) { box.innerHTML = '<p class="hint">Vous n’êtes pas dans un vaisseau.</p>'; return; }
        box.innerHTML = view === 'vol' ? renderFlight(h, p.holo) : renderFoot(h, p);
        const fk = $('[data-role="hud-fankit"]');
        fk.hidden = !((view === 'vol' && p.holo) || (view === 'pied' && bodyReady));
        if (!fk.hidden && !fk.innerHTML) fk.innerHTML = fankitNote();
    }

    document.addEventListener('click', (e) => {
        const b = e.target.closest('[data-hud]');
        if (b) {
            hudTab = b.dataset.hud;
            try { localStorage.setItem('parallax-hud-tab', hudTab); } catch { /* stockage indisponible */ }
            renderHud();
        }
    });

    /* ================================ Radar ================================ */
    function radar(rows, mine, meId, hasBody) {
        if (hasBody != null) bodyReady = !!hasBody;
        const W = 640, H = 560, cx = W / 2, cy = H / 2;
        const R = [102, 165, 225, 272], P = [0, 70, 134, 195, 250];
        const here = mine?.location, body = mine?.body, sys = mine?.system;
        const lab = [here || 'Mon lieu', body || 'Ma planète', sys || 'Mon système', 'Ailleurs'];
        const ring = (r) => (!r.in_game ? 4 : here && r.location === here ? 1 : body && r.body && r.body === body ? 2 : sys && r.system === sys ? 3 : 4);
        const others = rows.filter((r) => r.profile_id !== meId && r.st[0] !== 'Hors ligne');
        let s = `<svg class="rd-svg" viewBox="0 0 ${W} ${H}"><defs><radialGradient id="rdsw"><stop offset="0" stop-color="rgba(92,200,255,0)"/><stop offset="1" stop-color="rgba(92,200,255,.12)"/></radialGradient></defs>`;
        R.forEach((r, i) => { s += `<circle cx="${cx}" cy="${cy}" r="${r}" fill="none" stroke="rgba(92,200,255,${0.35 - i * 0.06})" ${i ? 'stroke-dasharray="3 5"' : ''}/><text x="${cx + 6}" y="${cy - r + 14}" fill="rgba(176,179,184,.8)" font-size="10" letter-spacing="2">${esc(String(lab[i]).toUpperCase())}</text>`; });
        s += `<line x1="${cx - 272}" y1="${cy}" x2="${cx + 272}" y2="${cy}" stroke="rgba(92,200,255,.08)"/><line x1="${cx}" y1="${cy - 272}" x2="${cx}" y2="${cy + 272}" stroke="rgba(92,200,255,.08)"/>`;
        s += `<g class="rd-sweep" style="transform-origin:${cx}px ${cy}px"><path d="M${cx} ${cy} L${cx + 272 * Math.cos(-0.5)} ${cy + 272 * Math.sin(-0.5)} A272 272 0 0 0 ${cx + 272} ${cy} Z" fill="url(#rdsw)"/></g></svg>`;
        let marks = `<div class="rd-m me" style="left:${(cx / W) * 100}%;top:${(cy / H) * 100}%">${bodySvg(null, 26)}<b>Moi</b></div>`;
        const byRing = { 1: [], 2: [], 3: [], 4: [] };
        others.forEach((r) => byRing[ring(r)].push(r));
        Object.entries(byRing).forEach(([k, list]) => {
            list.forEach((r, i) => {
                const a = (i / Math.max(1, list.length)) * Math.PI * 2 + Number(k) * 0.7 - Math.PI / 2;
                const x = cx + P[k] * Math.cos(a), y = cy + P[k] * Math.sin(a);
                const hp = r.in_game ? r.health : null;
                const dead = hp != null && hp <= 0.001;
                const z = r.cards?.blessures?.z || {};
                const t1 = Object.values(z).includes(1);
                const sub = !r.in_game ? (r.st[0] === 'Menus' ? 'menus' : 'en ligne') : dead ? '<em>MORT</em>' : esc(r.ship || ({ 1: 'À pied', 2: 'EVA', 3: 'Assis' }[r.locomotion] || ''));
                marks += `<div class="rd-m" style="left:${(x / W) * 100}%;top:${(y / H) * 100}%" title="${esc([r.location, r.body, r.system].filter(Boolean).join(' · '))}"><i style="background:${hpCol(hp)}${t1 ? ';box-shadow:0 0 0 3px rgba(255,59,66,.5)' : ''}"></i><b>${esc(r.profiles?.pseudo || 'Membre')}</b><small>${sub}</small></div>`;
            });
        });
        const near = byRing[1];
        const far = [...byRing[2], ...byRing[3], ...byRing[4]].filter((r) => r.in_game);
        const nearHtml = near.length ? near.map((r) => {
            const name = esc(r.profiles?.pseudo || 'Membre');
            if (r.ship) return `<div class="rd-h">${shipHolo(r.holo, r.ship, '34', 150)}<b>${esc(r.ship)}</b><small>${name}</small><div class="hd-two">${gauge('Coque', r.hull, '#3DD68C')}${gauge('Boucliers', r.shield, '#328BFF')}</div></div>`;
            const z = r.cards?.blessures?.z || {};
            const worst = Object.entries(z).filter(([, t]) => TIER[t]).sort((a, b) => a[1] - b[1])[0];
            return `<div class="rd-h">${bodyHolo(z, 74, 'nu')}<b>${name}</b><small>${{ 1: 'À pied', 2: 'En EVA', 3: 'Assis' }[r.locomotion] || 'En jeu'}${worst ? ` · <span style="color:${TIER[worst[1]]}">T${worst[1]} ${ZONE_FR[worst[0]] || ''}</span>` : ''}</small>${gauge('Santé', r.health, hpCol(r.health))}</div>`;
        }).join('') : '<p class="hint">Aucun membre au même endroit que vous.</p>';
        const farHtml = far.length ? far.map((r) => `<div class="hd-row"><b>${esc(r.profiles?.pseudo || 'Membre')}</b><span class="${r.health != null && r.health <= 0.001 ? 'bad' : ''}">${r.health != null && r.health <= 0.001 ? 'MORT · ' : ''}${esc([r.ship || ({ 1: 'À pied', 2: 'EVA', 3: 'Assis' }[r.locomotion] || ''), [r.location, r.system].filter(Boolean).join(', ')].filter(Boolean).join(' · '))}</span></div>`).join('') : '<p class="hint">Personne d’autre en jeu.</p>';
        const anyHolo = near.some((r) => r.holo) || (bodyReady && near.some((r) => !r.ship));
        return `<div class="rd-grid">
<article class="panel rd-box">${s}${marks}<div class="rd-lg"><span><i style="background:#3DD68C"></i>En forme</span><span><i style="background:#F5A524"></i>Blessé</span><span><i style="background:#F97316"></i>Critique</span><span><i style="background:#E50914"></i>Mort</span></div></article>
<div class="hd-col">
 <article class="panel hd-card"><h2 class="hd-ct">Près de vous${here ? ` · ${esc(here)}` : ''} <span>${near.length}</span></h2><div class="rd-near">${nearHtml}</div></article>
 <article class="panel hd-card"><h2 class="hd-ct">Plus loin <span>${far.length}</span></h2>${farHtml}</article>
 <p class="hint">Le jeu ne donne pas de coordonnées : les cercles sont des zones (même lieu, même planète, même système, ailleurs), pas des distances.${mine ? '' : ' Lancez le jeu pour vous placer au centre.'}</p>
 ${anyHolo ? fankitNote() : ''}
</div></div>`;
    }

    function fankitNote() {
        return '<p class="hd-fankit">Hologrammes : fabriqués par le programme à partir des fichiers du jeu de ce PC, avec l’accord de CIG, et seulement dans ce programme. Star Citizen®, Roberts Space Industries® et Cloud Imperium® sont des marques déposées de Cloud Imperium Rights LLC. Non affilié à CIG.</p>';
    }

    window.ParallaxHud = {
        telemetry(p) { lastTel = p; if (p && p.bodyHolo != null) bodyReady = !!p.bodyHolo; if ($('.page[data-page="hud"]')?.classList.contains('is-active')) renderHud(); },
        injuries(p) { injuries = p; if ($('.page[data-page="hud"]')?.classList.contains('is-active')) renderHud(); },
        show() { renderHud(); },
        radar,
        fankitNote
    };
})();
