/* ==========================================================================
   Parallax Signature — page « Cassable ? »
   Copie de assets/js/mining-break.js et assets/js/cassable-core.js du site :
   garder les deux identiques. Les données passent par le programme (messages).
   ========================================================================== */
(function () {
    'use strict';
    const host = window.chrome && window.chrome.webview;
    /* ==========================================================================
       PARALLAX SOLUTIONS — Calcul « est-ce que je peux casser ce rocher ? »
       Formule et calibration : SC France (sc-france.com), avec son accord.
       Estimation : le rocher perd masse × DECAY d'énergie par seconde ; l'énergie
       qui entre est réduite par la résistance, elle-même modifiée par les têtes
       (moyenne pondérée par leur puissance), leurs modules et le gadget.
       Ce fichier ne dépend de rien : le programme Parallax Signature reprend le même.
       ========================================================================== */

    const DECAY = 0.2;     // énergie perdue par kg et par seconde (miningglobalparams)
    const CAPACITY = 10;   // énergie à accumuler par kg (miningglobalparams)

    /** Vaisseaux de minage et leurs têtes d'origine (taille, tête par défaut, tête fixe). */
    const SHIPS = [
        { id: 'prospector', name: 'MISC Prospector', heads: [{ size: 1, head: 'Mining_Laser_GRIN_Arbor_S1' }] },
        { id: 'mole', name: 'Argo MOLE', heads: [1, 2, 3].map(() => ({ size: 2, head: 'Mining_Laser_GRIN_Arbor_S2' })) },
        { id: 'golem', name: 'Drake Golem', heads: [{ size: 1, head: 'Mining_Laser_DRAK_Golem_S1', locked: true }] },
        { id: 'hyun', name: 'Gatac Hyūn', heads: [{ size: 1, head: 'Mining_Laser_GRIN_Arbor_S1' }] }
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

    /* ==========================================================================
       PARALLAX SOLUTIONS — Page « Cassable ? » : logique commune au site et au
       programme Parallax Signature (le programme en reprend une copie : garder
       les deux identiques).
       api : { listLoadouts(), saveLoadout({ id, name, ship, heads, isDefault }) → id,
               deleteLoadout(id) } — chacune renvoie une promesse.
       ========================================================================== */


    function startCassable({ gear, sigs, api, root = document, storageKey = 'parallax-cassable' }) {
        const $ = (s, r = root) => r.querySelector(s);
        const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
        const fr = (n, d = 0) => new Intl.NumberFormat('fr-FR', { maximumFractionDigits: d }).format(n);
        const sg = (n, d = 1) => `${n > 0 ? '+' : n < 0 ? '−' : ''}${fr(Math.abs(n), d)}`;
        const num = (v) => { const s = String(v ?? '').replace(/\s/g, '').replace(',', '.'); return s === '' ? null : Number(s); };

        const all = gear || [];
        const byClass = new Map(all.map((g) => [g.class_name, g]));
        const sortByName = (a, b) => gearName(a).localeCompare(gearName(b));
        const heads = all.filter((g) => g.kind === 'head').sort((a, b) => a.size - b.size || sortByName(a, b));
        const modules = all.filter((g) => g.kind === 'module').sort(sortByName);
        const gadgets = all.filter((g) => g.kind === 'gadget').sort(sortByName);
        const lockedHeads = new Set(SHIPS.flatMap((s) => s.heads.filter((h) => h.locked).map((h) => h.head)));
        const shipOf = (id) => SHIPS.find((s) => s.id === id) || SHIPS[0];

        const version = all.map((g) => g.game_version).find(Boolean);
        const info = $('[data-role="gear-info"]');
        if (info) info.textContent = all.length
            ? `${heads.length} têtes, ${modules.length} modules, ${gadgets.length} gadgets${version ? ` · données du jeu ${version}` : ''}`
            : 'équipement indisponible';

        // ---------- État de la page (gardé sur cet appareil) ----------
        let state = { mass: '', res: '', inst: '', sig: '', gadget: '', actives: false, moleCrew: 3, selected: null };
        try { state = { ...state, ...JSON.parse(localStorage.getItem(storageKey) || '{}') }; } catch { /* rien */ }
        delete state.team; // ancienne version de la page
        const save = () => { try { localStorage.setItem(storageKey, JSON.stringify(state)); } catch { /* rien */ } };

        let loadouts = [];
        let editing = null; // { id, name, ship, heads: [{ head, mods }], isDefault }

        // ---------- Rocher ----------
        const inputs = { mass: $('#ck-mass'), res: $('#ck-res'), inst: $('#ck-inst'), sig: $('#ck-sig') };
        for (const [k, el] of Object.entries(inputs)) {
            el.value = state[k] ?? '';
            el.addEventListener('input', () => { state[k] = el.value; save(); render(); });
        }
        function signatureText() {
            const v = num(state.sig);
            if (!v || !(sigs || []).length) return '';
            const hits = [];
            for (const s of sigs) {
                const one = Number(s.signature);
                if (!one) continue;
                const n = Math.round(v / one);
                if (n >= 1 && n <= 12 && Math.abs(v - n * one) <= Math.max(2, one * 0.002)) hits.push(`<b>${esc(s.resource_name)}</b>${n > 1 ? ` ×${n}` : ''}`);
            }
            return hits.length ? `Minerai probable : ${hits.join(' ou ')}` : 'Signature inconnue';
        }

        // ---------- Gadget et modules actifs ----------
        $('[data-role="gadget"]').innerHTML = '<option value="">Aucun</option>' + gadgets.map((g) => `<option value="${g.class_name}">${esc(gearName(g))}</option>`).join('');
        $('[data-role="gadget"]').value = state.gadget || '';
        $('[data-role="actives"]').checked = !!state.actives;
        $('[data-role="gadget"]').addEventListener('change', (e) => { state.gadget = e.target.value; save(); render(); });
        $('[data-role="actives"]').addEventListener('change', (e) => { state.actives = e.target.checked; save(); renderList(); renderEditor(); render(); });
        // Ancien réglage « MOLE en solo » (case à cocher) → 1 opérateur
        if (state.moleSolo === true && !state.moleCrewSet) state.moleCrew = 1;
        delete state.moleSolo;
        if (![1, 2, 3].includes(state.moleCrew)) state.moleCrew = 3;
        const crewBox = $('[data-role="mole-crew"]');
        const paintCrew = () => crewBox?.querySelectorAll('button[data-crew]').forEach((b) => {
            const on = Number(b.dataset.crew) === state.moleCrew;
            b.classList.toggle('is-on', on);
            b.setAttribute('aria-pressed', String(on));
        });
        if (crewBox) {
            paintCrew();
            crewBox.addEventListener('click', (e) => {
                const b = e.target.closest('button[data-crew]');
                if (!b) return;
                state.moleCrew = Number(b.dataset.crew);
                state.moleCrewSet = true;
                paintCrew(); save(); render();
            });
        }

        // ---------- Loadouts ----------
        const headsOf = (lo) => {
            const ship = shipOf(lo.ship);
            return ship.heads.map((def, j) => {
                const h = (lo.heads || [])[j] || {};
                const head = byClass.get(def.locked ? def.head : (h.head || def.head)) || byClass.get(def.head);
                const slots = Number(head?.slots) || 0;
                return { ship: ship.name, head, modules: (h.mods || []).slice(0, slots).map((c) => byClass.get(c)).filter(Boolean) };
            }).filter((h) => h.head);
        };
        const powerOf = (lo) => breakCalc({ mass: 0 }, headsOf(lo), null, { actives: state.actives }).power;
        function summary(lo) {
            const hs = headsOf(lo);
            const parts = new Map();
            for (const h of hs) {
                const k = `${gearName(h.head)}${h.modules.length ? ` + ${h.modules.map(gearName).join(', ')}` : ''}`;
                parts.set(k, (parts.get(k) || 0) + 1);
            }
            return `${shipOf(lo.ship).name} · ${[...parts].map(([k, n]) => `${n > 1 ? `${n} × ` : ''}${k}`).join(' / ')}`;
        }
        const selected = () => loadouts.find((l) => l.id === state.selected) || null;

        function renderList() {
            const box = $('[data-role="lo-list"]');
            box.innerHTML = (loadouts.length ? '' : '<p class="ck-lo-empty">Enregistrez vos vaisseaux de minage pour les retrouver ici, sur le site et dans Parallax Signature.</p>')
                + loadouts.map((lo) => `<button type="button" class="ck-lo${lo.id === state.selected ? ' is-on' : ''}" data-lo="${lo.id}" aria-pressed="${lo.id === state.selected}">
                    <span class="ck-lo-n">${esc(lo.name)}${lo.is_default ? '<span class="star" title="Par défaut">★</span>' : ''}</span>
                    <span class="ck-lo-s">${esc(summary(lo))}</span><span class="ck-lo-p">${fr(powerOf(lo))}</span></button>`).join('')
                + (loadouts.length < 20 ? '<button type="button" class="ck-lo ck-lo-new" data-action="lo-new">+ Nouveau loadout</button>' : '');
            $('[data-role="lo-actions"]').hidden = !selected();
            const wrap = $('[data-role="mole-crew-wrap"]');
            if (wrap) wrap.hidden = selected()?.ship !== 'mole';
        }

        $('[data-role="lo-list"]').addEventListener('click', (e) => {
            const b = e.target.closest('[data-lo]');
            if (b) { state.selected = b.dataset.lo; save(); renderList(); render(); return; }
            if (e.target.closest('[data-action="lo-new"]')) openEditor(null);
        });
        $('[data-action="lo-edit"]').addEventListener('click', () => { if (selected()) openEditor(selected()); });
        $('[data-action="lo-dup"]').addEventListener('click', () => {
            const lo = selected();
            if (lo) openEditor({ ...lo, id: null, name: `${lo.name} (copie)`.slice(0, 60), is_default: false });
        });

        // ---------- Éditeur ----------
        const editor = $('[data-role="lo-editor"]');
        $('[data-role="lo-ship"]').innerHTML = SHIPS.map((s) => `<option value="${s.id}">${esc(s.name)} (${s.heads.length} tête${s.heads.length > 1 ? 's' : ''})</option>`).join('');
        const freshHeads = (shipId) => shipOf(shipId).heads.map((h) => ({ head: h.head, mods: [] }));

        function openEditor(lo, quiet = false) {
            editing = lo
                ? { id: lo.id, name: lo.name, ship: lo.ship, isDefault: !!lo.is_default, heads: shipOf(lo.ship).heads.map((_, j) => ({ head: lo.heads?.[j]?.head || shipOf(lo.ship).heads[j].head, mods: [...(lo.heads?.[j]?.mods || [])] })) }
                : { id: null, name: '', ship: 'prospector', isDefault: loadouts.length === 0, heads: freshHeads('prospector') };
            $('[data-role="lo-edit-title"]').textContent = editing.id ? 'Modifier le loadout' : 'Nouveau loadout';
            $('[data-role="lo-name"]').value = editing.name;
            $('[data-role="lo-ship"]').value = editing.ship;
            $('[data-role="lo-default"]').checked = editing.isDefault;
            $('[data-action="lo-delete"]').hidden = !editing.id;
            $('[data-role="lo-error"]').textContent = '';
            editor.hidden = false;
            renderEditor();
            if (quiet) return;
            editor.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
            $('[data-role="lo-name"]').focus();
        }
        const closeEditor = () => { editing = null; editor.hidden = true; };

        function headOptions(size, current, locked) {
            if (locked) return `<option value="${current}">${esc(gearName(byClass.get(current) || { name: current }))}</option>`;
            return heads.filter((h) => h.size === size && !lockedHeads.has(h.class_name))
                .map((h) => `<option value="${h.class_name}"${h.class_name === current ? ' selected' : ''}>${esc(gearName(h))} (S${h.size})</option>`).join('');
        }
        const modOptions = (current, k) => `<option value="">Module ${k + 1} : vide</option>` + modules.map((m) =>
            `<option value="${m.class_name}"${m.class_name === current ? ' selected' : ''}>${esc(gearName(m))}${m.active ? ' (actif)' : ''}</option>`).join('');

        function renderEditor() {
            if (!editing) return;
            const ship = shipOf(editing.ship);
            $('[data-role="lo-heads"]').innerHTML = ship.heads.map((def, j) => {
                const h = editing.heads[j];
                const head = byClass.get(def.locked ? def.head : h.head);
                const slots = Number(head?.slots) || 0;
                const mods = Array.from({ length: slots }, (_, k) => h.mods[k] || '');
                const p = head ? breakCalc({ mass: 0 }, [{ head, modules: mods.map((c) => byClass.get(c)).filter(Boolean) }], null, { actives: state.actives }).power : 0;
                return `<div class="ck-ship"><div class="ck-ship-h"><strong>Tête ${j + 1}</strong><small>taille ${def.size}${slots ? ` · ${slots} emplacement${slots > 1 ? 's' : ''}` : ''}</small></div>
                    <div class="ck-head"><span class="ck-head-n">S${def.size}</span>
                    <select class="input" data-ehead="${j}" aria-label="Tête ${j + 1}"${def.locked ? ' disabled' : ''}>${headOptions(def.size, def.locked ? def.head : h.head, def.locked)}</select>
                    <span class="pw">${head ? fr(p) : '—'}</span>
                    <div class="ck-mods">${slots ? mods.map((c, k) => `<select class="input" data-emod="${j}:${k}" aria-label="Tête ${j + 1}, module ${k + 1}">${modOptions(c, k)}</select>`).join('')
                        : '<span class="ck-locked">Pas d’emplacement de module</span>'}</div></div></div>`;
            }).join('');
        }

        $('[data-role="lo-ship"]').addEventListener('change', (e) => { editing.ship = e.target.value; editing.heads = freshHeads(editing.ship); renderEditor(); });
        $('[data-role="lo-heads"]').addEventListener('change', (e) => {
            const t = e.target;
            if (t.dataset.ehead) { editing.heads[Number(t.dataset.ehead)] = { head: t.value, mods: [] }; }
            else if (t.dataset.emod) { const [j, k] = t.dataset.emod.split(':').map(Number); editing.heads[j].mods[k] = t.value; }
            renderEditor();
        });
        $('[data-action="lo-cancel"]').addEventListener('click', closeEditor);
        $('[data-action="lo-save"]').addEventListener('click', async () => {
            const name = $('[data-role="lo-name"]').value.trim();
            const err = $('[data-role="lo-error"]');
            if (!name) { err.textContent = 'Donnez un nom à ce loadout.'; return; }
            const ship = shipOf(editing.ship);
            const payload = {
                id: editing.id, name, ship: editing.ship, isDefault: $('[data-role="lo-default"]').checked,
                heads: ship.heads.map((def, j) => {
                    const head = def.locked ? def.head : editing.heads[j].head;
                    const slots = Number(byClass.get(head)?.slots) || 0;
                    return { head, mods: editing.heads[j].mods.slice(0, slots).map((m) => m || '') };
                })
            };
            const btn = $('[data-action="lo-save"]');
            btn.disabled = true;
            err.textContent = '';
            try {
                const id = await api.saveLoadout(payload);
                loadouts = await api.listLoadouts();
                state.selected = id || state.selected;
                save(); closeEditor(); renderList(); render();
            } catch (ex) {
                err.textContent = `Enregistrement impossible : ${ex?.message || ex}`;
            } finally { btn.disabled = false; }
        });
        $('[data-action="lo-delete"]').addEventListener('click', async () => {
            if (!editing?.id || !window.confirm(`Supprimer le loadout « ${editing.name} » ?`)) return;
            try {
                await api.deleteLoadout(editing.id);
                loadouts = await api.listLoadouts();
                if (state.selected === editing.id) state.selected = (loadouts.find((l) => l.is_default) || loadouts[0])?.id || null;
                save(); closeEditor(); renderList(); render();
            } catch (ex) {
                $('[data-role="lo-error"]').textContent = `Suppression impossible : ${ex?.message || ex}`;
            }
        });

        // ---------- Calcul et affichage ----------
        function render() {
            $('[data-role="sig-out"]').innerHTML = signatureText();
            const rock = { mass: num(state.mass) || 0, resistance: num(state.res) || 0, instability: num(state.inst) || 0 };
            const lo = selected();
            const hs = lo ? headsOf(lo) : [];
            const gadget = byClass.get(state.gadget) || null;
            // MOLE avec 1 ou 2 opérateurs : seules autant de têtes que d'opérateurs tirent.
            // On teste chaque combinaison possible et on conseille la meilleure.
            let solo = null;
            const crew = lo?.ship === 'mole' ? Math.min(state.moleCrew || 3, hs.length) : hs.length;
            if (lo?.ship === 'mole' && crew < hs.length) {
                const combos = [];
                const pick = (start, cur) => {
                    if (cur.length === crew) { combos.push([...cur]); return; }
                    for (let j = start; j < hs.length; j++) { cur.push(j); pick(j + 1, cur); cur.pop(); }
                };
                pick(0, []);
                const each = combos.map((js) => ({ js, hs: js.map((j) => hs[j]), c: breakCalc(rock, js.map((j) => hs[j]), gadget, { actives: state.actives }) }));
                const best = [...each].sort((a, b) => (b.c.ok - a.c.ok) || (b.c.power / (b.c.required || 1) - a.c.power / (a.c.required || 1)))[0];
                solo = { crew, each, best };
            }
            const used = solo ? solo.best.hs : hs;
            const c = breakCalc(rock, used, gadget, { actives: state.actives });
            const base = breakCalc(rock, used, null, { withModules: false });
            renderVerdict(c, rock, !!lo, solo);
            renderChart(c, base, rock);
            const last = $('[data-role="detail-last"]');
            if (last) last.textContent = solo && rock.mass ? 'Marge' : 'Part';
            if (solo && rock.mass) {
                $('[data-role="detail"]').innerHTML = solo.each.map((e) => `<tr${e === solo.best ? ' class="is-best"' : ''}>
                    <td>${crewLabel(e.js)}<br><small>${e.hs.map((h) => esc(gearName(h.head)) + (h.modules.length ? ` (${h.modules.map((m) => esc(gearName(m))).join(', ')})` : '')).join(' + ')}</small></td>
                    <td class="n">${fr(e.c.power)}</td><td class="n">${fr(e.c.resFinal * 100, 1)} %</td><td class="n">${fr(e.c.instability)}</td>
                    <td class="n">${e.c.ok ? `${sg((e.c.power / e.c.required - 1) * 100, 0)} %` : 'trop faible'}</td></tr>`).join('');
                return;
            }
            $('[data-role="detail"]').innerHTML = c.rows.length ? c.rows.map((r) => `<tr>
                <td>${esc(gearName(r.head))}<br><small>${esc(r.ship)}${r.modules.length ? ` · ${r.modules.map((m) => esc(gearName(m))).join(', ')}` : ''}</small></td>
                <td class="n">${fr(r.x.p)}</td><td class="n">${sg((r.x.rf - 1) * 100)} %</td><td class="n">${sg((r.x.inf - 1) * 100)} %</td>
                <td class="n">${fr(r.x.p / (c.power || 1) * 100)} %</td></tr>`).join('')
                : '<tr><td colspan="5" class="muted">Choisissez un loadout.</td></tr>';
        }

        // « Tête 2 », « Têtes 1 et 3 » ; avec article : « la Tête 2 », « les Têtes 1 et 3 »
        function crewLabel(js, article = false) {
            const n = js.map((j) => j + 1);
            const t = n.length === 1 ? `Tête ${n[0]}` : `Têtes ${n.slice(0, -1).join(', ')} et ${n[n.length - 1]}`;
            return article ? `${n.length === 1 ? 'la' : 'les'} <b>${t}</b>` : t;
        }

        function renderVerdict(c, rock, hasLoadout, solo = null) {
            const box = $('[data-role="verdict"]');
            if (!c.rows.length || !rock.mass) {
                box.className = 'ck-verdict';
                box.innerHTML = `<div class="v-top"><div><span class="v-lab">Verdict</span><h2>—</h2><p>${hasLoadout
                    ? 'Entrez la masse et la résistance indiquées par votre scanner.' : 'Choisissez ou créez un loadout de minage.'}</p></div></div>`;
                return;
            }
            const pctPower = c.power ? c.required / c.power * 100 : Infinity;
            const margin = c.ok ? (c.power / c.required - 1) * 100 : -(1 - c.power / c.required) * 100;
            const scale = Math.max(c.power, c.required, 1);
            box.className = `ck-verdict ${c.ok ? 'is-ok' : 'is-ko'}`;
            const crewTxt = solo ? `MOLE à ${solo.crew} opérateur${solo.crew > 1 ? 's' : ''}` : '';
            const bestTxt = solo ? `${crewLabel(solo.best.js, true)} (${solo.best.hs.map((h) => esc(gearName(h.head))).join(' + ')})` : '';
            const others = solo ? solo.each.filter((e) => e.c.ok && e !== solo.best) : [];
            const soloLine = solo ? `<p class="ck-solo">${c.ok
                ? `${crewTxt} : utilisez ${bestTxt}.${others.length ? ` Autre${others.length > 1 ? 's' : ''} choix possible${others.length > 1 ? 's' : ''} : ${others.map((e) => crewLabel(e.js)).join(', ')}.` : ''}`
                : `${crewTxt} : aucune combinaison ne suffit. La meilleure est ${bestTxt}.`}</p>` : '';
            box.innerHTML = `<div class="v-top"><div><span class="v-lab">Verdict${solo ? ` · ${crewTxt}` : ''}</span><h2>${c.ok ? (solo ? `Cassable · ${crewLabel(solo.best.js)}` : 'Cassable') : 'Pas assez de puissance'}</h2>
                    <p>${c.ok ? `Montez la puissance à <b>${fr(pctPower)} %</b> environ, puis restez dans la fenêtre optimale.`
                        : `Il manque <b>${fr(c.required - c.power)}</b> de puissance : changez de loadout, ajoutez un module ou un gadget qui baisse la résistance.`}</p></div>
                    <div class="v-m"><b>${sg(margin, 0)} %</b><small>marge</small></div></div>
                ${soloLine}
                <div class="ck-gauge"><i style="width:${Math.min(100, c.required / scale * 100)}%"></i><span style="left:${Math.min(99.5, c.power / scale * 100)}%"></span></div>
                <div class="ck-gl"><span>Puissance nécessaire <b>${fr(c.required)}</b></span><span>${solo ? crewLabel(solo.best.js) : 'Votre vaisseau'} <b>${fr(c.power)}</b></span></div>
                <div class="ck-kv"><div><i>Résistance finale</i><b>${fr(c.resFinal * 100, 1)} %</b></div><div><i>Instabilité modifiée</i><b>${fr(c.instability)}</b></div>
                    <div><i>Temps de charge</i><b>${c.chargeTime === Infinity ? '—' : `${fr(c.chargeTime)} s`}</b></div>
                    <div><i>Masse max à cette résistance</i><b>${fr(c.maxMass)} kg</b></div></div>`;
        }

        function renderChart(c, base, rock) {
            const box = $('[data-role="chart"]');
            if (!c.rows.length) { box.innerHTML = ''; return; }
            const W = 600, H = 250, L = 56, R = 26, T = 14, B = 30;
            const pts = (calc) => Array.from({ length: 51 }, (_, k) => { const r = k / 50; return [r, maxMassAt(calc.power, calc.rFac, r)]; });
            const main = pts(c);
            const top = Math.max(1, ...main.map((p) => p[1]), ...pts(base).map((p) => p[1]), rock.mass * 1.15);
            const yMax = Math.ceil(top / 5000) * 5000;
            const X = (r) => L + r * (W - L - R);
            const Y = (m) => T + (1 - Math.min(m, yMax) / yMax) * (H - T - B);
            const line = (ps) => ps.map((p, k) => `${k ? 'L' : 'M'}${X(p[0]).toFixed(1)} ${Y(p[1]).toFixed(1)}`).join(' ');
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

        // ---------- Valeurs lues sur le scanner (Parallax Signature) ----------
        function setRock(r) {
            if (!r) return;
            const map = { mass: r.mass, res: r.res, inst: r.inst };
            let changed = false;
            for (const [k, v] of Object.entries(map)) {
                if (v == null || !Number.isFinite(Number(v))) continue;
                const text = String(Math.round(Number(v) * 100) / 100);
                if (state[k] !== text) { state[k] = text; inputs[k].value = text; changed = true; }
            }
            const src = $('[data-role="rock-src"]');
            if (src) { src.hidden = false; src.textContent = `Lu sur le scanner à ${new Date().toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit', second: '2-digit' })}`; }
            if (changed) { save(); render(); }
        }

        // ---------- Démarrage ----------
        (async () => {
            try { loadouts = await api.listLoadouts(); } catch { loadouts = []; }
            if (!selected()) state.selected = (loadouts.find((l) => l.is_default) || loadouts[0])?.id || null;
            save();
            renderList();
            render();
            if (!loadouts.length) openEditor(null, true);
        })();
        return { setRock };
    }

    // ---------- Échanges avec le programme ----------
    let seq = 0;
    const waiting = new Map();
    function call(op, args) {
        return new Promise((resolve, reject) => {
            const id = ++seq;
            waiting.set(id, { resolve, reject });
            if (host) host.postMessage({ type: 'cassableApi', id, op, args: args || {} });
            setTimeout(() => { if (waiting.delete(id)) reject(new Error('pas de réponse du programme')); }, 20000);
        });
    }
    let started = false;
    let page = null;
    let pendingRock = null;
    function receive(msg) {
        if (!msg) return;
        const p = msg.payload || {};
        if (msg.type === 'cassableApi') {
            const w = waiting.get(p.id);
            if (!w) return;
            waiting.delete(p.id);
            if (p.ok) w.resolve(p.data); else w.reject(new Error(p.error || 'erreur'));
        } else if (msg.type === 'rock') {
            if (page) page.setRock(p); else pendingRock = p;
        } else if (msg.type === 'gear' && !started) {
            started = true;
            page = startCassable({
                gear: p.gear || [], sigs: p.sigs || [], root: document.querySelector('.page[data-page="cassable"]'),
                api: {
                    listLoadouts: () => call('list'),
                    saveLoadout: (l) => call('save', l),
                    deleteLoadout: (id) => call('delete', { id })
                }
            });
            if (pendingRock) { page.setRock(pendingRock); pendingRock = null; }
        }
    }
    document.addEventListener('click', (e) => {
        if (!started && e.target.closest('.side-link[data-page="cassable"]') && host) host.postMessage({ type: 'gearLoad' });
    });
    if (host) host.addEventListener('message', (e) => receive(e.data));
    window.__cassableReceive = receive; // utilisé pour les tests de rendu
})();
