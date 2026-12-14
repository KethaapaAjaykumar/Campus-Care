/* CampusCare front end – plain JavaScript, no build step. */
const $ = id => document.getElementById(id);
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
let token = null, me = null, ref = { deps: [], locs: [], cats: [] }, bellOpen = false, pollT = null;
const store = { get(k) { try { return localStorage.getItem(k) } catch { return null } }, set(k, v) { try { localStorage.setItem(k, v) } catch { } } };

/* ================= helpers ================= */
function toast(m, err) { const d = document.createElement('div'); d.textContent = m; if (err) d.className = 'err'; $('toast').appendChild(d); setTimeout(() => d.remove(), 3800) }
async function api(path, opt = {}) {
    const h = { ...(token ? { Authorization: 'Bearer ' + token } : {}) };
    let body;
    if (opt.form) { body = opt.form } else if (opt.body) { h['Content-Type'] = 'application/json'; body = JSON.stringify(opt.body) }
    const r = await fetch('/api' + path, { method: opt.method || 'GET', headers: h, body });
    if (r.status === 401 && token) { logout(); throw new Error('Session expired – please sign in again') }
    const txt = await r.text(); let data = null; try { data = txt ? JSON.parse(txt) : null } catch { data = txt }
    if (!r.ok) throw new Error((data && (data.detail || data.title)) || (typeof data === 'string' && data) || ('Error ' + r.status));
    return data;
}
const go = fn => Promise.resolve().then(fn).catch(e => toast(e.message, true));
const fdate = d => d ? new Date(d).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : '—';
const ago = d => { const s = (Date.now() - new Date(d)) / 1000; if (s < 60) return 'just now'; if (s < 3600) return Math.floor(s / 60) + ' min ago'; if (s < 86400) return Math.floor(s / 3600) + ' h ago'; if (s < 604800) return Math.floor(s / 86400) + ' d ago'; return new Date(d).toLocaleDateString() };
const nice = s => String(s).replace(/([a-z])([A-Z])/g, '$1 $2');
const tag = (v, pre) => `<span class="tag ${pre}-${esc(v)}">${esc(nice(v))}</span>`;
const isHead = () => ['DepartmentHead', 'Admin', 'SuperAdmin'].includes(me.role);
const isStaff = () => ['Staff', 'DepartmentHead'].includes(me.role);
const isStaffUp = () => me.role !== 'Student';
const first = () => (me.fullName || '').split(' ')[0];
const emoji = n => { n = (n || '').toLowerCase(); const m = [['wi-fi|wifi|network|internet|lan', '📶'], ['electric|light|power|fan|switch', '💡'], ['plumb|water|leak|tap|drain|toilet', '🚰'], ['clean|housekeep|garbage|waste|dust', '🧹'], ['furnit|bench|desk|chair|door|window', '🪑'], ['air|ac |a/c|cool', '❄️'], ['secur|cctv|theft|safety', '🛡️'], ['hostel|mess|room|laundry', '🛏️'], ['comput|software|printer|projector|email|it ', '💻'], ['transport|bus|vehicle|parking', '🚌'], ['civil|build|paint|roof|crack|road', '🏗️'], ['lab|equip', '🔬'], ['pest|mosquito|insect', '🪰']]; for (const [k, e] of m) if (new RegExp(k).test(n)) return e; return '🛠️' };

