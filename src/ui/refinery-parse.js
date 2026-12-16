/* ==========================================================================
   PARALLAX SIGNATURE — analyse de l'écran de raffinage
   Même analyse que le bouton « Lire une capture du jeu » du site
   (assets/js/refinery-ocr.js), à laquelle s'ajoute la durée du raffinage.
   Le texte vient du lecteur de Windows, lancé par le programme.
   ========================================================================== */
(() => {
'use strict';
function vote(values) {
    const seen = new Map();
    values.forEach((v, i) => {
        if (v === undefined || v === null) return;
        const k = typeof v === 'object' ? `id:${v.id}` : String(v);
        const e = seen.get(k) || { v, n: 0, first: i };
        e.n++;
        seen.set(k, e);
    });
    return [...seen.values()].sort((a, b) => b.n - a.n || a.first - b.first)[0]?.v;
}

/** Combine plusieurs lectures (voir readRefineryImage) en un seul résultat. */
function parseRefineryTexts(texts, ctx = {}) {
    const all = [].concat(texts).map((t) => parseRefineryText(t, ctx));
    const out = {};
    for (const k of ['method', 'rawCscu', 'cost', 'material', 'terminal']) {
        const v = vote(all.map((r) => r[k]));
        if (v !== undefined) out[k] = v;
    }
    if (out.rawCscu) {
        const same = all.filter((r) => r.rawCscu === out.rawCscu);
        const refined = vote(same.map((r) => r.refinedCscu));
        if (refined) out.refinedCscu = refined;
        out.multiple = same.filter((r) => r.multiple).length * 2 > same.length;
        out.qtyScu = out.rawCscu / 100;
        if (out.refinedCscu) out.yieldPct = Math.round((out.refinedCscu / out.rawCscu) * 10000) / 100;
    }
    return out;
}

// Les 9 méthodes du jeu : le descriptif « X YIELD // Y COST » suffit à les distinguer
const METHODS = [
    { key: 'xcr', yield: 'LOW', cost: 'HIGH' },
    { key: 'cormack', yield: 'LOW', cost: 'MODERATE' },
    { key: 'kazen', yield: 'LOW', cost: 'LOW' },
    { key: 'gaskin', yield: 'MODERATE', cost: 'HIGH' },
    { key: 'electrostarolysis', yield: 'MODERATE', cost: 'MODERATE' },
    { key: 'thermonatic', yield: 'MODERATE', cost: 'LOW' },
    { key: 'pyrometric', yield: 'HIGH', cost: 'HIGH' },
    { key: 'ferron', yield: 'HIGH', cost: 'MODERATE' },
    { key: 'dinyx', yield: 'HIGH', cost: 'LOW' }
];

// Nom affiché en jeu des stations de Lagrange (source : UEX) : le titre de l'écran est souvent mieux lu que le code
const STATION_NAMES = {
    'ARC-L1': 'WIDE FOREST', 'ARC-L2': 'LIVELY PATHWAY', 'ARC-L3': 'MODERN EXPRESS', 'ARC-L4': 'FAINT GLEN', 'ARC-L5': 'YELLOW CORE',
    'CRU-L1': 'AMBITIOUS DREAM', 'CRU-L4': 'SHALLOW FIELDS', 'CRU-L5': 'BEAUTIFUL GLEN',
    'HUR-L1': 'GREEN GLADE', 'HUR-L2': 'FAITHFUL DREAM', 'HUR-L3': 'THUNDERING EXPRESS', 'HUR-L4': 'MELODIC FIELDS', 'HUR-L5': 'HIGH COURSE',
    'MIC-L1': 'SHALLOW FRONTIER', 'MIC-L2': 'LONG FOREST', 'MIC-L3': 'ENDLESS ODYSSEY', 'MIC-L4': 'RED CROSSROADS', 'MIC-L5': 'MODERN ICARUS'
};

const letters = (s) => String(s || '').toUpperCase().replace(/[^A-Z]/g, '');

// Corrige les confusions classiques dans un nombre lu : S→5, O→0, I/l/|→1, B→8
const fixDigits = (s) => s.replace(/[Oo]/g, '0').replace(/[Il|]/g, '1').replace(/S/g, '5').replace(/B/g, '8');

/**
 * Extrait les valeurs utiles du texte reconnu.
 * @param {string} text   texte brut renvoyé par la reconnaissance
 * @param {object} ctx    { commodities: [{id, name, ...}], terminals: ['Refinement Processing - HUR-L1', ...] }
 * @returns {{method, rawCscu, refinedCscu, qtyScu, yieldPct, cost, material, terminal, multiple}}
 */
function parseRefineryText(text, ctx = {}) {
    const lines = String(text || '').split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
    const upper = lines.join('\n').toUpperCase();
    const out = {};

    // Méthode : nom lu, sinon descriptif rendement / coût
    for (const m of METHODS) {
        if (letters(upper).includes(letters(m.key))) { out.method = m.key; break; }
    }
    if (!out.method) {
        const d = upper.match(/(LOW|MODERATE|HIGH)\s*YIELD\s*\/+\s*(LOW|MODERATE|HIGH)\s*COST/);
        const m = d && METHODS.find((x) => x.yield === d[1] && x.cost === d[2]);
        if (m) out.method = m.key;
    }

    // Quantité brute : le nombre qui revient le plus (manifeste, à raffiner, ligne du matériau, CSCU REFINABLE)
    const counts = new Map();
    for (const n of upper.match(/\b\d{3,9}\b/g) || []) {
        if (/^(500000|0+)$/.test(n)) continue; // capacité libre de la raffinerie
        counts.set(n, (counts.get(n) || 0) + 1);
    }
    const qty = [...counts.entries()].filter(([, c]) => c >= 2).sort((a, b) => b[1] - a[1] || Number(b[0]) - Number(a[0]))[0]?.[0];
    if (qty) {
        out.rawCscu = Number(qty);
        // Rendement de la ligne du matériau : « 129699 16536 » (quantité puis rendement)
        const rows = [...upper.matchAll(new RegExp(`\\b${qty}\\s+([0-9OSIl|B]{1,9})\\b`, 'g'))]
            .map((m) => Number(fixDigits(m[1]))).filter((v) => v > 0 && v < out.rawCscu);
        if (rows.length) out.refinedCscu = rows[0];
        // plusieurs lignes de matériaux différentes ?
        const otherRows = upper.match(/\b\d{3,9}\s+\d{2,9}\s*$/gm) || [];
        out.multiple = new Set(otherRows.map((r) => r.trim().split(/\s+/)[0])).size > 1;
    }
    if (out.rawCscu) out.qtyScu = out.rawCscu / 100;
    if (out.rawCscu && out.refinedCscu) out.yieldPct = Math.round((out.refinedCscu / out.rawCscu) * 10000) / 100;

    // Coût total : « 62255.00 aUEC »
    const costIdx = lines.findIndex((l) => /TOTAL\s*COST/i.test(l));
    const costRe = /\b(\d[\d,]{0,12})[.,](\d{2})\b/;
    const near = costIdx >= 0 ? lines.slice(Math.max(0, costIdx - 3), costIdx + 4).join(' ') : '';
    const cm = near.match(costRe) || upper.match(costRe);
    if (cm) out.cost = Number(cm[1].replace(/,/g, ''));

    // Matériau : ligne(s) juste après l'en-tête « QUALITY QTY YIELD REFINE » (le nom est souvent tronqué)
    const head = lines.findIndex((l) => /YIELD\s*REFINE|QUALITY\s*QTY/i.test(l));
    if (ctx.commodities?.length) {
        // sans en-tête lu, on cherche partout sauf dans la liste « spécialisations » de la station (lignes « Iron (Ore) »…)
        const zone = (head >= 0 ? lines.slice(head + 1, head + 8) : lines)
            .filter((l) => !/ADDED|CAPACITY|WORKLOAD|TOTAL|STATION|\((ORE|RAW)\)/i.test(l));
        const UI = /^(MATERIALS?|SELECTED|SELECTION|QUALITY|YIELD|REFINE|REFINERY|REFINABLE|PROCESSING|MANIFEST|SETUP|WORK|ORDER|COSTS?|INERT|FREE|SPACE|CSCU|SPECIALIZATIONS|PROFILE|USER|DETAILS|CURRENT|CONFIRM|CANCEL|TIME|HIGH|MODERATE|SPEED|SLOW|FAST|SLOWEST|FASTEST|SLIGHTLY|VERY)$/;
        const tokens = zone.join(' ').toUpperCase().split(/[^A-Z]+/).filter((t) => t.length >= 4 && !UI.test(t));
        if (tokens.length) {
            const scored = ctx.commodities
                .map((c) => {
                    const name = letters(c.name);
                    const score = tokens.reduce((s, t) => s + (name.includes(t) ? t.length : 0), 0);
                    return { c, score, len: name.length };
                })
                .filter((x) => x.score >= 6)
                .sort((a, b) => b.score - a.score || a.len - b.len);
            if (scored.length && (scored.length === 1 || scored[0].score > scored[1].score)) out.material = scored[0].c;
        }
    }

    // Raffinerie : « HUR-L1 GREEN GLADE STATION », « LEVSKI », « CHECKMATE »…
    if (ctx.terminals?.length) {
        const flat = upper.replace(/([A-Z]{3})\s*-\s*L\s*[1I|L]\b/g, '$1-L1').replace(/([A-Z]{3})\s*-\s*L\s*(\d)/g, '$1-L$2');
        const found = ctx.terminals.filter((t) => {
            const key = String(t).split(' - ').pop().replace(/\s*\(.*\)\s*/, '').toUpperCase().trim();
            if (!key) return false;
            if (/-L\d$/.test(key)) {
                const alias = STATION_NAMES[key];
                return new RegExp(`\\b${key}\\b`).test(flat) || (alias && flat.replace(/\s+/g, ' ').includes(alias));
            }
            return flat.includes(key);
        });
        if (found.length === 1) out.terminal = found[0];
    }
    return out;
}


/* Durée de raffinage : « 2h 30m », « 1d 4h », « 01:23:45 », « 45 min »… la plus longue trouvée près de « TIME » */
function parseDuration(text) {
    const upper = String(text || '').toUpperCase().replace(/[Oo](?=\d)|(?<=\d)[Oo]/g, '0');
    const found = [];
    for (const m of upper.matchAll(/(?:(\d{1,2})\s*D(?:AYS?)?\s*)?(?:(\d{1,2})\s*H(?:OURS?|RS?)?\s*)?(?:(\d{1,2})\s*M(?:IN(?:UTES?)?|NS?)?\b)?(?:\s*(\d{1,2})\s*S(?:EC)?\b)?/g)) {
        if (!m[0].trim() || (!m[1] && !m[2] && !m[3])) continue;
        const minutes = (Number(m[1] || 0) * 1440) + (Number(m[2] || 0) * 60) + Number(m[3] || 0) + (m[4] ? 1 : 0);
        if (minutes > 0 && minutes <= 20160) found.push(minutes);
    }
    for (const m of upper.matchAll(/\b(\d{1,2}):(\d{2}):(\d{2})\b/g)) {
        const minutes = Number(m[1]) * 60 + Number(m[2]) + (Number(m[3]) > 0 ? 1 : 0);
        if (minutes > 0 && minutes <= 20160) found.push(minutes);
    }
    if (!found.length) return null;
    const counts = new Map();
    for (const v of found) counts.set(v, (counts.get(v) || 0) + 1);
    return [...counts.entries()].sort((a, b) => b[1] - a[1] || b[0] - a[0])[0][0];
}

window.ParallaxRefinery = {
    parse(texts, ctx) {
        const r = parseRefineryTexts(texts, ctx);
        const durations = [].concat(texts).map(parseDuration).filter(Boolean);
        if (durations.length) {
            const counts = new Map();
            for (const d of durations) counts.set(d, (counts.get(d) || 0) + 1);
            r.durationMinutes = [...counts.entries()].sort((a, b) => b[1] - a[1] || b[0] - a[0])[0][0];
        }
        return r;
    },
    METHODS: METHODS.map((m) => m.key)
};
})();
