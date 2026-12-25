/* Solène Stays — signed-in app.
   Customer  -> #/rooms, #/rooms/{id}   (browse, search, room detail)
   Admin     -> #/admin, #/admin/{id}   (inventory, availability)
   The server owns the role (cookie session); this file only follows the route the server returns. */
(() => {
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => [...r.querySelectorAll(s)];
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const rs = n => 'Rs ' + Math.round(n).toLocaleString('en-PK');
  const debounce = (fn, ms) => { let t; return (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); }; };
  const FALLBACK = 'data:image/svg+xml,' + encodeURIComponent(
    '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 800 600"><rect width="800" height="600" fill="#F2F2F2"/><g fill="none" stroke="#B0B0B0" stroke-width="10" stroke-linecap="round" stroke-linejoin="round"><path d="M250 380V280h300v100M230 380h340M270 280v-40h110v40M420 280v-40h110v40"/></g></svg>');
  const STATUS = {
    Available:   { label: 'Available',   dot: '#15803D', bg: '#E8F7EE', fg: '#166534', note: 'Available to book' },
    Booked:      { label: 'Booked',      dot: '#E31C5F', bg: '#FFF0F3', fg: '#B4173F', note: 'Currently booked' },
    Maintenance: { label: 'Maintenance', dot: '#B45309', bg: '#FEF3C7', fg: '#92400E', note: 'Temporarily unavailable' }
  };
  const ICON = {
    pin: '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 21s7-6.2 7-11.5A7 7 0 0 0 5 9.5C5 14.8 12 21 12 21z"/><circle cx="12" cy="9.5" r="2.5"/></svg>',
    users: '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="9" cy="8" r="3.5"/><path d="M2.5 20c.8-3.6 3.4-5.5 6.5-5.5s5.7 1.9 6.5 5.5M16 4.8a3.5 3.5 0 0 1 0 6.4M18 14.8c2 .6 3.1 2.3 3.5 5.2"/></svg>',
    check: '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><path d="M5 12.5l4.5 4.5L19 7.5"/></svg>',
    left: '<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><path d="M15 5l-7 7 7 7"/></svg>',
    right: '<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><path d="M9 5l7 7-7 7"/></svg>',
    x: '<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round"><path d="M6 6l12 12M18 6L6 18"/></svg>',
    link: '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M10 14a4.5 4.5 0 0 0 6.4 0l3-3a4.5 4.5 0 0 0-6.4-6.4l-1 1M14 10a4.5 4.5 0 0 0-6.4 0l-3 3a4.5 4.5 0 0 0 6.4 6.4l1-1"/></svg>'
  };
  const sun = '<svg width="26" height="26" viewBox="0 0 28 28" fill="none"><circle cx="14" cy="14" r="5" fill="#FF385C"/><g stroke="#FF385C" stroke-width="2" stroke-linecap="round"><path d="M14 2v4M14 22v4M2 14h4M22 14h4M5.5 5.5l2.8 2.8M19.7 19.7l2.8 2.8M5.5 22.5l2.8-2.8M19.7 8.3l2.8-2.8"/></g></svg>';

  let session = null, view = null, meta = null;
  const drawer = { open: false, id: null, images: [], idx: 0, via: false, lastFocus: null, seq: 0 };

  /* ---------------- API ---------------- */
  async function api(method, path, body) {
    const r = await fetch('/api' + path, { method, headers: body ? { 'Content-Type': 'application/json' } : undefined, body: body ? JSON.stringify(body) : undefined });
    if (r.status === 401) { window.leaveApp('Your session expired. Sign in again.'); throw new Error('session'); }
    const data = await r.json().catch(() => ({}));
    if (!r.ok) throw new Error(data.error || 'Something went wrong. Try again.');
    return data;
  }
  const say = msg => window.toast(esc(msg));

  /* ---------------- Shell ---------------- */
  function start(s) {
    session = s;
    const admin = s.role === 'Admin';
    $('#app').innerHTML = `
      <header class="sticky top-0 z-30 border-b border-[#E5DFD5] bg-[#FAF7F2]/90 backdrop-blur-md">
        <div class="mx-auto flex h-16 max-w-7xl items-center justify-between px-4 sm:px-6 lg:px-8">
          <a href="${esc(s.homeRoute)}" class="flex items-center gap-2" aria-label="Solène home">${sun}<span class="serif text-xl font-semibold">Solène</span>
            ${admin ? '<span class="ml-1 rounded-full bg-[#222] px-2.5 py-0.5 text-xs font-semibold text-white">Admin</span>' : ''}</a>
          <div class="flex items-center gap-3">
            ${admin ? '' : '<a id="nav-rm" href="#/rooms" class="rounded-full px-3 py-2 text-sm font-semibold hover:bg-[#F7F7F7]">Browse rooms</a><a id="nav-bk" href="#/bookings" class="rounded-full px-3 py-2 text-sm font-semibold hover:bg-[#F7F7F7]">My bookings</a><a id="nav-sv" href="#/services" class="rounded-full px-3 py-2 text-sm font-semibold hover:bg-[#F7F7F7]">Guest services</a>'}
            <div class="hidden text-right sm:block"><p class="text-sm font-medium leading-tight">${esc(s.fullName)}</p><p class="text-xs text-[#717171]">${esc(s.workspace)}</p></div>
            <span class="flex h-9 w-9 items-center justify-center rounded-full bg-[#FFF0F3] text-sm font-semibold text-[#E31C5F]" aria-hidden="true">${esc(s.fullName.trim()[0] || '?').toUpperCase()}</span>
            <button id="signout" class="rounded-full border border-[#DDD] px-4 py-2 text-sm font-semibold hover:bg-[#F7F7F7]">Sign out</button>
          </div>
        </div>
      </header>
      <main id="view"></main>
      <div id="drawer-root"></div>`;
    $('#signout').onclick = async () => { try { await fetch('/api/auth/logout', { method: 'POST' }); } finally { window.leaveApp(); } };
    $('#app').addEventListener('error', e => { if (e.target.tagName === 'IMG' && !e.target.dataset.fb) { e.target.dataset.fb = 1; e.target.src = FALLBACK; } }, true);
    window.addEventListener('hashchange', onHash);
    document.addEventListener('keydown', onKey);
    route(false);
  }
  function stop() {
    window.removeEventListener('hashchange', onHash);
    document.removeEventListener('keydown', onKey);
    if (view?.stop) view.stop();
    unlock(); drawer.open = false; drawer.id = null; view = null; meta = null; session = null;
    $('#app').innerHTML = '';
  }

  /* ---------------- Routing (role-based) ---------------- */
  const onHash = () => route(true);
  function route(fromNav) {
    const admin = session.role === 'Admin';
    const nr = $('#nav-rm'), nb = $('#nav-bk'), ns = $('#nav-sv');
    if (nr) nr.classList.toggle('bg-[#F2F2F2]', location.hash.startsWith('#/rooms'));
    if (nb) nb.classList.toggle('bg-[#F2F2F2]', location.hash === '#/bookings');
    if (ns) ns.classList.toggle('bg-[#F2F2F2]', location.hash.startsWith('#/services'));

    if (location.hash === '#/bookings' && !admin) {            // customer's reservations (Module 3)
      if (view?.stop && view.kind !== 'bookings') view.stop();
      if (!view || view.kind !== 'bookings') view = mountBookings($('#view'));
      closeDrawerUi(); return;
    }
    const sv = location.hash.match(/^#\/services(?:\?bookingId=(\d+))?$/);
    if (sv && !admin && window.GuestServices) {                // customer's hospitality services (Module 4)
      if (view?.stop) view.stop();
      view = window.GuestServices.mount($('#view'), bkCtx(), sv[1]);
      closeDrawerUi(); return;
    }
    const m = location.hash.match(/^#\/(rooms|admin)(?:\/(\d+))?$/);
    // Anything that doesn't belong to this role (or isn't a route at all) goes to the role's home.
    if (!m || (m[1] === 'admin') !== admin) { location.replace(session.homeRoute); return; }
    const kind = admin ? 'admin' : 'customer';
    if (!view || view.kind !== kind) {
      if (view?.stop) view.stop();
      view = admin && window.AdminPanel
        ? window.AdminPanel.mount($('#view'), bkCtx(), mountCatalog)
        : mountCatalog($('#view'), kind);
    }
    if (m[2]) openDrawer(+m[2], fromNav && !drawer.open); else closeDrawerUi();
  }
  const baseRoute = () => session.homeRoute;

  /* ---------------- Bookings (Module 3: logic lives in bookings.js) ---------------- */
  const bkCtx = () => ({ api, esc, rs, say, ICON, FALLBACK });
  function mountBookings(root) { window.Bookings.mountList(root, bkCtx()); return { kind: 'bookings' }; }

  /* ---------------- Catalog (customer cards / admin inventory) ---------------- */
  function mountCatalog(root, kind, opts = {}) {
    const admin = kind === 'admin';
    const embedded = !!opts.embedded;
    const f = { location: '', typeId: null, maxPrice: null, status: '', sort: 'featured' };
    let rooms = [], seq = 0, failed = false;
    const self = { kind, rooms: () => rooms };

    root.innerHTML = `<div class="${embedded ? '' : 'mx-auto max-w-7xl px-4 pb-20 pt-8 sm:px-6 lg:px-8'}">
      ${embedded ? '' : `<h1 class="serif text-3xl font-semibold sm:text-4xl">${admin ? 'Room inventory' : 'Find a room for your next stay'}</h1>`}
      <p id="sub" class="mt-1 min-h-6 text-[#717171]"></p>
      ${admin ? '<div id="summary" class="mt-4"></div>' : ''}
      <div id="filters" class="mt-6 ${admin ? '' : 'lg:sticky lg:top-[76px] lg:z-20'}"></div>
      <div id="results" class="mt-6"></div></div>`;

    (async () => {
      try {
        meta = meta || await api('GET', '/rooms/filters');
        const total = meta.locations.reduce((n, l) => n + l.rooms, 0), cities = new Set(meta.locations.map(l => l.city)).size;
        $('#sub', root).textContent = total
          ? (admin ? `${total} rooms across ${cities} ${cities === 1 ? 'city' : 'cities'}. Change availability right from the list.`
                   : `${total} rooms across ${cities} ${cities === 1 ? 'city' : 'cities'}, from ${rs(meta.minPrice)} a night.`)
          : '';
        drawFilters(); load();
        if (admin) loadSummary();
      } catch (e) { if (e.message !== 'session') showError(e.message, () => mountCatalog(root, kind)); }
    })();

    /* ----- filter bar ----- */
    function sliderBounds() {
      const lo = Math.floor(meta.minPrice / 500) * 500, hi = Math.ceil(meta.maxPrice / 1000) * 1000;
      return { lo, hi: hi > lo ? hi : lo + 1000 };
    }
    function drawFilters() {
      const { lo, hi } = sliderBounds();
      const places = [...new Set(meta.locations.flatMap(l => [l.city, l.area]))].sort();
      $('#filters', root).innerHTML = `
      <form class="rounded-2xl border border-[#EBEBEB] bg-white p-4 shadow-[0_2px_14px_rgba(0,0,0,.06)]" onsubmit="return false" role="search" aria-label="Search rooms">
        <div class="grid gap-4 md:grid-cols-2 lg:grid-cols-[1.15fr_1.2fr_auto_auto]">
          <label class="block"><span class="mb-1 block text-sm font-medium">City or area</span>
            <span class="relative block"><span class="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-[#717171]">${ICON.pin}</span>
            <input id="f-loc" type="search" list="places" autocomplete="off" placeholder="Lahore, Gulberg, Hunza…" maxlength="120" class="w-full rounded-xl border border-[#DDD] py-2.5 pl-9 pr-3 text-sm"></span>
            <datalist id="places">${places.map(p => `<option value="${esc(p)}">`).join('')}</datalist></label>
          <div><div class="mb-1 flex items-baseline justify-between text-sm"><label for="f-price" class="font-medium">Max price per night</label><output id="f-price-out" class="font-semibold"></output></div>
            <input id="f-price" type="range" min="${lo}" max="${hi}" step="500" value="${hi}" class="mt-2 w-full accent-[#FF385C]" aria-describedby="f-price-out"></div>
          <div><span class="mb-1 block text-sm font-medium" id="st-label">Availability</span>
            <div role="group" aria-labelledby="st-label" class="flex rounded-xl bg-[#F2F2F2] p-1 text-sm font-medium">
              ${[['', 'Any'], ['Available', 'Available'], ['Booked', 'Booked'], ['Maintenance', 'Maintenance']].map(([v, l]) =>
                `<button type="button" data-status="${v}" class="st flex-1 rounded-lg px-3 py-1.5 transition">${l}</button>`).join('')}</div></div>
          <label class="block"><span class="mb-1 block text-sm font-medium">Sort by</span>
            <select id="f-sort" class="w-full rounded-xl border border-[#DDD] bg-white px-3 py-2.5 text-sm">
              <option value="featured">Featured</option><option value="price_asc">Price: low to high</option><option value="price_desc">Price: high to low</option></select></label>
        </div>
        <div class="mt-4 flex gap-2 overflow-x-auto pb-1" role="group" aria-label="Room type">
          <button type="button" data-type="" class="ty shrink-0 rounded-full border px-4 py-1.5 text-sm font-medium transition">All types</button>
          ${meta.types.map(t => `<button type="button" data-type="${t.id}" title="${esc(t.description)}" class="ty shrink-0 rounded-full border px-4 py-1.5 text-sm font-medium transition">${esc(t.name)}</button>`).join('')}
        </div></form>`;

      const bar = $('#filters', root), debounced = debounce(load, 250);
      $('#f-loc', bar).oninput = e => { f.location = e.target.value.trim(); debounced(); };
      $('#f-price', bar).oninput = e => { f.maxPrice = +e.target.value >= hi ? null : +e.target.value; paintBar(); debounced(); };
      $('#f-sort', bar).onchange = e => { f.sort = e.target.value; load(); };
      $$('.st', bar).forEach(b => b.onclick = () => { f.status = b.dataset.status; paintBar(); load(); });
      $$('.ty', bar).forEach(b => b.onclick = () => { f.typeId = b.dataset.type ? +b.dataset.type : null; paintBar(); load(); });
      paintBar();
    }
    function paintBar() {
      const bar = $('#filters', root); if (!bar.firstElementChild) return;
      const { hi } = sliderBounds();
      $('#f-price-out', bar).textContent = f.maxPrice ? `Up to ${rs(f.maxPrice)}` : 'Any price';
      $('#f-price', bar).value = f.maxPrice ?? hi;
      $('#f-sort', bar).value = f.sort;
      $$('.st', bar).forEach(b => { const on = b.dataset.status === f.status; b.setAttribute('aria-pressed', on);
        b.className = 'st flex-1 rounded-lg px-3 py-1.5 transition ' + (on ? 'bg-white text-[#222] shadow' : 'text-[#717171] hover:text-[#222]'); });
      $$('.ty', bar).forEach(b => { const on = (b.dataset.type ? +b.dataset.type : null) === f.typeId; b.setAttribute('aria-pressed', on);
        b.className = 'ty shrink-0 rounded-full border px-4 py-1.5 text-sm font-medium transition ' + (on ? 'border-[#FF385C] bg-[#FF385C] text-white' : 'border-[#DDD] hover:border-[#222]'); });
    }
    const active = () => {
      const a = [];
      if (f.location) a.push({ k: 'location', t: f.location });
      if (f.typeId) a.push({ k: 'typeId', t: meta.types.find(t => t.id === f.typeId)?.name || 'Type' });
      if (f.maxPrice) a.push({ k: 'maxPrice', t: `Up to ${rs(f.maxPrice)}` });
      if (f.status) a.push({ k: 'status', t: STATUS[f.status].label });
      return a;
    };
    const clear = k => { ({ location: () => f.location = '', typeId: () => f.typeId = null, maxPrice: () => f.maxPrice = null, status: () => f.status = '' })[k](); };

    /* ----- results ----- */
    async function load() {
      const my = ++seq; failed = false;
      $('#results', root).setAttribute('aria-busy', 'true');
      if (!rooms.length) skeleton();
      const q = new URLSearchParams();
      if (f.location) q.set('location', f.location);
      if (f.typeId) q.set('typeId', f.typeId);
      if (f.maxPrice) q.set('maxPrice', f.maxPrice);
      if (f.status) q.set('status', f.status);
      q.set('sort', f.sort);
      try {
        const res = await api('GET', '/rooms?' + q);
        if (my !== seq) return;               // a newer search is already running
        rooms = res.rooms; paintResults();
      } catch (e) { if (my === seq && e.message !== 'session') { failed = true; showError(e.message, load); } }
      finally { if (my === seq) $('#results', root).removeAttribute('aria-busy'); }
    }
    self.reload = load;
    function skeleton() {
      $('#results', root).innerHTML = admin
        ? `<div class="divide-y divide-[#EEE] rounded-2xl border border-[#DDDDDD] bg-white">${'<div class="flex items-center gap-4 p-4"><div class="shimmer h-14 w-20 rounded-lg"></div><div class="flex-1 space-y-2"><div class="shimmer h-3 w-1/3 rounded"></div><div class="shimmer h-3 w-1/2 rounded"></div></div></div>'.repeat(6)}</div>`
        : `<div class="grid gap-x-6 gap-y-9 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">${'<div class="rounded-2xl bg-white p-2.5 border border-[#EBEBEB]"><div class="shimmer aspect-[4/3] rounded-xl"></div><div class="mt-3 h-3 w-2/3 rounded shimmer"></div><div class="mt-2 h-3 w-1/2 rounded shimmer"></div></div>'.repeat(8)}</div>`;
    }
    function showError(msg, retry) {
      $('#results', root).innerHTML = `<div class="mx-auto max-w-md rounded-2xl border border-[#EBEBEB] p-10 text-center" role="alert">
        <p class="serif text-2xl font-semibold">We couldn’t load the rooms</p><p class="mt-2 text-[#717171]">${esc(msg)} Check your connection and try again.</p>
        <button id="retry" class="mt-5 rounded-xl bg-[#FF385C] px-5 py-2.5 font-semibold text-white hover:bg-[#E31C5F]">Try again</button></div>`;
      $('#retry', root).onclick = retry;
    }
    function pills() {
      const a = active(); if (!a.length) return '';
      return `<div class="mt-2 flex flex-wrap items-center gap-2">${a.map(p => `<button data-clear="${p.k}" class="flex items-center gap-1.5 rounded-full border border-[#DDD] py-1 pl-3 pr-2 text-sm hover:border-[#222]" aria-label="Remove filter ${esc(p.t)}">${esc(p.t)}<span class="text-[#717171]">${ICON.x.replace('width="18" height="18"', 'width="14" height="14"')}</span></button>`).join('')}
        <button data-clear="all" class="px-2 text-sm font-semibold underline underline-offset-2">Clear all</button></div>`;
    }
    function paintResults() {
      const el = $('#results', root);
      const head = `<div class="mb-5"><p role="status" aria-live="polite" class="font-medium">${rooms.length} ${rooms.length === 1 ? 'room' : 'rooms'}${active().length ? ' match your filters' : ''}</p>${pills()}</div>`;
      el.innerHTML = head + (rooms.length ? (admin ? inventory(rooms) : `<div class="grid gap-6 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">${rooms.map(card).join('')}</div>`) : empty());
      $$('[data-clear]', el).forEach(b => b.onclick = () => { b.dataset.clear === 'all' ? ['location', 'typeId', 'maxPrice', 'status'].forEach(clear) : clear(b.dataset.clear); $('#f-loc', root).value = f.location; paintBar(); load(); });
      if (admin) {
        $$('select[data-room]', el).forEach(s => s.onchange = () => setStatus(s));
        if (opts.onEditRoom) $$('[data-edit-room]', el).forEach(b => b.onclick = () => opts.onEditRoom(+b.dataset.editRoom));
      }
    }
    function empty() {
      const a = active();
      return `<div class="mx-auto max-w-lg rounded-2xl border border-dashed border-[#DDD] px-6 py-14 text-center">
        <svg class="mx-auto" width="150" height="110" viewBox="0 0 150 110" fill="none" aria-hidden="true"><rect x="22" y="52" width="86" height="34" rx="8" fill="#FFF0F3"/><rect x="22" y="34" width="14" height="52" rx="5" fill="#FFC9D4"/><rect x="40" y="42" width="30" height="16" rx="7" fill="#fff" stroke="#FFC9D4" stroke-width="2"/><circle cx="106" cy="52" r="20" fill="#fff" stroke="#FF385C" stroke-width="5"/><path d="M121 67l15 15" stroke="#FF385C" stroke-width="6" stroke-linecap="round"/><path d="M98 52h16" stroke="#FF385C" stroke-width="4" stroke-linecap="round"/></svg>
        <h2 class="serif mt-4 text-2xl font-semibold">${a.length ? 'No rooms match these filters' : (admin ? 'No rooms in the inventory yet' : 'No rooms are listed yet')}</h2>
        <p class="mt-2 text-[#717171]">${a.length ? 'Try removing a filter or widening your price. Everything is still here, just hidden by the current search.'
          : (admin ? 'Rooms you add to the database will show up here.' : 'Check back soon. New rooms appear here as soon as they’re added.')}</p>
        ${a.length ? `<div class="mt-6 flex flex-wrap justify-center gap-2">${a.map(p => `<button data-clear="${p.k}" class="rounded-full border border-[#DDD] px-4 py-1.5 text-sm hover:border-[#222]">Remove “${esc(p.t)}”</button>`).join('')}</div>
        <button data-clear="all" class="mt-5 rounded-xl bg-[#FF385C] px-5 py-2.5 font-semibold text-white hover:bg-[#E31C5F]">Clear all filters</button>` : ''}</div>`;
    }
    const badge = s => { const t = STATUS[s]; return `<span class="inline-flex items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold" style="background:${t.bg};color:${t.fg}"><span class="h-1.5 w-1.5 rounded-full" style="background:${t.dot}"></span>${t.label}</span>`; };
    function card(r, idx) {
      const off = r.status !== 'Available';
      return `<a href="#/rooms/${r.id}" style="--i:${idx}" class="stagger-item sol-card group block rounded-2xl border border-[#EBEBEB] bg-white p-3 outline-offset-4" aria-label="${esc(r.name)}, ${esc(r.location)}, ${rs(r.price)} per night, ${STATUS[r.status].label}">
        <div class="relative aspect-[4/3] overflow-hidden rounded-xl bg-[#F4EFE6]">
          <img src="${esc(r.cover || FALLBACK)}" alt="" loading="lazy" decoding="async" class="sol-card-img h-full w-full object-cover ${off ? 'saturate-[.5]' : ''}">
          <span class="absolute left-3 top-3 rounded-full bg-white/95 shadow-sm backdrop-blur-md">${badge(r.status)}</span>
          <span class="absolute bottom-3 right-3 rounded-full bg-[#222]/80 px-2.5 py-1 text-xs font-medium text-white backdrop-blur-md">${esc(r.type)}</span></div>
        <div class="mt-3 px-0.5"><h3 class="font-semibold leading-snug">${esc(r.name)}</h3>
          <p class="text-sm text-[#717171]">${esc(r.location)}</p>
          <p class="text-sm text-[#717171]">Up to ${r.maxGuests} ${r.maxGuests === 1 ? 'guest' : 'guests'}</p>
          <p class="mt-1 tabular-nums"><span class="font-semibold">${rs(r.price)}</span> <span class="text-[#717171]">per night</span></p></div></a>`;
    }
    function inventory(list) {
      return `<div class="overflow-hidden rounded-2xl border border-[#DDDDDD] bg-white shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]">
        <div class="hidden grid-cols-[minmax(0,2.2fr)_minmax(0,1.2fr)_minmax(0,.85fr)_minmax(0,.55fr)_minmax(0,1.35fr)] gap-4 bg-[#F4EFE6] px-4 py-2.5 text-sm font-medium text-[#595959] md:grid"><span>Room</span><span>Location</span><span>Price per night</span><span>Guests</span><span>Availability &amp; Edit</span></div>
        <ul class="divide-y divide-[#EEE]">${list.map((r, idx) => `<li style="--i:${idx}" class="stagger-item grid grid-cols-[auto_minmax(0,1fr)] items-center gap-x-4 gap-y-2 px-4 py-3 transition-colors hover:bg-[#FAF7F2]/60 md:grid-cols-[minmax(0,2.2fr)_minmax(0,1.2fr)_minmax(0,.85fr)_minmax(0,.55fr)_minmax(0,1.35fr)]">
          <a href="#/admin/${r.id}" class="col-span-2 flex min-w-0 items-center gap-3 md:col-span-1" aria-label="View ${esc(r.name)}">
            <img src="${esc(r.cover || FALLBACK)}" alt="" loading="lazy" class="h-14 w-20 shrink-0 rounded-lg object-cover"><span class="min-w-0"><span class="block truncate font-semibold">${esc(r.name)}</span><span class="block text-sm text-[#717171]">${esc(r.type)}<span class="md:hidden"> · ${esc(r.location)} · ${rs(r.price)}</span></span></span></a>
          <span class="hidden text-sm md:block">${esc(r.location)}</span>
          <span class="hidden text-sm font-medium tabular-nums md:block">${rs(r.price)}</span>
          <span class="hidden text-sm tabular-nums md:block">${r.maxGuests}</span>
          <span class="col-span-2 flex items-center gap-2 md:col-span-1">${select(r)}<button type="button" data-edit-room="${r.id}" class="shrink-0 rounded-lg border border-[#DDD] px-2.5 py-2 text-xs font-semibold hover:bg-[#F4EFE6]">Edit</button></span></li>`).join('')}</ul></div>`;
    }
    const select = r => { const t = STATUS[r.status];
      return `<select data-room="${r.id}" data-prev="${r.status}" aria-label="Availability for ${esc(r.name)}" class="w-full rounded-lg border-0 px-3 py-2 text-sm font-semibold" style="background:${t.bg};color:${t.fg}">
        ${Object.keys(STATUS).map(k => `<option value="${k}" ${k === r.status ? 'selected' : ''}>${STATUS[k].label}</option>`).join('')}</select>`; };
    async function setStatus(sel) {
      const id = +sel.dataset.room, prev = sel.dataset.prev, next = sel.value, r = rooms.find(x => x.id === id);
      sel.disabled = true;
      try {
        await api('PUT', `/admin/rooms/${id}/availability`, { status: next });
        r.status = next; sel.dataset.prev = next;
        const t = STATUS[next]; sel.style.background = t.bg; sel.style.color = t.fg;
        say(`${r.name} is now ${t.label.toLowerCase()}.`); loadSummary();
      } catch (e) { sel.value = prev; if (e.message !== 'session') say(e.message); }
      finally { sel.disabled = false; }
    }

    /* ----- admin summary ----- */
    async function loadSummary() {
      const el = $('#summary', root); if (!el) return;
      try {
        const s = await api('GET', '/admin/summary'), max = Math.max(1, ...s.byType.map(t => t.rooms));
        const tile = (label, n, st, i) => `<div style="--i:${i}" class="stagger-item rounded-2xl border border-[#DDDDDD] bg-white p-4 shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]"><p class="flex items-center gap-2 text-sm text-[#717171]">${st ? `<span class="h-2 w-2 rounded-full" style="background:${st.dot}"></span>` : ''}${label}</p><p class="serif mt-1 text-3xl font-semibold tabular-nums">${n}</p></div>`;
        el.innerHTML = `<div class="grid gap-4 lg:grid-cols-[1.1fr_1fr]">
          <div class="grid grid-cols-2 gap-4">${tile('Total rooms', s.total, null, 0)}${tile('Available', s.available, STATUS.Available, 1)}${tile('Booked', s.booked, STATUS.Booked, 2)}${tile('Under maintenance', s.maintenance, STATUS.Maintenance, 3)}</div>
          <div style="--i:4" class="stagger-item rounded-2xl border border-[#DDDDDD] bg-white p-4 shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]"><div class="flex items-baseline justify-between"><h2 class="font-semibold">Rooms by type</h2><p class="text-sm text-[#717171] tabular-nums">Average ${rs(s.avgPrice)} per night</p></div>
            <ul class="mt-3 space-y-2">${s.byType.map(t => `<li class="flex items-center gap-3 text-sm"><span class="w-16 shrink-0">${esc(t.type)}</span><span class="h-2 flex-1 overflow-hidden rounded-full bg-[#F4EFE6]"><span class="step-fill block h-2 rounded-full bg-[#FF385C]" style="width:${t.rooms / max * 100}%"></span></span><span class="w-5 text-right font-medium tabular-nums">${t.rooms}</span></li>`).join('')}</ul></div></div>`;
      } catch (e) { if (e.message !== 'session') el.innerHTML = `<p class="text-sm text-[#C13515]" role="alert">${esc(e.message)}</p>`; }
    }
    return self;
  }

  /* ---------------- Room detail drawer ---------------- */
  function ensureDrawer() {
    const root = $('#drawer-root');
    if (root.firstElementChild) return;
    root.innerHTML = `<div id="dr" class="fixed inset-0 z-50 hidden" role="dialog" aria-modal="true" aria-label="Room details">
      <div id="dr-back" class="sol-drawer-back absolute inset-0 bg-black/45 opacity-0 backdrop-blur-[2px]"></div>
      <aside id="dr-panel" class="sol-drawer-panel absolute inset-y-0 right-0 flex w-full max-w-[580px] translate-x-full flex-col bg-white shadow-2xl"></aside></div>`;
    $('#dr-back').onclick = closeDrawer;
  }
  function lock() { document.body.style.overflow = 'hidden'; }
  function unlock() { document.body.style.overflow = ''; }

  function openDrawer(id, via) {
    ensureDrawer();
    if (drawer.open && drawer.id === id) return;
    if (!drawer.open) { drawer.lastFocus = document.activeElement; drawer.via = !!via; }
    drawer.open = true; drawer.id = id; drawer.images = []; drawer.idx = 0;
    const dr = $('#dr'), panel = $('#dr-panel');
    dr.classList.remove('hidden'); lock();
    panel.innerHTML = drawerFrame('<div class="shimmer aspect-[4/3]"></div><div class="space-y-3 p-6"><div class="shimmer h-4 w-1/4 rounded"></div><div class="shimmer h-7 w-2/3 rounded"></div><div class="shimmer h-4 w-1/2 rounded"></div><div class="shimmer h-20 rounded"></div></div>');
    requestAnimationFrame(() => { $('#dr-back').classList.remove('opacity-0'); panel.classList.remove('translate-x-full'); });
    $('#dr-close').focus();
    const my = ++drawer.seq;
    api('GET', '/rooms/' + id).then(r => { if (my === drawer.seq && drawer.open) paintDrawer(r); })
      .catch(e => { if (my !== drawer.seq || e.message === 'session') return;
        $('#dr-body').innerHTML = `<div class="p-8 text-center" role="alert"><p class="serif text-2xl font-semibold">We couldn’t open this room</p><p class="mt-2 text-[#717171]">${esc(e.message)}</p>
          <button id="dr-retry" class="mt-5 rounded-xl bg-[#FF385C] px-5 py-2.5 font-semibold text-white hover:bg-[#E31C5F]">Try again</button></div>`;
        $('#dr-retry').onclick = () => { drawer.id = null; openDrawer(id, drawer.via); }; });
  }
  function drawerFrame(inner) {
    return `<div id="dr-body" class="flex-1 overflow-y-auto">${inner}</div>
      <button id="dr-close" class="absolute left-4 top-4 flex h-10 w-10 items-center justify-center rounded-full bg-white shadow-md hover:bg-[#F7F7F7]" aria-label="Close room details">${ICON.x}</button>`;
  }
  function paintDrawer(r) {
    drawer.images = r.images.length ? r.images : [{ url: FALLBACK, caption: null }];
    const st = STATUS[r.status];
    $('#dr-panel').setAttribute('aria-label', r.name);
    $('#dr-body').innerHTML = `
      <div class="relative bg-[#F2F2F2]" id="gal" aria-roledescription="carousel" aria-label="${esc(r.name)} photos">
        <div class="aspect-[4/3] overflow-hidden"><img id="g-main" alt="" class="h-full w-full object-cover ${r.status !== 'Available' ? 'saturate-[.6]' : ''}"></div>
        <button id="g-prev" class="absolute left-3 top-1/2 flex h-10 w-10 -translate-y-1/2 items-center justify-center rounded-full bg-white/95 shadow-md hover:bg-white" aria-label="Previous photo">${ICON.left}</button>
        <button id="g-next" class="absolute right-3 top-1/2 flex h-10 w-10 -translate-y-1/2 items-center justify-center rounded-full bg-white/95 shadow-md hover:bg-white" aria-label="Next photo">${ICON.right}</button>
        <span id="g-cap" class="absolute bottom-3 left-3 rounded-full bg-[#222]/80 px-3 py-1 text-xs font-medium text-white backdrop-blur"></span>
        <span id="g-count" class="absolute bottom-3 right-3 rounded-full bg-[#222]/80 px-3 py-1 text-xs font-medium text-white backdrop-blur" aria-live="polite"></span></div>
      <div class="flex gap-2 overflow-x-auto px-6 pt-4" id="g-thumbs" role="group" aria-label="Choose photo">${drawer.images.map((im, i) =>
        `<button data-i="${i}" class="relative h-16 w-24 shrink-0 overflow-hidden rounded-lg" aria-label="Photo ${i + 1}${im.caption ? ': ' + esc(im.caption) : ''}"><img src="${esc(im.url)}" alt="" class="h-full w-full object-cover"></button>`).join('')}</div>
      <div class="px-6 pb-8 pt-6">
        <div class="flex flex-wrap items-center gap-2"><span class="rounded-full bg-[#F2F2F2] px-3 py-1 text-xs font-semibold">${esc(r.type)}</span>
          <span class="inline-flex items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold" style="background:${st.bg};color:${st.fg}"><span class="h-1.5 w-1.5 rounded-full" style="background:${st.dot}"></span>${st.label}</span></div>
        <h2 class="serif mt-3 text-3xl font-semibold leading-tight">${esc(r.name)}</h2>
        <p class="mt-1 flex items-center gap-1.5 text-[#717171]">${ICON.pin}${esc(r.location)}</p>
        <div class="mt-5 flex items-center gap-5 border-y border-[#EEE] py-4 text-sm">
          <span class="flex items-center gap-2">${ICON.users}Up to ${r.maxGuests} ${r.maxGuests === 1 ? 'guest' : 'guests'}</span>
          <span class="text-[#717171]">${esc(r.typeDescription)}</span></div>
        <h3 class="mt-6 font-semibold">About this room</h3>
        <p class="mt-2 leading-relaxed text-[#444]">${esc(r.description)}</p>
        ${r.amenities.length ? `<h3 class="mt-6 font-semibold">What’s included</h3><ul class="mt-3 grid grid-cols-2 gap-x-4 gap-y-2.5 text-sm">${r.amenities.map(a => `<li class="flex items-center gap-2"><span class="text-[#FF385C]">${ICON.check}</span>${esc(a)}</li>`).join('')}</ul>` : ''}
        <div id="bk-slot"></div>
      </div>`;
    const panel = $('#dr-panel');
    // sticky footer: price + availability
    panel.insertAdjacentHTML('beforeend', `<footer class="flex items-center justify-between gap-4 border-t border-[#EEE] bg-white px-6 py-4">
      <p><span class="serif text-2xl font-semibold">${rs(r.price)}</span> <span class="text-[#717171]">per night</span></p>
      <div class="flex items-center gap-3"><span class="flex items-center gap-2 text-sm font-medium" style="color:${st.fg}"><span class="h-2 w-2 rounded-full" style="background:${st.dot}"></span>${st.note}</span>
        ${session.role === 'Admin' && view?.openRoomEditor ? '<button id="dr-edit" class="rounded-xl bg-[#222] px-3.5 py-2 text-sm font-semibold text-white hover:bg-black">Edit &amp; photos</button>' : ''}
        <button id="dr-copy" class="flex items-center gap-2 rounded-xl border border-[#DDD] px-3.5 py-2 text-sm font-semibold hover:bg-[#F7F7F7]">${ICON.link}Copy link</button></div></footer>`);
    $('#g-prev').onclick = () => go(-1); $('#g-next').onclick = () => go(1);
    $$('#g-thumbs button').forEach(b => b.onclick = () => show(+b.dataset.i));
    $('#dr-copy').onclick = copyLink;
    if ($('#dr-edit')) $('#dr-edit').onclick = () => view.openRoomEditor(r.id);
    let x0 = null; const g = $('#gal');
    g.ontouchstart = e => x0 = e.touches[0].clientX;
    g.ontouchend = e => { if (x0 !== null && Math.abs(e.changedTouches[0].clientX - x0) > 50) go(e.changedTouches[0].clientX < x0 ? 1 : -1); x0 = null; };
    if (session.role === 'Customer' && window.Bookings) window.Bookings.mountForm($('#bk-slot'), r, bkCtx());
    show(0);
  }
  function show(i) {
    const n = drawer.images.length; if (!n) return;
    drawer.idx = (i + n) % n; const im = drawer.images[drawer.idx];
    const main = $('#g-main'); main.src = im.url; main.alt = im.caption || `Photo ${drawer.idx + 1}`; delete main.dataset.fb;
    $('#g-cap').textContent = im.caption || ''; $('#g-cap').classList.toggle('hidden', !im.caption);
    $('#g-count').textContent = `${drawer.idx + 1} / ${n}`;
    $$('#g-thumbs button').forEach((b, k) => { const on = k === drawer.idx; b.className = 'relative h-16 w-24 shrink-0 overflow-hidden rounded-lg transition ' + (on ? 'ring-2 ring-[#FF385C] ring-offset-2' : 'opacity-70 hover:opacity-100'); b.setAttribute('aria-current', on); if (on) b.scrollIntoView({ block: 'nearest', inline: 'center' }); });
    $('#g-prev').classList.toggle('hidden', n < 2); $('#g-next').classList.toggle('hidden', n < 2); $('#g-count').classList.toggle('hidden', n < 2);
  }
  const go = d => show(drawer.idx + d);
  async function copyLink() {
    try { await navigator.clipboard.writeText(location.href); say('Link copied.'); }
    catch { const t = document.createElement('textarea'); t.value = location.href; document.body.appendChild(t); t.select(); const ok = document.execCommand('copy'); t.remove(); say(ok ? 'Link copied.' : 'Copy this page’s address from your browser bar.'); }
  }
  // Closing goes back one step if the drawer was opened from the list, so Back and Close behave the same.
  function closeDrawer() { if (!drawer.open) return; if (drawer.via) history.back(); else location.replace(baseRoute()); }
  function closeDrawerUi() {
    if (!drawer.open) return;
    drawer.open = false; drawer.id = null; drawer.seq++;
    const panel = $('#dr-panel'); $('#dr-back').classList.add('opacity-0'); panel.classList.add('translate-x-full');
    unlock();
    setTimeout(() => { if (!drawer.open) $('#dr').classList.add('hidden'); }, 300);
    if (drawer.lastFocus && document.contains(drawer.lastFocus)) drawer.lastFocus.focus();
  }
  function onKey(e) {
    if (!drawer.open) return;
    if (e.key === 'Escape') { e.preventDefault(); closeDrawer(); }
    else if (e.key === 'ArrowLeft' && drawer.images.length && !/INPUT|SELECT/.test(e.target.tagName)) go(-1);
    else if (e.key === 'ArrowRight' && drawer.images.length && !/INPUT|SELECT/.test(e.target.tagName)) go(1);
    else if (e.key === 'Tab') {   // keep focus inside the drawer
      const items = $$('#dr-panel button, #dr-panel a[href], #dr-panel select, #dr-panel input').filter(el => !el.disabled && el.offsetParent !== null);
      if (!items.length) return;
      const first = items[0], last = items[items.length - 1];
      if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
      else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
      else if (!$('#dr-panel').contains(document.activeElement)) { e.preventDefault(); first.focus(); }
    }
  }

  window.App = { start, stop };
})();