/* ---------- theme ---------- */
function applyTheme(t) { document.documentElement.dataset.theme = t; $('tbtn').textContent = t === 'dark' ? '☀️' : '🌙' }
function toggleTheme() { const t = document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark'; store.set('cc-theme', t); applyTheme(t) }
applyTheme(store.get('cc-theme') || (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'));

/* ---------- tooltip, count-up, confetti ---------- */
document.addEventListener('mousemove', e => {
    const t = e.target.closest?.('[data-tip]'), tp = $('tooltip');
    if (!t) { tp.style.display = 'none'; return }
    tp.innerHTML = t.dataset.tip; tp.style.display = 'block';
    tp.style.left = Math.min(e.clientX + 14, innerWidth - tp.offsetWidth - 10) + 'px'; tp.style.top = (e.clientY + 16) + 'px';
});
function countUp(root = document) {
    root.querySelectorAll('[data-count]').forEach(el => {
        const to = parseFloat(el.dataset.count), dec = +(el.dataset.dec || 0), suf = el.dataset.suf || '', t0 = performance.now();
        if (isNaN(to)) { el.textContent = '—'; return }
        const step = t => { const p = Math.min(1, (t - t0) / 900), e = 1 - Math.pow(1 - p, 3); el.textContent = (to * e).toFixed(dec) + suf; if (p < 1) requestAnimationFrame(step) };
        requestAnimationFrame(step);
    });
}
function confetti() {
    const c = document.createElement('div'); c.className = 'confetti'; const cols = ['#F26B1D', '#4F5BD5', '#18A999', '#E5A100', '#E0457B', '#8B5CF6'];
    for (let i = 0; i < 70; i++) { const p = document.createElement('i'); p.style.left = Math.random() * 100 + '%'; p.style.background = cols[i % cols.length]; p.style.animationDelay = Math.random() * .6 + 's'; p.style.transform = `rotate(${Math.random() * 360}deg)`; c.appendChild(p) }
    document.body.appendChild(c); setTimeout(() => c.remove(), 3200);
}
function ask(title, label, { placeholder = '', confirm = 'Confirm', required = true } = {}) {
    return new Promise(res => {
        const m = $('modal'); m.classList.remove('hide');
        m.innerHTML = `<div class="card" style="width:440px;max-width:92vw"><h3>${esc(title)}</h3><label style="margin-top:0">${esc(label)}</label><textarea id="askt" placeholder="${esc(placeholder)}" style="min-height:90px"></textarea>
    <div class="row" style="justify-content:flex-end;margin-top:16px"><button class="btn ghost" id="askc">Cancel</button><button class="btn" id="asko">${esc(confirm)}</button></div></div>`;
        $('askt').focus(); const close = v => { m.classList.add('hide'); m.innerHTML = ''; res(v) };
        $('askc').onclick = () => close(null);
        $('asko').onclick = () => { const v = $('askt').value.trim(); if (required && !v) { toast('Please write a short note', true); return } close(v || '') };
    });
}

/* ================= charts ================= */
const PAL = ['#F26B1D', '#4F5BD5', '#18A999', '#E5A100', '#E0457B', '#8B5CF6', '#2F80ED', '#22A06B', '#E5484D'];
const STATUS_COL = { Submitted: '#4F5BD5', Assigned: '#2F80ED', InProgress: '#E5A100', OnHold: '#8E99BD', Escalated: '#E5484D', Resolved: '#22A06B', Closed: '#18A999', Reopened: '#F26B1D', Rejected: '#68739A' };
function donut(items, colorOf, total, label) {
    const R = 70, C = 2 * Math.PI * R, sum = items.reduce((a, b) => a + b.count, 0) || 1; let off = 0;
    const segs = items.map((it, i) => { const len = it.count / sum * C, col = colorOf(it, i); const s = `<circle class="seg" r="${R}" cx="100" cy="100" fill="none" stroke="${col}" stroke-width="26" stroke-dasharray="${len} ${C - len}" stroke-dashoffset="${-off}" transform="rotate(-90 100 100)" data-tip="<b>${esc(nice(it.name))}</b>: ${it.count} (${Math.round(it.count / sum * 100)}%)" style="transition:stroke-width .2s" onmouseover="this.setAttribute('stroke-width',32)" onmouseout="this.setAttribute('stroke-width',26)"/>`; off += len; return s }).join('');
    return `<div class="row" style="gap:24px;flex-wrap:nowrap"><svg viewBox="0 0 200 200" width="190" height="190" style="flex:none"><circle r="${R}" cx="100" cy="100" fill="none" stroke="var(--card2)" stroke-width="26"/>${segs}<text x="100" y="98" text-anchor="middle" font-size="30" font-weight="800" fill="var(--ink)">${total}</text><text x="100" y="118" text-anchor="middle" font-size="12" fill="var(--mute)">${esc(label)}</text></svg>
  <div class="legend" style="flex:1">${items.map((it, i) => `<div><span class="dot" style="color:${colorOf(it, i)}"></span>${esc(nice(it.name))}<b>${it.count}</b></div>`).join('')}</div></div>`;
}
function areaChart(pts, w = 640, h = 230) {
    if (!pts.length) return '<p class="muted">No data</p>';
    const pad = { l: 34, r: 10, t: 12, b: 26 }, iw = w - pad.l - pad.r, ih = h - pad.t - pad.b, max = Math.max(3, ...pts.flatMap(p => [p.created, p.resolved])), n = pts.length;
    const x = i => pad.l + (n === 1 ? iw / 2 : i / (n - 1) * iw), y = v => pad.t + ih - v / max * ih;
    const line = k => pts.map((p, i) => (i ? 'L' : 'M') + x(i).toFixed(1) + ' ' + y(p[k]).toFixed(1)).join(' ');
    const area = k => line(k) + ` L${x(n - 1)} ${pad.t + ih} L${x(0)} ${pad.t + ih} Z`;
    const grid = [0, .25, .5, .75, 1].map(f => `<line x1="${pad.l}" x2="${w - pad.r}" y1="${pad.t + ih * f}" y2="${pad.t + ih * f}" stroke="var(--line)"/><text x="${pad.l - 6}" y="${pad.t + ih * f + 4}" text-anchor="end" font-size="10" fill="var(--mute)">${Math.round(max * (1 - f))}</text>`).join('');
    const lbl = pts.map((p, i) => i % Math.ceil(n / 7) === 0 ? `<text x="${x(i)}" y="${h - 6}" text-anchor="middle" font-size="10" fill="var(--mute)">${new Date(p.date).toLocaleDateString([], { day: 'numeric', month: 'short' })}</text>` : '').join('');
    const slot = iw / Math.max(1, n - 1);
    const hv = pts.map((p, i) => `<g class="hv"><rect x="${x(i) - slot / 2}" y="${pad.t}" width="${slot}" height="${ih}" fill="transparent" data-tip="<b>${new Date(p.date).toLocaleDateString([], { day: 'numeric', month: 'short' })}</b><br>🟠 Created: ${p.created}<br>🟢 Resolved: ${p.resolved}"/><line x1="${x(i)}" x2="${x(i)}" y1="${pad.t}" y2="${pad.t + ih}" stroke="var(--mute)" stroke-dasharray="3 3"/><circle cx="${x(i)}" cy="${y(p.created)}" r="4" fill="#F26B1D"/><circle cx="${x(i)}" cy="${y(p.resolved)}" r="4" fill="#18A999"/></g>`).join('');
    return `<style>.hv line,.hv circle{opacity:0;pointer-events:none}.hv:hover line,.hv:hover circle{opacity:1}</style>
  <svg viewBox="0 0 ${w} ${h}" class="chart"><defs><linearGradient id="gA" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#F26B1D" stop-opacity=".35"/><stop offset="1" stop-color="#F26B1D" stop-opacity="0"/></linearGradient><linearGradient id="gB" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#18A999" stop-opacity=".3"/><stop offset="1" stop-color="#18A999" stop-opacity="0"/></linearGradient></defs>
  ${grid}${lbl}<path d="${area('created')}" fill="url(#gA)"/><path d="${area('resolved')}" fill="url(#gB)"/><path d="${line('created')}" fill="none" stroke="#F26B1D" stroke-width="2.5" stroke-linejoin="round"/><path d="${line('resolved')}" fill="none" stroke="#18A999" stroke-width="2.5" stroke-linejoin="round"/>${hv}</svg>
  <div class="row muted" style="font-size:12.5px;margin-top:6px"><span><span class="dot" style="color:#F26B1D"></span> Created</span><span><span class="dot" style="color:#18A999"></span> Resolved</span></div>`;
}
function ring(pct, size = 120, sub = '') {
    const p = Math.max(0, Math.min(100, pct)), R = size / 2 - 10, C = 2 * Math.PI * R, col = p >= 100 ? '#E5484D' : p >= 75 ? '#E5A100' : '#18A999';
    return `<svg class="ring" width="${size}" height="${size}" viewBox="0 0 ${size} ${size}"><circle cx="${size / 2}" cy="${size / 2}" r="${R}" fill="none" stroke="var(--card2)" stroke-width="11"/><circle cx="${size / 2}" cy="${size / 2}" r="${R}" fill="none" stroke="${col}" stroke-width="11" stroke-linecap="round" stroke-dasharray="${C}" stroke-dashoffset="${C - C * p / 100}" transform="rotate(-90 ${size / 2} ${size / 2})" style="transition:stroke-dashoffset 1s"/><text x="50%" y="50%" text-anchor="middle" font-size="${size / 5}" font-weight="800" fill="var(--ink)">${Math.round(pct)}%</text><text x="50%" y="${size * 0.66}" text-anchor="middle" font-size="${size / 10}" fill="var(--mute)">${esc(sub)}</text></svg>`;
}
const hbars = (items, max = Math.max(1, ...items.map(i => i.count))) => items.map((i, k) => `<div style="margin:11px 0"><div class="row sp" style="margin-bottom:5px"><span>${esc(nice(i.name))}</span><b>${i.count}</b></div><div class="bar"><i style="width:${i.count / max * 100}%;background:${PAL[k % PAL.length]}"></i></div></div>`).join('');
const STEPS = ['Submitted', 'Assigned', 'InProgress', 'Resolved', 'Closed'];
function stepper(status, mini) {
    let cur = STEPS.indexOf(status);
    if (status === 'Reopened') cur = 0; if (status === 'Escalated') cur = 2; if (status === 'OnHold') cur = 2; if (status === 'Rejected') return `<div class="${mini ? 'mini' : ''}" style="margin:12px 0">${tag('Rejected', 's')} <span class="muted">This request was declined.</span></div>`;
    return `<div class="${mini ? 'mini' : ''}"><div class="stepper">${STEPS.map((s, i) => `<div class="st ${i < cur ? 'done' : i === cur ? 'cur' : ''}"><div class="c">${i < cur ? '✓' : i + 1}</div><span>${nice(s)}</span></div>${i < STEPS.length - 1 ? `<div class="ln ${i < cur ? 'done' : ''}"><i></i></div>` : ''}`).join('')}</div></div>`;
}
const slaLeft = m => m == null ? '' : m < 0 ? 'Overdue' : m >= 1440 ? Math.round(m / 1440) + ' d left' : m >= 60 ? Math.round(m / 60) + ' h left' : Math.round(m) + ' min left';

/* ================= auth ================= */
function demo(e) { $('lemail').value = e; $('lpass').value = 'Campus@123'; doLogin() }
function doLogin() {
    go(async () => {
        const r = await api('/auth/login', { method: 'POST', body: { email: $('lemail').value.trim(), password: $('lpass').value } });
        token = r.token; me = r.user; try { sessionStorage.setItem('cc', JSON.stringify({ token, me })) } catch { }
        await start();
    })
}
function logout() { token = null; me = null; clearInterval(pollT); try { sessionStorage.removeItem('cc') } catch { }; $('app').classList.add('hide'); $('login').classList.remove('hide'); location.hash = '' }
$('lpass').addEventListener('keydown', e => { if (e.key === 'Enter') doLogin() });
document.addEventListener('keydown', e => { if (e.key === '/' && !/INPUT|TEXTAREA|SELECT/.test(document.activeElement.tagName) && token) { e.preventDefault(); $('gs').focus() } if (e.key === 'Escape') { $('gsr').classList.add('hide'); $('bell').classList.add('hide'); bellOpen = false } });

async function start() {
    $('login').classList.add('hide'); $('app').classList.remove('hide');
    $('uav').textContent = (me.fullName || '?').split(' ').map(w => w[0]).slice(0, 2).join('');
    $('uname').textContent = first(); $('urole').textContent = nice(me.role);
    const [deps, locs] = await Promise.all([api('/departments'), api('/locations')]);
    ref.deps = deps; ref.locs = locs; ref.cats = deps.flatMap(d => d.categories.map(c => ({ ...c, dept: d.name })));
    const nav = [['home', '🏠', 'Home'], ['tickets', '🎫', 'Tickets'], ['new', '➕', 'Report issue']];
    if (isStaff()) nav.push(['board', '🗂', 'Work board']);
    if (isHead()) nav.push(['breaches', '🚨', 'SLA breaches']);
    if (isStaffUp()) nav.push(['network', '📡', 'Network map']);
    nav.push(['wifi', '📶', 'Wi-Fi test'], ['notifications', '🔔', 'Notifications']);
    $('nav').innerHTML = nav.map(([k, i, l]) => `<a data-k="${k}" href="#/${k}"><span class="ic">${i}</span>${l}</a>`).join('');
    clearInterval(pollT); pollBell(); pollT = setInterval(pollBell, 30000);
    if (!location.hash || location.hash === '#') location.hash = '#/home'; else route();
}
window.addEventListener('hashchange', () => token && route());

/* ================= router ================= */
const R = { home: () => isHead() ? analytics() : isStaff() ? board() : studentHome(), tickets, new: newTicket, board, breaches, network, wifi, notifications, ticket: ticketPage };
function route() {
    const [, k = 'home', arg] = location.hash.split('/');
    document.querySelectorAll('#nav a').forEach(a => a.classList.toggle('on', a.dataset.k === k || (k === 'ticket' && a.dataset.k === 'tickets')));
    $('view').innerHTML = '<div class="grid kpis"><div class="skel"></div><div class="skel"></div><div class="skel"></div><div class="skel"></div></div>';
    $('gsr').classList.add('hide'); $('bell').classList.add('hide'); bellOpen = false; scrollTo(0, 0);
    go(async () => { await (R[k] || R.home)(arg); countUp($('view')) });
}
const view = h => { $('view').innerHTML = h };

/* ================= notifications bell ================= */
async function pollBell() { try { const r = await api('/notifications/unread-count'); const n = typeof r === 'number' ? r : (r.count ?? r.unread ?? r.unreadCount ?? Object.values(r)[0] ?? 0); $('bn').textContent = n > 99 ? '99+' : n; $('bn').classList.toggle('hide', !n) } catch { } }
async function toggleBell() {
    bellOpen = !bellOpen; $('bell').classList.toggle('hide', !bellOpen); if (!bellOpen) return;
    $('bell').innerHTML = '<div class="h"><b>Notifications</b></div><div class="empty">Loading…</div>';
    go(async () => {
        const r = (await api('/notifications')).slice(0, 8);
        $('bell').innerHTML = `<div class="h"><b>Notifications</b><a onclick="readAll()">Mark all read</a></div>${r.map(n => `<div class="it ${n.isRead ? '' : 'un'}" onclick="openNote(${n.id},${n.ticketId || 0})"><b>${esc(n.title)}</b><div class="muted" style="font-size:13px">${esc(n.message)}</div><small class="muted">${ago(n.createdAt)}</small></div>`).join('') || '<div class="empty"><div class="e">🎉</div>You are all caught up</div>'}<div class="it" style="text-align:center"><a href="#/notifications">See all</a></div>`
    });
}
const openNote = (id, t) => go(async () => { await api(`/notifications/${id}/read`, { method: 'POST' }); pollBell(); if (t) location.hash = '#/ticket/' + t; else toggleBell() });
const readAll = () => go(async () => { await api('/notifications/read-all', { method: 'POST' }); pollBell(); $('bell').classList.add('hide'); bellOpen = false; if (location.hash.includes('notifications')) notifications() });
async function notifications() {
    const r = await api('/notifications');
    view(`<div class="pg-h"><div><h1>Notifications</h1><p>Updates on your tickets</p></div><button class="btn ghost" onclick="readAll()">Mark all read</button></div>
  <div class="card">${r.length ? r.map(n => `<div class="row sp" style="padding:13px 6px;border-bottom:1px solid var(--line);cursor:pointer;${n.isRead ? '' : 'background:rgba(242,107,29,.06);border-radius:10px'}" onclick="openNote(${n.id},${n.ticketId || 0})"><div><b>${esc(n.title)}</b> <span class="tag">${esc(nice(n.type))}</span><div class="muted">${esc(n.message)}</div></div><small class="muted">${ago(n.createdAt)}</small></div>`).join('') : '<div class="empty"><div class="e">🎉</div>No notifications yet</div>'}</div>`);
}

/* ================= global search ================= */
let gsT; function gsearch(v) {
    clearTimeout(gsT); v = v.trim(); if (v.length < 2) { $('gsr').classList.add('hide'); return }
    gsT = setTimeout(() => go(async () => {
        const r = await api('/tickets?pageSize=6&search=' + encodeURIComponent(v));
        $('gsr').innerHTML = r.items.map(t => `<a href="#/ticket/${t.id}"><b>${esc(t.ticketNumber)}</b> ${esc(t.title)} ${tag(t.status, 's')}</a>`).join('') || '<div class="empty" style="padding:16px">No tickets match</div>'; $('gsr').classList.remove('hide')
    }), 300)
}
document.addEventListener('click', e => { if (!e.target.closest('.search')) $('gsr')?.classList.add('hide'); if (!e.target.closest('.dd') && !e.target.closest('.ibtn')) { $('bell')?.classList.add('hide'); bellOpen = false } });

/* ================= student home ================= */
async function studentHome() {
    const [r, notes] = await Promise.all([api('/tickets?pageSize=50'), api('/notifications').catch(() => [])]);
    const t = r.items, open = t.filter(x => !['Resolved', 'Closed', 'Rejected'].includes(x.status)), done = t.filter(x => ['Resolved', 'Closed'].includes(x.status));
    const top = ref.cats.slice(0, 6);
    view(`<div class="hero"><h1>Hi ${esc(first())} 👋</h1><p>Something broken on campus? Tell us once, and follow it all the way to the fix.</p>
    <a class="btn" href="#/new" style="display:inline-block">➕ Report an issue</a><a class="btn g" href="#/wifi" style="display:inline-block">📶 Test my Wi-Fi</a><div class="big">🏫</div></div>
  <div class="grid kpis" style="margin:16px 0">
    ${[['🎫', 'Total reported', t.length, 'rgba(79,91,213,.14)'], ['⏳', 'Open now', open.length, 'rgba(229,161,0,.16)'], ['✅', 'Resolved', done.length, 'rgba(34,160,107,.15)'], ['⚡', 'Breached SLA', t.filter(x => x.isSlaBreached).length, 'rgba(229,72,77,.14)']].map(([i, l, n, bg]) => `<div class="card kpi"><div class="ico" style="background:${bg}">${i}</div><div class="v" data-count="${n}">0</div><div class="l">${l}</div></div>`).join('')}
  </div>
  <div class="grid cols3">
   <div><div class="row sp" style="margin-bottom:12px"><h3 style="margin:0">Your open tickets</h3><a href="#/tickets">View all →</a></div>
    <div class="grid" style="gap:14px">${open.slice(0, 4).map(x => `<div class="card tcard" onclick="location.hash='#/ticket/${x.id}'"><div class="row sp"><span class="muted"><b>${esc(x.ticketNumber)}</b> · ${esc(x.category)}</span>${tag(x.priority, 'p')}</div><h4>${esc(x.title)}</h4><div class="muted" style="font-size:13px">📍 ${esc(x.location)} · ${x.assignedTo ? '👤 ' + esc(x.assignedTo) : 'Waiting for assignment'}</div>${stepper(x.status, true)}<div class="row sp"><span>${tag(x.status, 's')}</span><span class="${x.isSlaBreached ? 'breach' : 'muted'}" style="font-size:13px">${x.isSlaBreached ? 'Past deadline' : '⏱ ' + slaLeft(x.minutesRemaining)}</span></div></div>`).join('') || `<div class="card empty"><div class="e">🌟</div><b>No open tickets</b><p>Everything you reported has been sorted.</p><a class="btn" href="#/new">Report something</a></div>`}</div></div>
   <div class="grid" style="align-content:start">
    <div class="card"><h3>⚡ Quick report</h3><div class="grid" style="gap:8px">${top.map(c => `<button class="role" style="display:flex;gap:10px;align-items:center;padding:10px 12px;border:1px solid var(--line);border-radius:12px;background:var(--card2);text-align:left" onclick="newCat=${c.id};location.hash='#/new'"><span style="font-size:22px">${emoji(c.name)}</span><span><b style="display:block;font-size:14px">${esc(c.name)}</b><small class="muted">${esc(c.dept)}</small></span></button>`).join('')}</div></div>
    <div class="card"><h3>🔔 Recent updates</h3>${notes.slice(0, 4).map(n => `<div style="padding:9px 0;border-bottom:1px solid var(--line);cursor:pointer" onclick="openNote(${n.id},${n.ticketId || 0})"><b style="font-size:14px">${esc(n.title)}</b><div class="muted" style="font-size:12.5px">${esc(n.message)}</div><small class="muted">${ago(n.createdAt)}</small></div>`).join('') || '<p class="muted">Nothing new yet.</p>'}</div>
   </div></div>
  ${done.some(x => x.status === 'Resolved') ? `<div class="card" style="margin-top:16px;border-color:var(--green)"><h3>⭐ How did we do?</h3><p class="muted" style="margin:0 0 10px">These tickets are resolved – rate the fix to close them out.</p>${done.filter(x => x.status === 'Resolved').slice(0, 3).map(x => `<a class="chip" href="#/ticket/${x.id}" style="margin-right:8px;display:inline-block">${esc(x.ticketNumber)} · ${esc(x.title)}</a>`).join('')}</div>` : ''}`);
}

/* ================= tickets list ================= */
let tq = { page: 1, status: '', priority: '', search: '', breached: '' };
async function tickets() {
    const qs = new URLSearchParams({ page: tq.page, pageSize: 12 });['status', 'priority', 'search', 'breached'].forEach(k => tq[k] && qs.set(k, tq[k]));
    const r = await api('/tickets?' + qs);
    const stCh = ['', 'Submitted', 'Assigned', 'InProgress', 'OnHold', 'Escalated', 'Resolved', 'Closed', 'Reopened'];
    view(`<div class="pg-h"><div><h1>${me.role === 'Student' ? 'My tickets' : 'All tickets'}</h1><p>${r.totalCount} tickets match your filters</p></div><a class="btn" href="#/new">➕ Report issue</a></div>
  <div class="chips" style="margin-bottom:12px">${stCh.map(s => `<button class="chip ${tq.status === s ? 'on' : ''}" onclick="tq.status='${s}';tq.page=1;route()">${s ? nice(s) : 'All'}</button>`).join('')}</div>
  <div class="filters"><input placeholder="Search by title…" value="${esc(tq.search)}" onkeydown="if(event.key==='Enter'){tq.search=this.value;tq.page=1;route()}">
   <select onchange="tq.priority=this.value;tq.page=1;route()"><option value="">Any priority</option>${['Critical', 'High', 'Medium', 'Low'].map(p => `<option ${tq.priority === p ? 'selected' : ''}>${p}</option>`).join('')}</select>
   <select onchange="tq.breached=this.value;tq.page=1;route()"><option value="">SLA: all</option><option value="true" ${tq.breached === 'true' ? 'selected' : ''}>Breached only</option></select></div>
  <div class="card" style="padding:6px 8px">${tbl(r.items)}</div>
  <div class="row sp" style="margin-top:14px"><span class="muted">Page ${r.page} of ${Math.max(1, r.totalPages)}</span><span><button class="btn ghost sm" ${r.page <= 1 ? 'disabled' : ''} onclick="tq.page--;route()">← Prev</button> <button class="btn ghost sm" ${r.page >= r.totalPages ? 'disabled' : ''} onclick="tq.page++;route()">Next →</button></span></div>`);
}
const tbl = items => !items.length ? '<div class="empty"><div class="e">📭</div>No tickets found</div>' : `<table><tr><th>Ticket</th><th>Status</th><th>Priority</th><th>Department</th><th>Location</th><th>Assigned</th><th>SLA</th></tr>${items.map(t => `<tr class="click" onclick="location.hash='#/ticket/${t.id}'"><td><b>${esc(t.ticketNumber)}</b><div class="muted" style="font-size:13px;max-width:300px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap">${esc(t.title)}</div></td><td>${tag(t.status, 's')}</td><td>${tag(t.priority, 'p')}</td><td>${esc(t.department)}</td><td>${esc(t.location)}</td><td>${esc(t.assignedTo || '—')}</td><td>${t.isSlaBreached ? '<span class="breach">Breached</span>' : ['Resolved', 'Closed'].includes(t.status) ? '<span class="muted">Done</span>' : slaLeft(t.minutesRemaining) || '—'}</td></tr>`).join('')}</table>`;

/* ================= report wizard ================= */
let newCat = null, wiz = null;
async function newTicket() {
    wiz = { step: 1, cat: newCat, building: '', loc: '', title: '', desc: '', pri: '', files: [] }; newCat = null; wizRender();
}
function wizRender() {
    const w = wiz, s = w.step;
    const byB = {}; ref.locs.forEach(l => (byB[l.building] ??= []).push(l));
    let body = '';
    if (s === 1) body = `<h3>What kind of problem is it?</h3><div class="cats">${ref.cats.map(c => `<button class="cat ${w.cat === c.id ? 'on' : ''}" onclick="wiz.cat=${c.id};wizRender()"><span class="e">${emoji(c.name)}</span><b>${esc(c.name)}</b><small>${esc(c.dept)}</small></button>`).join('')}<button class="cat ${w.cat === 0 ? 'on' : ''}" onclick="wiz.cat=0;wizRender()"><span class="e">🤷</span><b>Not sure</b><small>We will detect it</small></button></div>`;
    if (s === 2) body = `<h3>Where is it?</h3><label>Building</label><div class="chips">${Object.keys(byB).map(b => `<button class="chip ${w.building === b ? 'on' : ''}" onclick="wiz.building='${esc(b)}';wiz.loc='';wizRender()">${esc(b)}</button>`).join('')}</div>
   ${w.building ? `<label>Room / area</label><div class="chips">${byB[w.building].map(l => `<button class="chip ${w.loc == l.id ? 'on' : ''}" onclick="wiz.loc=${l.id};wizRender()">Floor ${l.floor} · ${esc(l.room)}</button>`).join('')}</div>` : ''}`;
    if (s === 3) body = `<h3>Tell us what is wrong</h3><label>Short title</label><input id="wt" value="${esc(w.title)}" placeholder="e.g. Wi-Fi keeps dropping in Lab 3" oninput="wiz.title=this.value;dupSoon()">
   <label>Details</label><textarea id="wd" placeholder="When did it start? Does it affect others?" oninput="wiz.desc=this.value;dupSoon()">${esc(w.desc)}</textarea>
   <label>How urgent is it?</label><div class="pri">${[['', 'Auto'], ['Low', '🟢 Low'], ['Medium', '🟡 Medium'], ['High', '🟠 High'], ['Critical', '🔴 Critical']].map(([v, l]) => `<button class="${w.pri === v ? 'on' : ''}" onclick="wiz.pri='${v}';wizRender()">${l}</button>`).join('')}</div>
   <label>Photos (optional)</label><div class="drop" id="drop" onclick="$('wf').click()" ondragover="event.preventDefault();this.classList.add('over')" ondragleave="this.classList.remove('over')" ondrop="event.preventDefault();addFiles(event.dataTransfer.files)">📷 Drop images here or click to upload<br><small>Up to 3 files, 5 MB each</small></div>
   <input type="file" id="wf" accept="image/*" multiple class="hide" onchange="addFiles(this.files)"><div class="thumbs">${w.files.map((f, i) => `<div style="position:relative"><img src="${f.url}"><a onclick="wiz.files.splice(${i},1);wizRender()" style="position:absolute;top:-6px;right:-6px;background:var(--red);color:#fff;border-radius:50%;width:20px;height:20px;display:grid;place-items:center;font-size:12px">✕</a></div>`).join('')}</div><div id="dups"></div>`;
    const ok = s === 1 ? w.cat !== null : s === 2 ? !!w.loc : (w.title.trim().length >= 4 && w.desc.trim().length >= 5);
    view(`<div class="pg-h"><div><h1>Report an issue</h1><p>Three quick steps – takes under a minute</p></div></div>
  <div class="card" style="max-width:820px"><div class="steps">${[1, 2, 3].map(i => `<div class="${i <= s ? 'on' : ''}"></div>`).join('')}</div>${body}
  <div class="row sp" style="margin-top:24px">${s > 1 ? `<button class="btn ghost" onclick="wiz.step--;wizRender()">← Back</button>` : '<span></span>'}${s < 3 ? `<button class="btn" ${ok ? '' : 'disabled'} onclick="wiz.step++;wizRender()">Continue →</button>` : `<button class="btn" id="subbtn" ${ok ? '' : 'disabled'} onclick="submitTicket()">🚀 Submit ticket</button>`}</div></div>`);
    if (s === 3) checkDup();
}
function addFiles(list) { for (const f of list) { if (wiz.files.length >= 3) break; if (f.size > 5 * 1024 * 1024) { toast(f.name + ' is larger than 5 MB', true); continue } wiz.files.push({ file: f, url: URL.createObjectURL(f) }) } wizRender() }
let dupT; function dupSoon() { clearTimeout(dupT); dupT = setTimeout(checkDup, 700); const b = $('subbtn'); if (b) b.disabled = !(wiz.title.trim().length >= 4 && wiz.desc.trim().length >= 5) }
async function checkDup() {
    if (!wiz || wiz.step !== 3 || wiz.title.trim().length < 4 || !$('dups')) return;
    try {
        const r = await api('/tickets/duplicate-check', { method: 'POST', body: { title: wiz.title, description: wiz.desc || null, locationId: +wiz.loc, categoryId: wiz.cat || null } });
        if ($('dups')) $('dups').innerHTML = r.length ? `<div class="dup"><b>⚠️ Similar open tickets nearby</b><div class="muted" style="font-size:13px">Someone may have reported this already – check before submitting.</div>${r.map(d => `<div class="row sp" style="margin-top:8px"><a href="#/ticket/${d.ticketId}" target="_blank">${esc(d.ticketNumber)} · ${esc(d.title)}</a><span>${tag(d.status, 's')} <b>${Math.round(d.similarity * 100)}% match</b></span></div>`).join('')}</div>` : ''
    } catch { }
}
function submitTicket() {
    go(async () => {
        $('subbtn').disabled = true; $('subbtn').textContent = 'Submitting…';
        let t; try { t = await api('/tickets', { method: 'POST', body: { title: wiz.title.trim(), description: wiz.desc.trim(), locationId: +wiz.loc, categoryId: wiz.cat || null, priority: wiz.pri || null } }) } catch (e) { $('subbtn').disabled = false; $('subbtn').textContent = '🚀 Submit ticket'; throw e }
        for (const f of wiz.files) { try { const fd = new FormData(); fd.append('file', f.file); await api(`/tickets/${t.id}/attachments`, { method: 'POST', form: fd }) } catch (e) { toast('Photo upload failed: ' + e.message, true) } }
        confetti(); wiz = null;
        view(`<div class="card" style="max-width:640px;margin:30px auto;text-align:center"><div style="font-size:60px">🎉</div><h1 style="margin:6px 0">Ticket ${esc(t.ticketNumber)} created</h1>
   <p class="muted">${t.assignedTo ? `Automatically assigned to <b>${esc(t.assignedTo)}</b> (${esc(t.department)}).` : `Routed to <b>${esc(t.department)}</b>. A team member will pick it up soon.`}</p>
   <div style="text-align:left">${stepper(t.status)}</div><p>${tag(t.priority, 'p')} · Fix target: <b>${fdate(t.resolutionDueAt)}</b></p>
   <div class="row" style="justify-content:center;margin-top:16px"><a class="btn" href="#/ticket/${t.id}">Track this ticket</a><a class="btn ghost" href="#/new">Report another</a></div></div>`);
    })
}

/* ================= ticket page ================= */
async function ticketPage(id) {
    const t = await api('/tickets/' + id);
    let staffOpts = '';
    if (isHead()) { try { const u = await api('/users?role=Staff' + (me.departmentId ? '&departmentId=' + me.departmentId : '')); staffOpts = u.filter(s => s.isActive).map(s => `<option value="${s.id}">${esc(s.fullName)}${s.isAvailable ? '' : ' (away)'}</option>`).join('') } catch { } }
    const mine = t.createdBy === me.fullName, canClaim = isStaff() && ['Submitted', 'Reopened'].includes(t.status) && !t.assignedTo;
    const L = { InProgress: '▶ Start work', Resolved: '✅ Mark resolved', Closed: '🔒 Close ticket', Reopened: '↩ Reopen', OnHold: '⏸ Put on hold', Rejected: '🚫 Reject', Escalated: '🔺 Escalate', Assigned: '👤 Mark assigned' };
    const needNote = ['OnHold', 'Rejected', 'Reopened'];
    const msgs = [...t.comments.map(c => ({ c, at: c.createdAt }))];
    view(`<div class="pg-h"><div><a href="#/tickets" class="muted">← Back to tickets</a><h1 style="margin-top:6px">${esc(t.title)}</h1>
    <div class="row" style="margin-top:8px"><b>${esc(t.ticketNumber)}</b>${tag(t.status, 's')}${tag(t.priority, 'p')}<span class="tag">${emoji(t.category)} ${esc(t.category)}</span><span class="tag">${esc(t.department)}</span>${t.escalationLevel ? `<span class="tag s-Escalated">🔺 Escalation L${t.escalationLevel}</span>` : ''}${t.duplicateOf ? `<span class="tag">Linked to ${esc(t.duplicateOf)}</span>` : ''}</div></div></div>
  <div class="tp"><div class="grid">
    <div class="card"><h3>Progress</h3>${stepper(t.status)}${t.resolutionNote ? `<div class="dup" style="background:rgba(34,160,107,.1);border-color:rgba(34,160,107,.4)"><b>Resolution:</b> ${esc(t.resolutionNote)}</div>` : ''}</div>
    <div class="card"><h3>Description</h3><p style="margin:0;line-height:1.6">${esc(t.description)}</p>
      ${t.attachments.length ? `<div style="margin-top:14px">${t.attachments.map(a => `<div class="att">📎 <a onclick="dlAtt(${t.id},${a.id},'${esc(a.fileName).replace(/'/g, '')}')">${esc(a.fileName)}</a><span class="muted">${Math.round(a.sizeBytes / 1024)} KB</span></div>`).join('')}</div>` : ''}
      <div style="margin-top:12px"><input type="file" id="af" class="hide" onchange="upAtt(${t.id},this.files[0])"><button class="btn ghost sm" onclick="$('af').click()">📎 Attach file</button></div></div>
    <div class="card"><h3>💬 Conversation</h3><div class="chat" id="chat">${msgs.map(({ c }) => `<div class="msg ${c.user === me.fullName ? 'me' : ''} ${c.isInternal ? 'int' : ''}"><small>${esc(c.user)}${c.isInternal ? ' · internal note' : ''} · ${ago(c.createdAt)}</small>${esc(c.message)}</div>`).join('') || '<p class="muted">No messages yet. Add details or ask a question below.</p>'}</div>
      <div class="row" style="margin-top:14px;flex-wrap:nowrap"><input id="cmsg" placeholder="Write a message…" onkeydown="if(event.key==='Enter')comment(${t.id})"><button class="btn" onclick="comment(${t.id})">Send</button></div>
      ${isStaffUp() ? '<label style="margin:8px 0 0"><input type="checkbox" id="cint" style="width:auto;margin-right:6px">Internal note (hidden from reporter)</label>' : ''}</div>
    <div class="card"><h3>🕑 Timeline</h3><div class="tl">${t.history.map(h => `<div>${h.oldStatus ? tag(h.oldStatus, 's') + ' → ' : ''}${tag(h.newStatus, 's')} <small class="muted">${fdate(h.changedAt)} · ${esc(h.changedBy || 'system')}</small>${h.note ? `<div class="muted">${esc(h.note)}</div>` : ''}</div>`).join('')}
      ${t.assignments.map(a => `<div>👤 Assigned to <b>${esc(a.assignedTo)}</b> ${a.isAutomatic ? '<span class="tag">auto</span>' : ''} <small class="muted">${fdate(a.assignedAt)}</small>${a.reason ? `<div class="muted">${esc(a.reason)}</div>` : ''}</div>`).join('')}
      ${t.escalations.map(e => `<div>🔺 Escalated (L${e.level}) to <b>${esc(e.escalatedTo)}</b> <small class="muted">${fdate(e.escalatedAt)}</small><div class="muted">${esc(e.reason)}</div></div>`).join('')}</div></div>
  </div>
  <div class="grid" style="align-content:start">
    <div class="card" style="text-align:center"><h3 style="justify-content:center">SLA clock</h3>${ring(t.slaPercentConsumed, 150, t.isSlaBreached ? 'breached' : 'used')}<p class="muted" style="margin:10px 0 0">Resolution due<br><b style="color:var(--ink)">${fdate(t.resolutionDueAt)}</b></p></div>
    <div class="card"><h3>Details</h3>${[['📍 Location', t.location], ['🙋 Reported by', t.createdBy], ['👤 Assigned to', t.assignedTo || 'Not assigned yet'], ['🕒 Created', fdate(t.createdAt)], ['⚡ First response', t.firstRespondedAt ? fdate(t.firstRespondedAt) : 'Waiting'], ['🔁 Reopened', t.reopenCount + ' time(s)']].map(([k, v]) => `<div class="row sp" style="padding:8px 0;border-bottom:1px solid var(--line)"><span class="muted">${k}</span><b style="text-align:right">${esc(v)}</b></div>`).join('')}</div>
    <div class="card"><h3>Actions</h3><div class="grid" style="gap:8px">
      ${canClaim ? `<button class="btn" onclick="act(${t.id},'claim')">✋ Claim this ticket</button>` : ''}
      ${t.allowedNextStatuses.map(s => `<button class="btn ${s === 'Resolved' || s === 'InProgress' ? '' : 'ghost'}" onclick="changeStatus(${t.id},'${s}',${needNote.includes(s) || s === 'Resolved'})">${L[s] || nice(s)}</button>`).join('') || (canClaim ? '' : '<span class="muted">No actions available right now.</span>')}
      ${isHead() && staffOpts ? `<label>Assign to</label><div class="row" style="flex-wrap:nowrap"><select id="asg">${staffOpts}</select><button class="btn dark sm" onclick="assign(${t.id})">Assign</button></div>` : ''}</div></div>
    ${t.status === 'Resolved' && mine && !t.feedback ? `<div class="card" style="border-color:var(--green)"><h3 style="justify-content:center">Rate the fix</h3><div class="stars" id="stars">${[1, 2, 3, 4, 5].map(n => `<span data-n="${n}" onmouseover="starHover(${n})" onmouseout="starHover(window.rate||0)" onclick="window.rate=${n};starHover(${n})">★</span>`).join('')}</div><textarea id="rcom" placeholder="Anything to add? (optional)" style="min-height:60px;margin-top:12px"></textarea><button class="btn" style="width:100%;margin-top:10px" onclick="feedback(${t.id})">Submit feedback</button></div>` : ''}
    ${t.feedback ? `<div class="card"><h3>Feedback</h3><div style="font-size:24px;color:#FFB400">${'★'.repeat(t.feedback.rating)}<span style="color:var(--line)">${'★'.repeat(5 - t.feedback.rating)}</span></div><p class="muted">${esc(t.feedback.comment || '')}</p></div>` : ''}
  </div></div>`);
    window.rate = 0; const ch = $('chat'); if (ch) ch.scrollTop = ch.scrollHeight;
}
function starHover(n) { document.querySelectorAll('#stars span').forEach(s => s.classList.toggle('on', +s.dataset.n <= n)) }
const reload = () => route();
const act = (id, a) => go(async () => { await api(`/tickets/${id}/${a}`, { method: 'POST' }); toast('Done ✓'); reload() });
const changeStatus = (id, s, needNote) => go(async () => {
    let note = null;
    if (needNote) { note = await ask(nice(s) + ' – add a note', s === 'Resolved' ? 'What was done to fix it?' : 'Reason', { placeholder: 'Write a short note…', required: s !== 'Resolved' }); if (note === null) return }
    await api(`/tickets/${id}/status`, { method: 'POST', body: { newStatus: s, note: note || null } }); toast('Status → ' + nice(s)); if (s === 'Resolved') confetti(); reload()
});
const assign = id => go(async () => { await api(`/tickets/${id}/assign`, { method: 'POST', body: { staffId: +$('asg').value, reason: 'Assigned from web portal' } }); toast('Assigned ✓'); reload() });
const comment = id => go(async () => { const m = $('cmsg').value.trim(); if (!m) return; await api(`/tickets/${id}/comments`, { method: 'POST', body: { message: m, isInternal: !!$('cint')?.checked } }); reload() });
const feedback = id => go(async () => { if (!window.rate) { toast('Tap a star first', true); return } await api(`/tickets/${id}/feedback`, { method: 'POST', body: { rating: window.rate, comment: $('rcom').value || null } }); toast('Thanks for your feedback 💛'); confetti(); reload() });
const upAtt = (id, f) => go(async () => { if (!f) return; if (f.size > 5 * 1024 * 1024) throw new Error('File is larger than 5 MB'); const fd = new FormData(); fd.append('file', f); await api(`/tickets/${id}/attachments`, { method: 'POST', form: fd }); toast('File attached'); reload() });
const dlAtt = (id, aid, name) => go(async () => { const r = await fetch(`/api/tickets/${id}/attachments/${aid}`, { headers: { Authorization: 'Bearer ' + token } }); if (!r.ok) throw new Error('Download failed'); const a = document.createElement('a'); a.href = URL.createObjectURL(await r.blob()); a.download = name; a.click() });

/* ================= staff / head: kanban board ================= */
async function board() {
    const qs = new URLSearchParams({ pageSize: 100 }); if (me.role === 'Staff') qs.set('assignedToId', me.id);
    const [r, pool] = await Promise.all([api('/tickets?' + qs), me.role === 'Staff' ? api('/tickets?pageSize=30&status=Submitted') : Promise.resolve({ items: [] })]);
    let items = r.items.filter(t => !['Closed', 'Rejected'].includes(t.status));
    if (me.role === 'Staff') { const ids = new Set(items.map(t => t.id)); items = items.concat(pool.items.filter(t => !ids.has(t.id) && !t.assignedTo)) }
    const cols = [['new', '🆕 New / unassigned', ['Submitted', 'Reopened'], null], ['asg', '👤 Assigned', ['Assigned'], null], ['prog', '🔧 In progress', ['InProgress', 'OnHold', 'Escalated'], 'InProgress'], ['done', '✅ Resolved', ['Resolved'], 'Resolved']];
    const me2 = await api('/users/me').catch(() => me);
    view(`<div class="pg-h"><div><h1>Work board</h1><p>Drag a card to move it forward · ${items.length} active tickets</p></div>
    ${me.role === 'Staff' || me.role === 'DepartmentHead' ? `<label class="row" style="margin:0;gap:10px;cursor:pointer"><span>Available for new work</span><input type="checkbox" ${me2.isAvailable ? 'checked' : ''} style="width:auto;transform:scale(1.4)" onchange="setAvail(this.checked)"></label>` : ''}</div>
  <div class="kb">${cols.map(([k, title, sts, target]) => { const list = items.filter(t => sts.includes(t.status)); return `<div class="col" data-target="${target || ''}" ondragover="if(this.dataset.target){event.preventDefault();this.classList.add('over')}" ondragleave="this.classList.remove('over')" ondrop="dropCard(event,this)"><h4><span>${title}</span><span>${list.length}</span></h4>${list.map(t => `<div class="kc" draggable="true" data-id="${t.id}" ondragstart="event.dataTransfer.setData('id','${t.id}');this.classList.add('drag')" ondragend="this.classList.remove('drag')" onclick="location.hash='#/ticket/${t.id}'"><div class="row sp"><small class="muted">${esc(t.ticketNumber)}</small>${tag(t.priority, 'p')}</div><b>${esc(t.title)}</b><div class="muted" style="font-size:12.5px">📍 ${esc(t.location)}</div><div class="row sp" style="margin-top:8px">${t.status === 'OnHold' || t.status === 'Escalated' ? tag(t.status, 's') : '<span></span>'}<small class="${t.isSlaBreached ? 'breach' : 'muted'}">${t.isSlaBreached ? 'Breached' : '⏱ ' + slaLeft(t.minutesRemaining)}</small></div>${k === 'new' && me.role === 'Staff' ? `<button class="btn sm" style="margin-top:8px;width:100%" onclick="event.stopPropagation();act(${t.id},'claim')">✋ Claim</button>` : ''}</div>`).join('') || '<div class="empty" style="padding:24px 8px;font-size:13px">Nothing here</div>'}</div>` }).join('')}</div>`);
}
const setAvail = v => go(async () => { await api('/users/me/availability', { method: 'PUT', body: { isAvailable: v } }); toast(v ? 'You are available for new tickets' : 'You will not get new auto-assignments') });
function dropCard(e, col) {
    e.preventDefault(); col.classList.remove('over'); const id = e.dataTransfer.getData('id'), to = col.dataset.target; if (!id || !to) return;
    changeStatus(+id, to, to === 'Resolved');
}

/* ================= admin / head analytics ================= */
let rangeDays = 30;
async function analytics() {
    const to = new Date(), from = new Date(Date.now() - rangeDays * 864e5);
    const q = `?from=${from.toISOString()}&to=${to.toISOString()}`;
    const [d, br, weak] = await Promise.all([api('/analytics/dashboard' + q), api('/sla/breaches').catch(() => []), api('/network/weak-zones?days=30').catch(() => [])]);
    const kp = [['📥', 'Total tickets', d.totalTickets, 0, '', 'rgba(79,91,213,.14)'], ['⏳', 'Open', d.openTickets, 0, '', 'rgba(229,161,0,.16)'], ['✅', 'Resolved', d.resolvedTickets, 0, '', 'rgba(34,160,107,.15)'], ['🚨', 'SLA breached', d.breachedTickets, 0, '', 'rgba(229,72,77,.14)'], ['🎯', 'SLA compliance', d.slaCompliancePercent, 1, '%', 'rgba(24,169,153,.16)'], ['⚙️', 'Avg resolution', d.avgResolutionHours, 1, ' h', 'rgba(139,92,246,.15)'], ['⚡', 'First response', d.avgFirstResponseMinutes, 0, ' min', 'rgba(242,107,29,.15)'], ['⭐', 'Avg rating', d.avgRating, 1, ' / 5', 'rgba(229,161,0,.16)']];
    const dep = d.departments; const maxT = Math.max(1, ...dep.map(x => x.total));
    view(`<div class="pg-h"><div><h1>${me.role === 'DepartmentHead' ? 'Department dashboard' : 'Campus dashboard'}</h1><p>Live picture of campus issues · last ${rangeDays} days</p></div>
    <div class="row"><div class="chips">${[7, 30, 60, 90].map(n => `<button class="chip ${rangeDays === n ? 'on' : ''}" onclick="rangeDays=${n};route()">${n}d</button>`).join('')}</div><button class="btn ghost sm" onclick="exportCsv()">⬇ CSV</button>${['Admin', 'SuperAdmin'].includes(me.role) ? '<button class="btn dark sm" onclick="runSla()">▶ Run SLA check</button>' : ''}</div></div>
  <div class="grid kpis">${kp.map(([i, l, v, dec, suf, bg]) => `<div class="card kpi"><div class="ico" style="background:${bg}">${i}</div><div class="v" data-count="${v ?? ''}" data-dec="${dec}" data-suf="${suf}">0</div><div class="l">${l}</div></div>`).join('')}</div>
  <div class="grid cols3" style="margin-top:16px"><div class="card"><h3>Tickets over time</h3>${areaChart(d.trend)}</div>
   <div class="card" style="text-align:center"><h3 style="justify-content:center">SLA compliance</h3>${ring(d.slaCompliancePercent ?? 0, 190, 'on target')}<p class="muted" style="margin:12px 0 0">${d.breachedTickets} tickets breached their deadline</p></div></div>
  <div class="grid cols2" style="margin-top:16px">
   <div class="card"><h3>By status</h3>${donut(d.byStatus, it => STATUS_COL[it.name] || '#888', d.totalTickets, 'tickets')}</div>
   <div class="card"><h3>By priority</h3>${donut(d.byPriority, (it) => ({ Critical: '#E5484D', High: '#F26B1D', Medium: '#E5A100', Low: '#8E99BD' }[it.name] || '#888'), d.totalTickets, 'tickets')}</div>
   <div class="card"><h3>Department performance</h3>${dep.map((x, i) => `<div style="margin:14px 0"><div class="row sp"><b>${esc(x.department)}</b><span class="muted" style="font-size:13px">${x.total} tickets · SLA ${x.slaCompliancePercent == null ? '—' : x.slaCompliancePercent.toFixed(0) + '%'} · ⭐ ${x.avgRating == null ? '—' : x.avgRating.toFixed(1)}</span></div><div class="bar" style="margin-top:6px;display:flex" data-tip="<b>${esc(x.department)}</b><br>Resolved: ${x.resolved}<br>Open: ${x.open}<br>Breached: ${x.breached}"><i style="width:${x.resolved / maxT * 100}%;border-radius:5px 0 0 5px;background:#22A06B"></i><i style="width:${x.open / maxT * 100}%;border-radius:0;background:#E5A100"></i></div></div>`).join('')}<div class="row muted" style="font-size:12.5px"><span><span class="dot" style="color:#22A06B"></span> Resolved</span><span><span class="dot" style="color:#E5A100"></span> Open</span></div></div>
   <div class="card"><h3>🔥 Hotspot buildings</h3>${hbars(d.hotspotBuildings.slice(0, 6))}</div>
   <div class="card"><h3>🚨 Needs attention <a href="#/breaches">View all</a></h3>${br.slice(0, 5).map(t => `<div class="row sp" style="padding:10px 0;border-bottom:1px solid var(--line);cursor:pointer" onclick="location.hash='#/ticket/${t.id}'"><div><b>${esc(t.ticketNumber)}</b> ${esc(t.title)}<div class="muted" style="font-size:12.5px">${esc(t.department)} · ${esc(t.assignedTo || 'unassigned')}</div></div>${tag(t.priority, 'p')}</div>`).join('') || '<div class="empty"><div class="e">🎉</div>No SLA breaches</div>'}</div>
   <div class="card"><h3>📡 Weakest Wi-Fi zones <a href="#/network">Map</a></h3>${weak.slice(0, 5).map(z => `<div class="row sp" style="padding:9px 0;border-bottom:1px solid var(--line)"><span>${esc(z.location)}</span><b style="color:var(--red)">${Math.round(z.qualityScore)}/100</b></div>`).join('') || '<div class="empty"><div class="e">📶</div>All zones healthy</div>'}</div>
  </div>`);
}
async function exportCsv() { go(async () => { const r = await fetch('/api/analytics/export/tickets.csv', { headers: { Authorization: 'Bearer ' + token } }); if (!r.ok) throw new Error('Export failed'); const a = document.createElement('a'); a.href = URL.createObjectURL(await r.blob()); a.download = 'tickets.csv'; a.click() }) }
const runSla = () => go(async () => { const r = await api('/sla/run', { method: 'POST' }); toast(`SLA run: ${r.reminders} reminders · ${r.escalations} escalations · ${r.autoClosed} auto-closed`) });

async function breaches() {
    const r = await api('/sla/breaches');
    view(`<div class="pg-h"><div><h1>SLA breaches</h1><p>${r.length} tickets past their deadline</p></div></div><div class="card" style="padding:6px 8px">${tbl(r)}</div>`);
}

/* ================= network ================= */
async function network() {
    const z = await api('/network/zones?days=30'); z.sort((a, b) => a.qualityScore - b.qualityScore);
    const col = r => r === 'Good' ? '#22A06B' : r === 'Fair' ? '#E5A100' : '#E5484D';
    const cnt = r => z.filter(x => x.rating === r).length;
    view(`<div class="pg-h"><div><h1>Network map</h1><p>Wi-Fi quality by location, last 30 days</p></div><a class="btn" href="#/wifi">📶 Add measurement</a></div>
  <div class="grid kpis"><div class="card kpi"><div class="ico" style="background:rgba(229,72,77,.14)">🔴</div><div class="v" data-count="${cnt('Weak')}">0</div><div class="l">Weak zones</div></div><div class="card kpi"><div class="ico" style="background:rgba(229,161,0,.16)">🟡</div><div class="v" data-count="${cnt('Fair')}">0</div><div class="l">Fair zones</div></div><div class="card kpi"><div class="ico" style="background:rgba(34,160,107,.15)">🟢</div><div class="v" data-count="${cnt('Good')}">0</div><div class="l">Good zones</div></div></div>
  <div class="card" style="margin-top:16px"><h3>Heat grid</h3><div class="heat">${z.map(x => `<div style="background:${col(x.rating)}" data-tip="<b>${esc(x.location)}</b><br>↓ ${x.avgDownloadMbps.toFixed(1)} Mbps · ${x.avgLatencyMs.toFixed(0)} ms<br>Loss ${x.avgPacketLoss.toFixed(1)}% · ${x.samples} samples"><b>${Math.round(x.qualityScore)}</b>${esc(x.location)}</div>`).join('')}</div></div>
  <div class="card" style="margin-top:16px;padding:6px 8px"><table><tr><th>Location</th><th>Score</th><th>Download</th><th>Latency</th><th>Loss</th><th>Samples</th><th>Tickets</th></tr>${z.map(x => `<tr><td><b>${esc(x.location)}</b></td><td style="width:200px"><div class="row" style="flex-wrap:nowrap"><div class="bar" style="flex:1"><i style="width:${x.qualityScore}%;background:${col(x.rating)}"></i></div><b style="color:${col(x.rating)}">${Math.round(x.qualityScore)}</b></div></td><td>${x.avgDownloadMbps.toFixed(1)} Mbps</td><td>${x.avgLatencyMs.toFixed(0)} ms</td><td>${x.avgPacketLoss.toFixed(1)}%</td><td>${x.samples}</td><td>${x.networkTickets}</td></tr>`).join('')}</table></div>`);
}

/* ================= Wi-Fi test (all roles) ================= */
async function wifi() {
    const byB = {}; ref.locs.forEach(l => (byB[l.building] ??= []).push(l));
    view(`<div class="pg-h"><div><h1>Wi-Fi quality test</h1><p>Help us find weak spots – run a speed test, then report the numbers here</p></div></div>
  <div class="grid cols2"><div class="card"><h3>1 · Measure latency</h3><p class="muted" style="margin-top:0">We time a few round trips to the campus server from your device.</p>
    <div style="text-align:center;margin:18px 0"><div style="font-size:54px;font-weight:800" id="lat">—</div><div class="muted">milliseconds</div></div><button class="btn" style="width:100%" onclick="measureLat()" id="latb">▶ Run test</button>
    <p class="muted" style="font-size:13px">For download &amp; upload, run any speed test (fast.com, speedtest.net) and type the results on the right.</p></div>
  <div class="card"><h3>2 · Report</h3>
    <label>Location</label><select id="wl">${Object.entries(byB).map(([b, ls]) => `<optgroup label="${esc(b)}">${ls.map(l => `<option value="${l.id}">${esc(l.displayName)}</option>`).join('')}</optgroup>`).join('')}</select>
    <div class="row" style="flex-wrap:nowrap;gap:12px"><div style="flex:1"><label>Download (Mbps)</label><input id="wdn" type="number" min="0" step="0.1" value="25"></div><div style="flex:1"><label>Upload (Mbps)</label><input id="wup" type="number" min="0" step="0.1" value="10"></div></div>
    <div class="row" style="flex-wrap:nowrap;gap:12px"><div style="flex:1"><label>Latency (ms)</label><input id="wlt" type="number" min="0" step="1" value="40"></div><div style="flex:1"><label>Packet loss (%)</label><input id="wpl" type="number" min="0" max="100" step="0.1" value="0"></div></div>
    <button class="btn" style="width:100%;margin-top:18px" onclick="sendWifi()">📤 Submit measurement</button></div></div>`);
}
const measureLat = () => go(async () => {
    const b = $('latb'); b.disabled = true; b.textContent = 'Testing…'; const ts = [];
    for (let i = 0; i < 5; i++) { const t = performance.now(); await fetch('/health?' + Math.random(), { cache: 'no-store' }); ts.push(performance.now() - t) }
    ts.sort((a, b) => a - b); const m = Math.round(ts[Math.floor(ts.length / 2)]); $('lat').textContent = m; $('wlt').value = m; b.disabled = false; b.textContent = '↻ Run again';
});
const sendWifi = () => go(async () => {
    await api('/network/measurements', { method: 'POST', body: { locationId: +$('wl').value, downloadMbps: +$('wdn').value, uploadMbps: +$('wup').value, latencyMs: +$('wlt').value, packetLossPercent: +$('wpl').value, signalStrengthDbm: null, ticketId: null } });
    toast('Thank you! Measurement recorded 📶'); confetti();
});

/* ================= restore session ================= */
try { const s = JSON.parse(sessionStorage.getItem('cc') || 'null'); if (s) { token = s.token; me = s.me; go(start) } } catch { }
