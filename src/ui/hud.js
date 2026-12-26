/* ==========================================================================
   PARALLAX SIGNATURE — HUD Vol, HUD À pied et Radar de la corpo
   Affichage seulement : rien ici n'agit sur le jeu.
   Les hologrammes sont dessinés à partir des fichiers du jeu de ce PC (servis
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
    // Personnage : schéma simple du corps, coloré selon les blessures
    function bodyHolo(z, w) { return bodySvg(z, Math.round(w * 0.62)); }
    const SLOT = { Armor_Helmet: 'Casque', Armor_Torso: 'Torse', Armor_Arms: 'Bras', Armor_Legs: 'Jambes', Armor_Undersuit: 'Sous-combinaison', backpack: 'Sac à dos' };
    const WSLOT = { weapon_attach_hand_right: 'EN MAIN', weapon_attach_hand_left: 'MAIN GAUCHE', wep_stocked_2: 'DOS', wep_stocked_3: 'DOS', wep_sidearm: 'CEINTURE', medPen_attach_1: 'MEDPEN', medPen_attach_2: 'MEDPEN', utility_attach_1: 'OUTIL', utility_attach_2: 'OUTIL', gadget_attach_1: 'GADGET' };
    function equipCards(eq) {
        if (!eq || !eq.length) return '';
        const armor = Object.keys(SLOT).map((s) => eq.find((e) => e.slot === s)).filter(Boolean)
            .map((e) => row(SLOT[e.slot], esc(e.name))).join('');
        const weps = eq.filter((e) => WSLOT[e.slot]).sort((a, b) => (a.slot === 'weapon_attach_hand_right' ? -1 : b.slot === 'weapon_attach_hand_right' ? 1 : 0))
            .map((e) => `<div class="hd-wep ${e.slot === 'weapon_attach_hand_right' ? 'on' : ''}"><span>${esc(e.name)}</span><i>${WSLOT[e.slot]}</i></div>`).join('');
        return { armor: armor ? `<article class="panel hd-card"><h2 class="hd-ct">Équipement porté</h2>${armor}</article>` : '',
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
        rot.faces = h.faces; rot.shield = h.shield; rot.hull = h.hull; rot.heading = h.heading; rot.hits = h.hits || []; rot.hullAt = h.hullAt;
        if (rot.id !== holo) { rot.id = holo || null; rot.name = h.ship; preload(holo); }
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
 <div class="hd-ship">${rotator()}</div>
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

    /* ---------------- Hologramme tournant du vaisseau, avec son champ de force */
    // 72 vues (tous les 5°), dessinées par le programme à la demande à partir des fichiers du jeu de ce PC.
    // Entre deux vues, on fond l'une dans l'autre : la rotation paraît continue.
    const rot = { id: null, name: '', yaw: 140, drag: null, touched: 0, faces: null, shield: null, hits: [], hullAt: null, clock: null };
    const STEP = 5;
    const norm = (a) => ((a % 360) + 360) % 360;
    const frameOf = (a) => `r${String(norm(a)).padStart(3, '0')}`;
    const nowMs = () => rot.clock ?? Date.now();
    function preload(id) {
        if (!id) return;
        // On commence par les vues proches de l'angle actuel, puis le reste
        const start = Math.floor(norm(rot.yaw) / STEP) * STEP;
        const order = [];
        for (let k = 0; k < 360 / STEP; k++) order.push(norm(start + (k % 2 ? -1 : 1) * Math.ceil(k / 2) * STEP));
        let i = 0;
        const next = () => { if (rot.id !== id || i >= order.length) return; const im = new Image(); im.onload = im.onerror = next; im.src = `holo/${id}_${frameOf(order[i++])}.png`; };
        next(); next();
    }

    // Boucliers : quatre segments bien séparés (avant, droite, arrière, gauche) dressés autour du vaisseau,
    // posés sur un disque de projection. Un tir fait courir une onde le long du segment touché.
    const CX = 160, CY0 = 150, RX = 140, RY0 = 44, H = 44, GAP = 9;
    function faceLevel(i) {
        const f = rot.faces && rot.faces.length ? rot.faces : null;
        return clamp(f ? f[i] ?? f[0] : rot.shield ?? 0);
    }
    const lvlCol = (v) => (v < 0.3 ? [255, 59, 66] : v < 0.6 ? [245, 165, 36] : [74, 170, 255]);
    const ex = (a) => CX + RX * Math.cos(a), ey = (a) => CY0 + RY0 * Math.sin(a);
    function segments(front) {
        const now = nowMs();
        let out = '';
        for (let i = 0; i < 4; i++) {
            const v = faceLevel(i), [r, g, b] = lvlCol(v);
            const base = -90 - rot.yaw + 90 * i;
            const hits = (rot.hits || []).filter((h) => h.f === i && now - h.t >= 0 && now - h.t < 1800);
            const half = 45 - GAP / 2;
            for (let d = -half; d < half; d += 3) {
                const d1 = Math.min(d + 3, half);
                const a0 = ((base + d) * Math.PI) / 180, a1 = ((base + d1) * Math.PI) / 180;
                if ((Math.sin((a0 + a1) / 2) > 0) !== front) continue;
                // Onde : part du centre du segment et court vers ses bords
                let wave = 0;
                hits.forEach((h) => { const pos = ((now - h.t) / 1800) * (half + 10); const off = Math.abs(d + 1.5) - pos; wave = Math.max(wave, Math.exp(-(off * off) / 18) * (1 - (now - h.t) / 1800)); });
                const hh = H * (0.35 + 0.65 * v) + wave * 10;   // plus le bouclier est plein, plus le mur est haut
                const [cr, cg, cb] = wave > 0.05 ? [255, Math.round(90 + 165 * wave), Math.round(95 + 160 * wave)] : [r, g, b];
                const op = (0.16 + 0.34 * v + wave * 0.5) * (front ? 1 : 0.5);
                const pts = `${ex(a0).toFixed(1)},${(ey(a0) - hh).toFixed(1)} ${ex(a1).toFixed(1)},${(ey(a1) - hh).toFixed(1)} ${ex(a1).toFixed(1)},${ey(a1).toFixed(1)} ${ex(a0).toFixed(1)},${ey(a0).toFixed(1)}`;
                out += `<polygon points="${pts}" fill="rgb(${cr},${cg},${cb})" fill-opacity="${Math.min(0.9, op).toFixed(2)}"/>`;
                out += `<line x1="${ex(a0).toFixed(1)}" y1="${(ey(a0) - hh).toFixed(1)}" x2="${ex(a1).toFixed(1)}" y2="${(ey(a1) - hh).toFixed(1)}" stroke="rgb(${cr},${cg},${cb})" stroke-width="${(1.6 + wave * 2).toFixed(1)}" opacity="${Math.min(1, op * 2.2).toFixed(2)}"/>`;
            }
            // Flash au point touché
            hits.forEach((h) => {
                const age = now - h.t, a = (base * Math.PI) / 180;
                if ((Math.sin(a) > 0) !== front || age > 500) return;
                out += `<ellipse cx="${ex(a).toFixed(1)}" cy="${(ey(a) - H * 0.5).toFixed(1)}" rx="${(4 + age / 30).toFixed(1)}" ry="${(7 + age / 30).toFixed(1)}" fill="#fff" opacity="${(1 - age / 500).toFixed(2)}" filter="url(#glow)"/>`;
            });
            // Étiquette de la face (devant seulement, pour rester lisible)
            const am = (base * Math.PI) / 180;
            if (front && Math.sin(am) > 0.25) out += `<text x="${ex(am).toFixed(1)}" y="${(ey(am) + 16).toFixed(1)}" text-anchor="middle" font-size="9" letter-spacing="1" fill="rgb(${r},${g},${b})" opacity=".9">${['AVANT', 'DROITE', 'ARRIÈRE', 'GAUCHE'][i]} ${Math.round(v * 100)}%</text>`;
        }
        return out;
    }
    function shieldLayer(front) { return segments(front); }
    function bubbleBack() {
        // Disque de projection, graduations, et anneau de coque au centre
        const hull = clamp(rot.hull ?? 1), hc = hull < 0.3 ? '#FF3B42' : hull < 0.6 ? '#F5A524' : '#3DD68C';
        let ticks = '';
        for (let k = 0; k < 72; k++) {
            const a = ((k * 5 - rot.yaw) * Math.PI) / 180, l = k % 6 ? 4 : 9;
            ticks += `<line x1="${(CX + (RX + 8) * Math.cos(a)).toFixed(1)}" y1="${(CY0 + (RY0 + 3) * Math.sin(a)).toFixed(1)}" x2="${(CX + (RX + 8 + l) * Math.cos(a)).toFixed(1)}" y2="${(CY0 + (RY0 + 3 + l * 0.32) * Math.sin(a)).toFixed(1)}" stroke="#4AAAFF" stroke-opacity="${k % 6 ? 0.25 : 0.5}" stroke-width="1"/>`;
        }
        const hr = 92, hry = RY0 * 0.66, sweep = hull * 2 * Math.PI, a0 = Math.PI / 2;
        const hx = (a) => (CX + hr * Math.cos(a)).toFixed(1), hy = (a) => (CY0 + hry * Math.sin(a)).toFixed(1);
        const hullArc = hull > 0.995 ? `<ellipse cx="${CX}" cy="${CY0}" rx="${hr}" ry="${hry}" fill="none" stroke="${hc}" stroke-width="4" opacity=".75"/>`
            : hull > 0.005 ? `<path d="M${hx(a0)} ${hy(a0)} A${hr} ${hry} 0 ${sweep > Math.PI ? 1 : 0} 1 ${hx(a0 + sweep)} ${hy(a0 + sweep)}" fill="none" stroke="${hc}" stroke-width="4" stroke-linecap="round" opacity=".8"/>` : '';
        return `<defs><filter id="glow" x="-1" y="-1" width="3" height="3"><feGaussianBlur stdDeviation="3"/></filter>
<radialGradient id="plate" cx="50%" cy="50%" r="50%"><stop offset="0" stop-color="#4AAAFF" stop-opacity=".16"/><stop offset="1" stop-color="#4AAAFF" stop-opacity=".02"/></radialGradient></defs>
<ellipse cx="${CX}" cy="${CY0}" rx="${RX + 6}" ry="${RY0 + 2}" fill="url(#plate)" stroke="#4AAAFF" stroke-opacity=".35"/>
<ellipse cx="${CX}" cy="${CY0}" rx="${hr}" ry="${hry}" fill="none" stroke="#fff" stroke-opacity=".08" stroke-width="4"/>${hullArc}${ticks}`;
    }

    // Une seule boîte persistante, remise à sa place à chaque rafraîchissement de la page (pas de clignotement)
    let rotEl = null;
    function rotBox() {
        if (rotEl) return rotEl;
        rotEl = document.createElement('div');
        rotEl.className = 'hd-rot';
        rotEl.title = 'Le vaisseau suit votre cap en jeu. Faites-le glisser pour le tourner.';
        rotEl.innerHTML = '<svg class="rot-back" viewBox="0 0 320 220"></svg><img class="rot-a" alt="" draggable="false"><img class="rot-b" alt="" draggable="false"><div class="rot-shape"></div><svg class="rot-front" viewBox="0 0 320 220"></svg><span class="rot-hull" hidden>COQUE TOUCHÉE</span>';
        return rotEl;
    }
    function drawRot() {
        const el = rotBox();
        const y = norm(rot.yaw), f0 = Math.floor(y / STEP) * STEP, t = (y - f0) / STEP;
        const a = el.querySelector('.rot-a'), b = el.querySelector('.rot-b'), shape = el.querySelector('.rot-shape');
        if (rot.id) {
            const sa = `holo/${rot.id}_${frameOf(f0)}.png`, sb = `holo/${rot.id}_${frameOf(f0 + STEP)}.png`;
            if (a.dataset.src !== sa) { a.dataset.src = sa; a.src = sa; }
            if (b.dataset.src !== sb) { b.dataset.src = sb; b.src = sb; }
            a.style.opacity = '1'; b.style.opacity = t.toFixed(3); a.hidden = b.hidden = false; shape.innerHTML = '';
        } else { a.hidden = b.hidden = true; if (!shape.innerHTML) shape.innerHTML = shapeSvg(rot.name, 170); }
        el.querySelector('.rot-back').innerHTML = bubbleBack() + shieldLayer(false);
        el.querySelector('.rot-front').innerHTML = shieldLayer(true);
        el.querySelector('.rot-hull').hidden = !(rot.hullAt && nowMs() - rot.hullAt < 3000);
    }
    const rotator = () => '<div class="hd-rot-slot"></div>';
    document.addEventListener('pointerdown', (e) => { const el = e.target.closest('.hd-rot'); if (!el) return; rot.drag = { x: e.clientX, yaw: rot.yaw }; rot.touched = Date.now(); e.preventDefault(); });
    document.addEventListener('pointermove', (e) => { if (!rot.drag) return; rot.yaw = rot.drag.yaw - (e.clientX - rot.drag.x) * 0.6; rot.touched = Date.now(); });
    document.addEventListener('pointerup', () => { rot.drag = null; });
    let rotLast = 0;
    (function tick(t) {
        requestAnimationFrame(tick);
        const dt = Math.min(100, t - rotLast); rotLast = t;
        const slot = document.querySelector('.hd-rot-slot');
        if (!slot || !slot.offsetParent) return;
        const el = rotBox();
        if (el.parentNode !== slot) slot.appendChild(el);
        // Le vaisseau suit son cap en jeu (vu depuis le sud, nord au fond) ; on peut le tourner à la souris,
        // il revient doucement à son cap 3 s après. Sans cap connu, il tourne lentement tout seul.
        if (rot.clock == null && !rot.drag && Date.now() - rot.touched > 3000) {
            if (rot.heading != null && Number.isFinite(rot.heading)) {
                const target = -rot.heading;
                const diff = ((target - rot.yaw) % 360 + 540) % 360 - 180;
                rot.yaw += diff * Math.min(1, dt / 180);
            } else rot.yaw += dt * 0.012;
        }
        drawRot();
    })(0);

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
 <div class="hd-body">${bodyHolo(z, 250)}<div class="hd-base"></div></div>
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

    /* ---------------- Télémétrie : vue « Tableau » (mise en page du HUD + toutes les autres données) */
    let telMode = 'auto';
    try { telMode = localStorage.getItem('parallax-tel-mode') || 'auto'; } catch { /* stockage indisponible */ }
    // Cartes déjà montrées par la mise en page (on ne les répète pas dans « Autres données »)
    const SHOWN_FOOT = new Set(['sante', 'oxygene', 'faim', 'soif', 'coeur', 'temperature', 'ivresse', 'air', 'exterieur', 'pression', 'gravite', 'radiation', 'juridiction', 'armistice', 'crimestat', 'lieu', 'systeme', 'contrat', 'posture']);
    const SHOWN_VOL = new Set(['nom', 'coque', 'boucliers', 'mode', 'vitesse', 'vvert', 'altradar', 'altitude', 'cap', 'gforce', 'hydrogene', 'carb_q', 'boost', 'saut', 'destination', 'train', 'lumieres', 'portes', 'leurres', 'brouilleurs', 'lieu', 'systeme', 'contrat', 'armistice', 'crimestat']);
    function telBoard(p, cards, extra) {
        const h = p?.hud;
        if (!h) return '';
        const view = telMode === 'auto' ? (p.vehicle ? 'vol' : 'pied') : telMode;
        const sw = `<div class="tb-head"><h2>${view === 'vol' ? `En vol${h.ship ? ` · ${esc(h.ship)}` : ''}` : `À pied${h.place ? ` · ${esc(h.place)}` : ''}`}</h2>
<div class="tabs" data-role="tel-modes">${[['auto', 'Auto'], ['vol', 'Vol'], ['pied', 'À pied']].map(([k, l]) => `<button type="button" data-telmode="${k}" class="${telMode === k ? 'on' : ''}">${l}</button>`).join('')}</div></div>`;
        const main = view === 'vol' && !p.vehicle ? '<article class="panel hd-card"><p class="hint">Vous n’êtes pas dans un vaisseau.</p></article>'
            : view === 'vol' ? renderFlight(h, p.holo) : renderFoot(h, p);
        // Toutes les autres données de la télémétrie, rangées par thème, dans le même style
        const shown = view === 'vol' ? SHOWN_VOL : SHOWN_FOOT;
        const rest = (cards || []).filter((c) => !shown.has(c.id) && c.text != null && (view === 'vol' || c.cat !== 'vaisseau'));
        const groups = new Map();
        rest.forEach((c) => { const k = c.sec || 'Autres'; if (!groups.has(k)) groups.set(k, []); groups.get(k).push(c); });
        const COL = { g: '#3DD68C', o: '#F5A524', r: '#FF3B42', b: '#6FB1FF', p: '#B98CFF', w: '#C9CED6' };
        const panels = [...groups.entries()].map(([sec, list]) => `<article class="panel hd-card"><h2 class="hd-ct">${esc(sec)}</h2>${list.map((c) =>
            `<div class="tb-row"><span>${esc(c.label)}</span><b style="color:${COL[c.color] || '#fff'}">${esc(c.text)}</b>${c.ratio != null ? `<i><em style="width:${Math.round(Math.max(0, Math.min(1, c.ratio)) * 100)}%;background:${COL[c.color] || '#fff'}"></em></i>` : ''}</div>`).join('')}</article>`).join('');
        return `<div class="tb">${sw}${main}${extra || panels ? `<h3 class="tb-sec">Autres données</h3><div class="tb-more">${extra || ''}${panels}</div>` : ''}</div>`;
    }
    document.addEventListener('click', (e) => {
        const b = e.target.closest('[data-telmode]');
        if (!b) return;
        telMode = b.dataset.telmode;
        try { localStorage.setItem('parallax-tel-mode', telMode); } catch { /* stockage indisponible */ }
        window.dispatchEvent(new Event('parallax-tel-redraw'));
    });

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
        fk.hidden = true;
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
    // Vue « Hologrammes » de Corpo en direct : une carte par membre en jeu, avec son vaisseau ou son personnage équipé.
    function memberCard(r) {
        const name = esc(r.profiles?.pseudo || 'Membre');
        if (r.ship) return shipCard(r, name);
        const z = r.cards?.blessures?.z || {};
        const worst = Object.entries(z).filter(([, t]) => TIER[t]).sort((a, b) => a[1] - b[1])[0];
        const dead = r.health != null && r.health <= 0.001;
        const inHand = r.ship ? null : (r.equipNames || []).find((e) => e.slot === 'weapon_attach_hand_right');   // en vaisseau : rien en main
        return `<div class="rd-h ${dead ? 'dead' : ''}">${bodyHolo(z, 84)}<b>${name}</b><small>${dead ? '<em>MORT</em>' : ({ 1: 'À pied', 2: 'En EVA', 3: 'Assis' }[r.locomotion] || 'En jeu')}${worst ? ` · <span style="color:${TIER[worst[1]]}">T${worst[1]} ${ZONE_FR[worst[0]] || ''}</span>` : ''}</small>${inHand ? `<div class="rd-wep">${esc(inHand.name)}</div>` : ''}${gauge('Santé', r.health, hpCol(r.health))}</div>`;
    }
    function radar(rows, mine, meId, hasBody) {
        if (hasBody != null) bodyReady = !!hasBody;
        const here = mine?.location;
        const live = rows.filter((r) => r.profile_id !== meId && r.in_game && r.st?.[0] !== 'Hors ligne');
        const fireFirst = (a, b) => (underFire(b) ? 1 : 0) - (underFire(a) ? 1 : 0);
        const near = here ? live.filter((r) => r.location === here).sort(fireFirst) : [];
        const groups = {};
        live.filter((r) => !near.includes(r)).forEach((r) => {
            const k = [r.location, r.body, r.system].filter(Boolean).join(' · ') || 'Lieu inconnu';
            (groups[k] ||= []).push(r);
        });
        const section = (title, list) => `<article class="panel hd-card"><h2 class="hd-ct">${title} <span>${list.length}</span></h2><div class="rd-near">${list.sort(fireFirst).map(memberCard).join('')}</div></article>`;
        const parts = [];
        if (near.length) parts.push(section(`Près de vous · ${esc(here)}`, near));
        Object.entries(groups).sort((a, b) => b[1].length - a[1].length).forEach(([k, list]) => parts.push(section(esc(k), list)));
        const anyHolo = live.some((r) => r.holo);
        return `<div class="rd-wrap">${parts.length ? parts.join('') : '<article class="panel hd-card"><p class="hint">Aucun autre membre en jeu pour le moment.</p></article>'}
 <p class="hint">Vaisseaux redessinés sur ce PC à partir des fichiers du jeu. Un membre sous le feu passe en tête, encadré de rouge.</p>
 ${anyHolo ? fankitNote() : ''}</div>`;
    }

    /* ---------------------------------------------- Corpo en direct : tableau de bord */
    const QT_FR = { arret: 'Moteur coupé', pret: 'Saut prêt', chargement: 'Alignement du saut', saut: 'En saut', refroidissement: 'Refroidissement' };
    const LOCO_FR = { 1: 'À pied', 2: 'En EVA', 3: 'Assis' };
    function ago(t) {
        const s = Math.max(0, Math.round((Date.now() - new Date(t).getTime()) / 1000));
        return s < 60 ? `il y a ${s} s` : `il y a ${Math.round(s / 60)} min`;
    }
    function lbBar(label, v, col, extra = '') {
        const w = v == null ? 0 : Math.round(clamp(v) * 100);
        return `<div class="lb-bar"><span>${label}</span><i><b style="width:${w}%;background:${col}"></b></i><em>${v == null ? '—' : w + ' %'}${extra}</em></div>`;
    }
    // Nom brut du jeu (« Carryable_2H_… ») : pas affiché tel quel
    const rawName = (n) => !n || (/_/.test(n) && !/\s/.test(n));
    function boardCard(r, chosen, compact = false) {
        const name = esc(r.profiles?.pseudo || 'Membre');
        const dead = r.health != null && r.health <= 0.001;
        const fire = r.ship ? underFire(r) : null;
        const z = r.cards?.blessures?.z || {};
        const hurt = Object.entries(z).filter(([, t]) => TIER[t]).sort((a, b) => a[1] - b[1]);
        const inHand = (r.equipNames || []).find((e) => e.slot === 'weapon_attach_hand_right');
        const where = [r.location, r.body, r.system].filter(Boolean).filter((v, i, a) => a.indexOf(v) === i).join(' · ');
        // Visuel : vaisseau vu de dessus avec ses boucliers, ou silhouette avec ses blessures
        let vis;
        if (r.ship) {
            let ring = shieldRing(r.combat?.faces?.length ? r.combat.faces : null, r.shield);
            if (fire) fire.faces.forEach((i) => {
                const rr = 74, a0 = ((-135 + i * 90 + 4) * Math.PI) / 180, a1 = ((-45 + i * 90 - 4) * Math.PI) / 180;
                ring += `<path class="rd-hit" d="M${80 + rr * Math.cos(a0)} ${80 + rr * Math.sin(a0)} A${rr} ${rr} 0 0 1 ${80 + rr * Math.cos(a1)} ${80 + rr * Math.sin(a1)}" fill="none" stroke="#FF3B42" stroke-width="5" stroke-linecap="round"/>`;
            });
            vis = `<svg viewBox="0 0 160 160">${ring}<foreignObject x="30" y="30" width="100" height="100"><div xmlns="http://www.w3.org/1999/xhtml" class="hd-shield-in">${shipHolo(r.holo, r.ship, 'top', 100)}</div></foreignObject></svg>`;
        } else vis = `<div class="lb-body">${bodySvg(z, compact ? 46 : 66)}<i class="lb-base"></i></div>`;
        // Statut principal
        let chip, chipCls;
        if (dead) { chip = 'Mort'; chipCls = 'red'; }
        else if (fire) { chip = 'Sous le feu'; chipCls = 'red blink'; }
        else if (r.ship && r.qt_state === 'saut') { chip = 'En saut'; chipCls = 'blue'; }
        else if (r.ship) { chip = 'En vol'; chipCls = 'blue'; }
        else { chip = LOCO_FR[r.locomotion] || 'En jeu'; chipCls = 'green'; }
        // Lignes d'état
        const lines = [];
        if (r.ship) {
            lines.push(lbBar('Coque', r.hull, hpCol(r.hull), fire?.hull && fire.hullLoss ? ` <small class="lb-loss">−${Math.round(fire.hullLoss * 100)}</small>` : ''));
            lines.push(lbBar('Boucliers', r.shield, '#328BFF'));
        } else {
            lines.push(lbBar('Santé', r.health, hpCol(r.health)));
            if (r.oxygen != null && r.oxygen < 0.999) lines.push(lbBar('Oxygène', r.oxygen, r.oxygen < 0.25 ? '#E50914' : '#4FC3F7'));
        }
        const tags = [];
        if (fire) tags.push(`<span class="lb-tag red">Tirs : ${esc(fire.faces.length ? fire.faces.map((i) => FACE_FR[i]).join(' + ') : 'coque')}</span>`);
        if (r.ship && r.qt_state && r.qt_state !== 'arret') tags.push(`<span class="lb-tag blue">${QT_FR[r.qt_state] || esc(r.qt_state)}${r.qt_destination ? ` → ${esc(r.qt_destination)}` : ''}</span>`);
        if (hurt.length) tags.push(`<span class="lb-tag" style="--c:${TIER[hurt[0][1]]}">Blessure T${hurt[0][1]} · ${ZONE_FR[hurt[0][0]] || ''}${hurt.length > 1 ? ` +${hurt.length - 1}` : ''}</span>`);
        // En vaisseau : pas d'objet « en main » (le jeu garde le dernier objet tenu à pied)
        if (inHand && !r.ship) tags.push(rawName(inHand.name) ? '<span class="lb-tag">Porte un objet</span>' : `<span class="lb-tag green">En main : ${esc(inHand.name)}</span>`);
        // Infos choisies (solde, carburant, medpens…) : seulement celles que le membre partage et qui ne sont pas déjà affichées
        const SHOWN = new Set(['sante', 'coque', 'boucliers', 'saut', 'blessures', 'oxygene', 'lieu', 'systeme', 'nom', 'destination', 'posture']);
        const COL = { g: '#3DD68C', o: '#F5A524', r: '#FF3B42', b: '#6FB1FF', p: '#B98CFF', w: '#C9CED6' };
        // Le solde seulement pour ceux hors vaisseau (en vaisseau : contre-mesures à la place)
        const extras = (chosen || []).filter((id) => !SHOWN.has(id) && r.cards?.[id] && !(id === 'solde' && r.ship)).map((id) => {
            const c = r.cards[id];
            const SHORT = { carb_q: 'Quantique', hydrogene: 'Hydrogène' };
            return `<div class="lb-x ${id === 'solde' ? 'wide' : ''}"><span>${esc(SHORT[id] || c.l || id)}</span><b style="color:${COL[c.c] || '#fff'}">${esc(c.t ?? '—')}</b></div>`;
        });
        if (compact) return `<article class="lb-card mini ${fire ? 'fire' : ''} ${dead ? 'dead' : ''}">
 <div class="lb-vis ${r.ship ? 'ship' : 'foot'}">${vis}</div>
 <div class="lb-main">
  <header><b>${name}</b><span class="lb-chip ${chipCls}">${chip}</span></header>
  <div class="lb-sub">${r.ship ? `<strong>${esc(r.ship)}</strong>` : `<span>${esc(r.location || where || '')}</span>`}</div>
  ${lines[0] || ''}${r.ship ? lines[1] || '' : ''}
  ${fire ? tags[0] : hurt.length ? `<div class="lb-tags"><span class="lb-tag" style="--c:${TIER[hurt[0][1]]}">T${hurt[0][1]} · ${ZONE_FR[hurt[0][0]] || ''}</span></div>` : ''}
 </div>
</article>`;
        return `<article class="lb-card ${fire ? 'fire' : ''} ${dead ? 'dead' : ''}">
 <div class="lb-vis ${r.ship ? 'ship' : 'foot'}">${vis}</div>
 <div class="lb-main">
  <header><b>${name}</b><span class="lb-chip ${chipCls}">${chip}</span></header>
  <div class="lb-sub">${r.ship ? `<strong>${esc(r.ship)}</strong>` : ''}<span>${esc(where || 'Lieu inconnu')}</span></div>
  ${lines.join('')}
  ${tags.length ? `<div class="lb-tags">${tags.join('')}</div>` : ''}
  ${extras.length ? `<div class="lb-xs">${extras.join('')}</div>` : ''}
  <footer>${r.updated_at ? ago(r.updated_at) : ''}</footer>
 </div>
</article>`;
    }
    function board(rows, mine, meId, chosen, compact = false) {
        const live = rows.filter((r) => r.profile_id !== meId && r.in_game && r.st?.[0] !== 'Hors ligne');
        const dead = (r) => r.health != null && r.health <= 0.001;
        const hurt = (r) => Object.values(r.cards?.blessures?.z || {}).some((t) => TIER[t]);
        const fireN = live.filter((r) => r.ship && underFire(r)).length;
        const kpi = (n, label, cls = '') => `<div class="lb-kpi ${cls}"><b>${n}</b><span>${label}</span></div>`;
        const rank = (r) => (r.ship && underFire(r) ? 0 : dead(r) ? 1 : hurt(r) ? 2 : 3);
        const sortFn = (a, b) => rank(a) - rank(b) || (a.profiles?.pseudo || '').localeCompare(b.profiles?.pseudo || '', 'fr');
        const here = mine?.location;
        const groups = new Map();
        live.forEach((r) => {
            const k = here && r.location === here ? `Près de vous · ${here}` : [r.location, r.system].filter(Boolean).join(' · ') || 'Lieu inconnu';
            if (!groups.has(k)) groups.set(k, []);
            groups.get(k).push(r);
        });
        const order = [...groups.entries()].sort((a, b) => (b[0].startsWith('Près') ? 1 : 0) - (a[0].startsWith('Près') ? 1 : 0)
            || Math.min(...a[1].map(rank)) - Math.min(...b[1].map(rank)) || b[1].length - a[1].length || a[0].localeCompare(b[0], 'fr')); // ordre fixe : les cartes ne changent plus de place à chaque mise à jour
        const head = `<div class="lb-kpis">${kpi(live.length, 'en jeu')}${kpi(live.filter((r) => r.ship).length, 'en vaisseau')}${kpi(live.filter((r) => !r.ship).length, 'à pied')}${kpi(live.filter((r) => r.ship && r.qt_state === 'saut').length, 'en saut')}${kpi(fireN, 'sous le feu', fireN ? 'red' : '')}${kpi(live.filter((r) => hurt(r) && !dead(r)).length, 'blessés', live.some((r) => hurt(r) && !dead(r)) ? 'orange' : '')}${kpi(live.filter(dead).length, 'morts', live.some(dead) ? 'red' : '')}</div>`;
        const body = order.map(([k, list]) => `<section class="lb-group"><h3>${esc(k)} <span>${list.length}</span></h3><div class="lb-grid ${compact ? 'mini' : ''}">${list.sort(sortFn).map((r) => boardCard(r, chosen, compact)).join('')}</div></section>`).join('');
        return `<div class="lb-wrap">${head}${body || '<p class="hint">Aucun autre membre en jeu pour le moment.</p>'}</div>`;
    }

    // Combat : chaque membre envoie l'état de ses faces de bouclier et les coups reçus ces dernières secondes.
    // Une face qui baisse = des tirs arrivent de ce côté. La coque n'a qu'une valeur globale dans la télémétrie du jeu.
    const FACE_FR = ['avant', 'droite', 'arrière', 'gauche'];
    function underFire(r) {
        const c = r.combat; if (!c) return null;
        const now = Date.now(), recent = (t) => t && now - t < 12000;
        const faces = (c.hits || []).filter((h) => recent(h.t)).map((h) => h.f);
        const hull = recent(c.hullAt);
        return faces.length || hull ? { faces: [...new Set(faces)], hull, hullLoss: c.hullLoss } : null;
    }
    function shipCard(r, name) {
        const fire = underFire(r);
        const faces = r.combat?.faces?.length ? r.combat.faces : null;
        let ring = shieldRing(faces, r.shield);
        if (fire) fire.faces.forEach((i) => {
            const rr = 74, a0 = ((-135 + i * 90 + 4) * Math.PI) / 180, a1 = ((-45 + i * 90 - 4) * Math.PI) / 180;
            ring += `<path class="rd-hit" d="M${80 + rr * Math.cos(a0)} ${80 + rr * Math.sin(a0)} A${rr} ${rr} 0 0 1 ${80 + rr * Math.cos(a1)} ${80 + rr * Math.sin(a1)}" fill="none" stroke="#FF3B42" stroke-width="5" stroke-linecap="round"/>`;
        });
        const where = fire ? (fire.faces.length ? fire.faces.map((i) => FACE_FR[i]).join(' + ') : 'coque') : '';
        return `<div class="rd-h rd-ship ${fire ? 'fire' : ''}">${fire ? `<div class="rd-fire">SOUS LE FEU · ${esc(where)}</div>` : ''}
<div class="rd-shield"><svg viewBox="0 0 160 160">${ring}<foreignObject x="30" y="30" width="100" height="100"><div xmlns="http://www.w3.org/1999/xhtml" class="hd-shield-in">${shipHolo(r.holo, r.ship, 'top', 100)}</div></foreignObject></svg></div>
<b>${esc(r.ship)}</b><small>${name}</small><div class="hd-two"><div class="${fire?.hull ? 'rd-hullhit' : ''}">${gauge('Coque', r.hull, '#3DD68C', fire?.hull && fire.hullLoss ? `−${Math.round(fire.hullLoss * 100)} · ${pct(r.hull)}` : undefined)}</div>${gauge('Boucliers', r.shield, '#328BFF')}</div></div>`;
    }

    /** Hologramme d'un vaisseau avec ses boucliers par face et, en rouge, les faces touchées (page Raid). */
    function shipVis(r) {
        const fire = underFire(r);
        let ring = shieldRing(r.combat?.faces?.length ? r.combat.faces : null, r.shield);
        if (fire) fire.faces.forEach((i) => {
            const rr = 74, a0 = ((-135 + i * 90 + 4) * Math.PI) / 180, a1 = ((-45 + i * 90 - 4) * Math.PI) / 180;
            ring += `<path class="rd-hit" d="M${80 + rr * Math.cos(a0)} ${80 + rr * Math.sin(a0)} A${rr} ${rr} 0 0 1 ${80 + rr * Math.cos(a1)} ${80 + rr * Math.sin(a1)}" fill="none" stroke="#FF3B42" stroke-width="5" stroke-linecap="round"/>`;
        });
        return { svg: `<svg viewBox="0 0 160 160">${ring}<foreignObject x="30" y="30" width="100" height="100"><div xmlns="http://www.w3.org/1999/xhtml" class="hd-shield-in">${shipHolo(r.holo, r.ship, 'top', 100)}</div></foreignObject></svg>`,
            fire, where: fire ? (fire.faces.length ? fire.faces.map((i) => FACE_FR[i]).join(' + ') : 'coque') : '' };
    }

    function fankitNote() {
        return '';
    }

    window.ParallaxHud = { board, telBoard, _rotTest(yaw, clock) { rot.yaw = yaw; rot.clock = clock; drawRot(); },
        telemetry(p) { lastTel = p; if (p && p.bodyHolo != null) bodyReady = !!p.bodyHolo; if ($('.page[data-page="hud"]')?.classList.contains('is-active')) renderHud(); },
        injuries(p) { injuries = p; if ($('.page[data-page="hud"]')?.classList.contains('is-active')) renderHud(); },
        show() { renderHud(); },
        radar,
        shipVis,
        underFire,
        fankitNote
    };
})();
