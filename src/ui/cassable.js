/* ==========================================================================
   Parallax Signature — page « Cassable ? »
   Même calcul que la page du site (assets/js/mining-break.js) : garder les deux identiques.
   L'équipement arrive du programme (message « gear »), lu dans la base du site.
   ========================================================================== */
(function () {
    'use strict';
    const host = window.chrome && window.chrome.webview;
    const escapeHtml = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
    const $ = (s, r = document) => r.querySelector(s);
    const nf = (d = 0) => new Intl.NumberFormat('fr-FR', { maximumFractionDigits: d });
    const fr = (n, d = 0) => nf(d).format(n);
    const sg = (n, d = 1) => `${n > 0 ? '+' : n < 0 ? '−' : ''}${fr(Math.abs(n), d)}`;
    const num = (v) => { const s = String(v ?? '').replace(/\s/g, '').replace(',', '.'); return s === '' ? null : Number(s); };
    const KEY = 'parallax-cassable';

    const DECAY = 0.2;     // énergie perdue par kg et par seconde (miningglobalparams)
    const CAPACITY = 10;   // énergie à accumuler par kg (miningglobalparams)

    /** Vaisseaux de minage et leurs têtes d'origine (taille, tête par défaut, tête fixe). */
    const SHIPS = [
        { id: 'prospector', name: 'MISC Prospector', heads: [{ size: 1, head: 'Mining_Laser_GRIN_Arbor_S1' }] },
        { id: 'mole', name: 'Argo MOLE', heads: [1, 2, 3].map(() => ({ size: 2, head: 'Mining_Laser_GRIN_Arbor_S2' })) },
        { id: 'golem', name: 'Drake Golem', heads: [{ size: 1, head: 'Mining_Laser_DRAK_Golem_S1', locked: true }] }
    ];

    /** Nom lisible d'un équipement du wiki. */
    function gearName(g) {
        const m = /^mining_laser_(\w+?)_(\w+?)_s(\d)$/i.exec(g.name || '');
        if (m) return `${m[2].charAt(0).toUpperCase()}${m[2].slice(1)} S${m[3]}`;
        return g.name;
    }

    const pct = (v) => 1 + (Number(v) || 0) / 100;

    /** Une tête : puissance avec ses modules, facteurs de résistance et d'instabilité (×). */
    function headStats(head, modules, { withModules = true, actives = false } = {}) {
        let p = Number(head?.power) || 0;
        let rf = pct(head?.resistance);
        let inf = pct(head?.instability);
        if (withModules) {
            for (const m of modules) {
                if (!m || (m.active && !actives)) continue;
                p *= 1 + (Number(m.power_mod) || 0);
                rf *= pct(m.resistance);
                inf *= pct(m.instability);
            }
        }
        return { p, rf, inf };
    }

    /**
     * rock : { mass, resistance (en %), instability }
     * heads : [{ head, modules: [] }] (têtes allumées seulement)
     * gadget : équipement ou null
     */
    function breakCalc(rock, heads, gadget, { withModules = true, actives = false } = {}) {
        const mass = Number(rock.mass) || 0;
        const res0 = (Number(rock.resistance) || 0) / 100;
        const inst0 = Number(rock.instability) || 0;
        const rows = heads.filter((h) => h.head).map((h) => ({ ...h, x: headStats(h.head, h.modules, { withModules, actives }) }));
        const power = rows.reduce((s, r) => s + r.x.p, 0);
        const avg = (k) => (rows.length ? rows.reduce((s, r) => s + r.x[k] * r.x.p, 0) / (power || 1) : 1);
        const g = withModules && gadget ? gadget : null;
        const rFac = avg('rf') * pct(g?.resistance);
        const resFinal = Math.min(0.99, Math.max(0, res0 * rFac));
        const required = mass * DECAY / (1 - resFinal);
        const net = power * (1 - resFinal) - mass * DECAY;
        return {
            mass, res0, rFac, resFinal, power, required, rows,
            ok: rows.length > 0 && power >= required && mass > 0,
            chargeTime: net > 0 ? mass * CAPACITY / net : Infinity,
            instability: inst0 * avg('inf') * pct(g?.instability),
            maxMass: power * (1 - resFinal) / DECAY
        };
    }

    /** Masse max cassable pour une résistance de départ donnée (0 à 1). */
    const maxMassAt = (power, rFac, res) => power * (1 - Math.min(0.99, Math.max(0, res * rFac))) / DECAY;

    let started = false;
    // Chargé à la première ouverture de la page
    document.addEventListener('click', (e) => {
        const b = e.target.closest('.side-link[data-page="cassable"]');
        if (b && host) host.postMessage({ type: 'gearLoad' });
    });
    function receive(msg) {
        if (!msg || msg.type !== 'gear' || started) return;
        const p = msg.payload || {};
        started = true;
        init(p.gear || [], p.sigs || []);
    }
    if (host) host.addEventListener('message', (e) => receive(e.data));
    window.__cassableReceive = receive; // utilisé pour les tests de rendu

    function init(gear, sigs) {
        const all = gear || [];
        const byClass = new Map(all.map((g) => [g.class_name, g]));
        const heads = all.filter((g) => g.kind === 'head').sort((a, b) => a.size - b.size || gearName(a).localeCompare(gearName(b)));
        const modules = all.filter((g) => g.kind === 'module').sort((a, b) => gearName(a).localeCompare(gearName(b)));
        const gadgets = all.filter((g) => g.kind === 'gadget').sort((a, b) => gearName(a).localeCompare(gearName(b)));
        const lockedHeads = new Set(SHIPS.flatMap((s) => s.heads.filter((h) => h.locked).map((h) => h.head)));
        const shipOf = (id) => SHIPS.find((s) => s.id === id);

        const version = all.map((g) => g.game_version).find(Boolean);
        $('[data-role="ck-gear-info"]').textContent = all.length
            ? `${heads.length} têtes, ${modules.length} modules, ${gadgets.length} gadgets${version ? ` · données du jeu ${version}` : ''}`
            : 'équipement en cours de chargement';

        // ---------- État (gardé dans le navigateur) ----------
        const fresh = (shipId) => {
            const s = shipOf(shipId);
            return { ship: shipId, heads: s.heads.map((h) => ({ head: h.head, on: true, mods: [] })) };
        };
        let state = { mass: '', res: '', inst: '', sig: '', gadget: '', actives: false, team: [fresh('prospector')] };
        try {
            const saved = JSON.parse(localStorage.getItem(KEY) || 'null');
            if (saved && Array.isArray(saved.team)) state = { ...state, ...saved, team: saved.team.filter((t) => shipOf(t.ship)) };
        } catch { /* pas de sauvegarde lisible */ }
        const save = () => { try { localStorage.setItem(KEY, JSON.stringify(state)); } catch { /* navigateur privé */ } };

        // ---------- Formulaire du rocher ----------
        const inputs = { mass: $('#ck-mass'), res: $('#ck-res'), inst: $('#ck-inst'), sig: $('#ck-sig') };
        for (const [k, el] of Object.entries(inputs)) {
            el.value = state[k] ?? '';
            el.addEventListener('input', () => { state[k] = el.value; save(); render(); });
        }

        // Signature radar → minerai probable (signature d'un rocher × nombre de rochers)
        function signatureText() {
            const v = num(state.sig);
            if (!v || !(sigs || []).length) return '';
            const hits = [];
            for (const s of sigs) {
                const one = Number(s.signature);
                if (!one) continue;
                const n = Math.round(v / one);
                if (n >= 1 && n <= 12 && Math.abs(v - n * one) <= Math.max(2, one * 0.002)) hits.push(`<b>${escapeHtml(s.resource_name)}</b>${n > 1 ? ` ×${n}` : ''}`);
            }
            return hits.length ? `Minerai probable : ${hits.join(' ou ')}` : 'Signature inconnue';
        }

        // ---------- Équipe ----------
        $('[data-role="ck-add-ship"]').innerHTML = SHIPS.map((s) => `<option value="${s.id}">${escapeHtml(s.name)} (${s.heads.length} tête${s.heads.length > 1 ? 's' : ''})</option>`).join('');
        $('[data-role="ck-gadget"]').innerHTML = '<option value="">Aucun</option>' + gadgets.map((g) => `<option value="${g.class_name}">${escapeHtml(gearName(g))}</option>`).join('');
        $('[data-role="ck-gadget"]').value = state.gadget || '';
        $('[data-role="ck-actives"]').checked = !!state.actives;

        const modLabel = (m) => `${gearName(m)}${m.active ? ' (actif)' : ''}`;
        function headOptions(size, current, locked) {
            if (locked) return `<option value="${current}">${escapeHtml(gearName(byClass.get(current) || { name: current }))}</option>`;
            return heads.filter((h) => h.size === size && !lockedHeads.has(h.class_name))
                .map((h) => `<option value="${h.class_name}"${h.class_name === current ? ' selected' : ''}>${escapeHtml(gearName(h))} (S${h.size})</option>`).join('');
        }
        function modOptions(current, k) {
            return `<option value="">Module ${k + 1} : vide</option>` + modules.map((m) =>
                `<option value="${m.class_name}"${m.class_name === current ? ' selected' : ''}>${escapeHtml(modLabel(m))}</option>`).join('');
        }

        function renderTeam() {
            const box = $('[data-role="ck-ships"]');
            box.innerHTML = state.team.length ? state.team.map((t, i) => {
                const ship = shipOf(t.ship);
                return `<div class="ck-ship"><div class="ck-ship-h"><strong>${escapeHtml(ship.name)}</strong><small>${ship.heads.length} tête${ship.heads.length > 1 ? 's' : ''}</small>
                    <button type="button" data-remove="${i}" aria-label="Retirer ${escapeHtml(ship.name)}">✕</button></div>
                    ${t.heads.map((h, j) => {
                        const def = ship.heads[j];
                        const head = byClass.get(h.head);
                        const slots = Number(head?.slots) || 0;
                        const mods = Array.from({ length: slots }, (_, k) => h.mods[k] || '');
                        const x = head ? breakCalc({ mass: 0 }, [{ head, modules: mods.map((c) => byClass.get(c)) }], null, { actives: state.actives }).power : 0;
                        return `<div class="ck-head${h.on ? '' : ' is-off'}">
                            <button class="ck-sw" type="button" data-toggle="${i}:${j}" aria-pressed="${h.on}" aria-label="Allumer ou éteindre la tête ${j + 1}"></button>
                            <select class="input" data-head="${i}:${j}" aria-label="Tête ${j + 1}"${def.locked ? ' disabled' : ''}>${headOptions(def.size, h.head, def.locked)}</select>
                            <span class="pw">${head ? fr(x) : '—'}</span>
                            ${slots ? `<div class="ck-mods">${mods.map((c, k) => `<select class="input" data-mod="${i}:${j}:${k}" aria-label="Module ${k + 1}">${modOptions(c, k)}</select>`).join('')}</div>`
                                : '<div class="ck-mods"><span class="ck-locked">Pas d’emplacement de module</span></div>'}
                        </div>`;
                    }).join('')}</div>`;
            }).join('') : '<p class="ck-empty">Ajoutez un vaisseau pour commencer.</p>';
            const nbHeads = state.team.reduce((s, t) => s + t.heads.length, 0);
            $('[data-role="ck-team-count"]').textContent = `${state.team.length} vaisseau${state.team.length > 1 ? 'x' : ''} · ${nbHeads} tête${nbHeads > 1 ? 's' : ''}`;
        }

        $('[data-role="ck-ships"]').addEventListener('change', (e) => {
            const t = e.target;
            if (t.dataset.head) {
                const [i, j] = t.dataset.head.split(':').map(Number);
                state.team[i].heads[j] = { ...state.team[i].heads[j], head: t.value, mods: [] };
            } else if (t.dataset.mod) {
                const [i, j, k] = t.dataset.mod.split(':').map(Number);
                const mods = [...state.team[i].heads[j].mods];
                mods[k] = t.value;
                state.team[i].heads[j].mods = mods;
            } else return;
            save(); renderTeam(); render();
        });
        $('[data-role="ck-ships"]').addEventListener('click', (e) => {
            const rm = e.target.closest('[data-remove]');
            const tg = e.target.closest('[data-toggle]');
            if (rm) state.team.splice(Number(rm.dataset.remove), 1);
            else if (tg) {
                const [i, j] = tg.dataset.toggle.split(':').map(Number);
                state.team[i].heads[j].on = !state.team[i].heads[j].on;
            } else return;
            save(); renderTeam(); render();
        });
        $('[data-action="ck-add-ship"]').addEventListener('click', () => {
            state.team.push(fresh($('[data-role="ck-add-ship"]').value));
            save(); renderTeam(); render();
        });
        $('[data-role="ck-gadget"]').addEventListener('change', (e) => { state.gadget = e.target.value; save(); render(); });
        $('[data-role="ck-actives"]').addEventListener('change', (e) => { state.actives = e.target.checked; save(); renderTeam(); render(); });

        // ---------- Calcul et affichage ----------
        function activeHeads() {
            return state.team.flatMap((t) => {
                const ship = shipOf(t.ship);
                return t.heads.filter((h) => h.on && byClass.get(h.head)).map((h) => ({
                    ship: ship.name, head: byClass.get(h.head),
                    modules: h.mods.slice(0, Number(byClass.get(h.head).slots) || 0).map((c) => byClass.get(c)).filter(Boolean)
                }));
            });
        }

        function render() {
            $('[data-role="ck-sig-out"]').innerHTML = signatureText();
            const rock = { mass: num(state.mass) || 0, resistance: num(state.res) || 0, instability: num(state.inst) || 0 };
            const hs = activeHeads();
            const gadget = byClass.get(state.gadget) || null;
            const c = breakCalc(rock, hs, gadget, { actives: state.actives });
            const base = breakCalc(rock, hs, null, { withModules: false });
            renderVerdict(c, rock);
            renderChart(c, base, rock);
            $('[data-role="ck-detail"]').innerHTML = c.rows.length ? c.rows.map((r) => `<tr>
                <td>${escapeHtml(gearName(r.head))}<br><small>${escapeHtml(r.ship)}${r.modules.length ? ` · ${r.modules.map((m) => escapeHtml(gearName(m))).join(', ')}` : ''}</small></td>
                <td class="n">${fr(r.x.p)}</td><td class="n">${sg((r.x.rf - 1) * 100)} %</td><td class="n">${sg((r.x.inf - 1) * 100)} %</td>
                <td class="n">${fr(r.x.p / (c.power || 1) * 100)} %</td></tr>`).join('')
                : '<tr><td colspan="5" class="muted">Aucune tête allumée.</td></tr>';
        }

        function renderVerdict(c, rock) {
            const box = $('[data-role="ck-verdict"]');
            if (!c.rows.length || !rock.mass) {
                box.className = 'ck-verdict';
                box.innerHTML = `<div class="v-top"><div><span class="v-lab">Verdict</span><h2>—</h2><p>${c.rows.length
                    ? 'Entrez la masse et la résistance indiquées par votre scanner.' : 'Ajoutez un vaisseau et allumez au moins une tête.'}</p></div></div>`;
                return;
            }
            const pctPower = c.power ? c.required / c.power * 100 : Infinity;
            const margin = c.ok ? (c.power / c.required - 1) * 100 : -(1 - c.power / c.required) * 100;
            const scale = Math.max(c.power, c.required, 1);
            box.className = `ck-verdict ${c.ok ? 'is-ok' : 'is-ko'}`;
            box.innerHTML = `<div class="v-top"><div><span class="v-lab">Verdict</span><h2>${c.ok ? 'Cassable' : 'Pas assez de puissance'}</h2>
                    <p>${c.ok ? `Montez la puissance à <b>${fr(pctPower)} %</b> environ, puis restez dans la fenêtre optimale.`
                        : `Il manque <b>${fr(c.required - c.power)}</b> de puissance : ajoutez un vaisseau, un module ou un gadget qui baisse la résistance.`}</p></div>
                    <div class="v-m"><b>${sg(margin, 0)} %</b><small>marge</small></div></div>
                <div class="ck-gauge"><i style="width:${Math.min(100, c.required / scale * 100)}%"></i><span style="left:${Math.min(99.5, c.power / scale * 100)}%"></span></div>
                <div class="ck-gl"><span>Puissance nécessaire <b>${fr(c.required)}</b></span><span>Votre équipe <b>${fr(c.power)}</b></span></div>
                <div class="ck-kv"><div><i>Résistance finale</i><b>${fr(c.resFinal * 100, 1)} %</b></div><div><i>Instabilité modifiée</i><b>${fr(c.instability)}</b></div>
                    <div><i>Temps de charge</i><b>${c.chargeTime === Infinity ? '—' : `${fr(c.chargeTime)} s`}</b></div>
                    <div><i>Masse max à cette résistance</i><b>${fr(c.maxMass)} kg</b></div></div>`;
        }

        function renderChart(c, base, rock) {
            const box = $('[data-role="ck-chart"]');
            if (!c.rows.length) { box.innerHTML = ''; return; }
            const W = 600, H = 250, L = 56, R = 26, T = 14, B = 30;
            const pts = (calc) => Array.from({ length: 51 }, (_, k) => { const r = k / 50; return [r, maxMassAt(calc.power, calc.rFac, r)]; });
            const top = Math.max(1, ...pts(c).map((p) => p[1]), ...pts(base).map((p) => p[1]), rock.mass * 1.15);
            const yMax = Math.ceil(top / 5000) * 5000;
            const X = (r) => L + r * (W - L - R);
            const Y = (m) => T + (1 - Math.min(m, yMax) / yMax) * (H - T - B);
            const line = (ps) => ps.map((p, k) => `${k ? 'L' : 'M'}${X(p[0]).toFixed(1)} ${Y(p[1]).toFixed(1)}`).join(' ');
            const main = pts(c);
            const grid = [0, 0.25, 0.5, 0.75, 1].map((f) => `<line x1="${L}" x2="${W - R}" y1="${Y(yMax * f)}" y2="${Y(yMax * f)}" stroke="rgba(255,255,255,.06)"/>
                <text x="${L - 6}" y="${Y(yMax * f) + 4}" text-anchor="end">${fr(yMax * f)}</text>`).join('');
            const xs = [0, 0.25, 0.5, 0.75, 1].map((f) => `<text x="${X(f)}" y="${H - 8}" text-anchor="middle">${fr(f * 100)} %</text>`).join('');
            const dot = rock.mass ? `<circle cx="${X(Math.min(1, c.res0))}" cy="${Y(rock.mass)}" r="7" fill="${c.ok ? '#4ADE80' : '#F87171'}" stroke="#0b0d10" stroke-width="3"/>
                <text x="${X(Math.min(1, c.res0)) + 12}" y="${Y(rock.mass) - 6}" fill="#fff" font-size="12">Votre rocher</text>` : '';
            box.className = 'ck-chart';
            box.innerHTML = `<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="Masse maximale cassable selon la résistance du rocher">
                <g font-size="11" fill="#8C9199">${grid}${xs}</g>
                <path d="${line(main)} L${X(1)} ${Y(0)} L${X(0)} ${Y(0)} Z" fill="rgba(229,9,20,.12)"/>
                <path d="${line(main)}" stroke="#E50914" stroke-width="2.5" fill="none"/>
                <path d="${line(pts(base))}" stroke="#E50914" stroke-width="1.5" stroke-dasharray="5 5" fill="none" opacity=".6"/>
                ${dot}</svg>`;
        }

        renderTeam();
        render();
    }

})();
