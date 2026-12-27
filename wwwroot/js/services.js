/* Solène Stays — Module 4: Guest Hospitality Services (FR-07 Laundry, FR-08 Cleaning, FR-09 Food Delivery).
   app.js passes ctx = { api, esc, rs, say, ICON, FALLBACK }. */
window.GuestServices = (() => {
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => [...r.querySelectorAll(s)];

  const REQ_BADGE = {
    Pending:    { l: 'Pending',     dot: '#D97706', bg: '#FEF3C7', fg: '#92400E' },
    InProgress: { l: 'In Progress', dot: '#2563EB', bg: '#E0EEFF', fg: '#1D4ED8' },
    Completed:  { l: 'Completed',   dot: '#15803D', bg: '#E8F7EE', fg: '#166534' },
    Cancelled:  { l: 'Cancelled',   dot: '#9B1C1C', bg: '#FDECEA', fg: '#9B1C1C' }
  };

  const FOOD_BADGE = {
    Pending:            { l: 'Pending',          dot: '#D97706', bg: '#FEF3C7', fg: '#92400E' },
    Preparing:          { l: 'Preparing',        dot: '#7C3AED', bg: '#F3E8FF', fg: '#6B21A8' },
    'Out for Delivery': { l: 'Out for Delivery', dot: '#2563EB', bg: '#E0EEFF', fg: '#1D4ED8' },
    Delivered:          { l: 'Delivered',        dot: '#15803D', bg: '#E8F7EE', fg: '#166534' },
    Cancelled:          { l: 'Cancelled',        dot: '#9B1C1C', bg: '#FDECEA', fg: '#9B1C1C' }
  };

  const FOOD_STEPS = ['Pending', 'Preparing', 'Out for Delivery', 'Delivered'];

  const badge = (map, status) => {
    const t = map[status] || { l: status, dot: '#555', bg: '#F2F2F2', fg: '#444' };
    return `<span class="inline-flex items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold" style="background:${t.bg};color:${t.fg}"><span class="h-1.5 w-1.5 rounded-full" style="background:${t.dot}"></span>${t.l}</span>`;
  };

  const pad = n => String(n).padStart(2, '0');
  const todayIso = () => { const d = new Date(); return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; };
  const defaultDateTimeLocal = () => {
    const d = new Date(Date.now() + 2 * 3600 * 1000);
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:00`;
  };
  const fmtDate = s => new Date(s + 'T00:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
  const fmtDateTime = s => new Date(s).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });

  function mount(root, ctx, initialBookingId) {
    const { api, esc, rs, say } = ctx;
    let data = { activeBookings: [], laundryRequests: [], cleaningRequests: [], menuItems: [], foodOrders: [] };
    let selectedBookingId = initialBookingId ? +initialBookingId : null;
    let activeTab = 'laundry';
    let menuCategory = 'All';
    let menuSearch = '';
    const cart = new Map(); // menuItemId -> quantity
    let busy = false;
    let pollTimer = null;

    root.innerHTML = `<div class="mx-auto max-w-7xl px-4 pb-20 pt-8 sm:px-6 lg:px-8">
      <div class="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 class="serif text-3xl font-semibold sm:text-4xl">Guest hospitality services</h1>
          <p class="mt-1 text-[#717171]">Request laundry, schedule room cleaning, or order food straight to your room.</p>
        </div>
        <button id="gs-refresh" class="rounded-xl border border-[#DDD] px-4 py-2 text-sm font-semibold hover:bg-[#F7F7F7]">Refresh live status</button>
      </div>
      <div id="gs-kpis" class="mt-6 grid grid-cols-2 gap-3 sm:grid-cols-4"></div>
      <div id="gs-booking-bar" class="mt-6"></div>
      <div id="gs-tabs" class="mt-6"></div>
      <div id="gs-panel" class="mt-6"><div class="shimmer h-56 rounded-2xl border border-[#EBEBEB]"></div></div>
    </div>`;

    $('#gs-refresh', root).onclick = () => load(true);

    async function load(manual = false) {
      try {
        data = await api('GET', '/services/overview');
        if (!data.activeBookings.some(b => b.bookingId === selectedBookingId)) {
          const inStay = data.activeBookings.find(b => b.phase === 'InStay');
          selectedBookingId = (inStay || data.activeBookings[0])?.bookingId ?? null;
        }
        paintAll();
        if (manual) say('Service statuses refreshed.');
      } catch (e) {
        if (e.message === 'session') return;
        $('#gs-panel', root).innerHTML = `<div role="alert" class="rounded-2xl border border-[#F4C7C3] bg-[#FDECEA] p-5 text-[#9B1C1C]">${esc(e.message)}
          <button id="gs-retry" class="ml-2 font-semibold underline">Try again</button></div>`;
        $('#gs-retry', root).onclick = () => load(false);
      }
    }

    function selectedBooking() {
      return data.activeBookings.find(b => b.bookingId === selectedBookingId) || null;
    }

    function paintAll() {
      paintKpis();
      paintBookingBar();
      paintTabs();
      paintPanel();
    }

    function paintKpis() {
      const openLaundry = data.laundryRequests.filter(x => x.status === 'Pending' || x.status === 'InProgress').length;
      const openCleaning = data.cleaningRequests.filter(x => x.status === 'Pending' || x.status === 'InProgress').length;
      const activeFood = data.foodOrders.filter(x => x.status !== 'Delivered' && x.status !== 'Cancelled').length;
      const tile = (label, val, sub, i) => `<div style="--i:${i}" class="stagger-item rounded-2xl border border-[#DDDDDD] bg-white p-4 shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]">
        <p class="text-xs font-medium text-[#717171]">${label}</p>
        <p class="serif mt-1 text-2xl font-semibold tabular-nums">${val}</p>
        <p class="mt-0.5 text-xs text-[#717171]">${sub}</p></div>`;
      $('#gs-kpis', root).innerHTML =
        tile('Active stays', data.activeBookings.length, 'Eligible for services', 0) +
        tile('Open laundry', openLaundry, `${data.laundryRequests.length} total requests`, 1) +
        tile('Open cleaning', openCleaning, `${data.cleaningRequests.length} total requests`, 2) +
        tile('Active food orders', activeFood, `${data.foodOrders.length} total orders`, 3);
    }

    function paintBookingBar() {
      const el = $('#gs-booking-bar', root);
      if (!data.activeBookings.length) {
        el.innerHTML = `<div class="rounded-2xl border border-dashed border-[#DDD] bg-[#FAFAFA] p-6 text-center">
          <p class="serif text-xl font-semibold">No active confirmed bookings</p>
          <p class="mt-1 text-sm text-[#717171]">Hospitality services open automatically once you have a confirmed upcoming or in-progress stay.</p>
          <a href="#/rooms" class="mt-4 inline-block rounded-xl bg-[#FF385C] px-5 py-2.5 text-sm font-semibold text-white hover:bg-[#E31C5F]">Browse rooms</a></div>`;
        return;
      }
      el.innerHTML = `<div class="rounded-2xl border border-[#EBEBEB] bg-[#FAFAFA] p-4">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <div>
            <p class="text-xs font-semibold uppercase tracking-wide text-[#717171]">Active booking for requests &amp; delivery</p>
            <p class="text-sm text-[#444]">Services and food deliveries will be linked to this stay.</p>
          </div>
          <div class="flex flex-wrap gap-2" role="radiogroup" aria-label="Select active booking">
            ${data.activeBookings.map(b => {
              const on = b.bookingId === selectedBookingId;
              const live = b.phase === 'InStay';
              return `<button type="button" data-bk="${b.bookingId}" aria-pressed="${on}" class="rounded-xl border px-3.5 py-2 text-left text-sm transition ${on ? 'border-[#FF385C] bg-white shadow-sm ring-2 ring-[#FF385C]/20' : 'border-[#DDD] bg-white/70 hover:border-[#222]'}">
                <div class="flex items-center gap-2"><span class="font-semibold">${esc(b.roomName)}</span>
                  <span class="rounded-full px-2 py-0.5 text-[11px] font-semibold ${live ? 'bg-[#E8F7EE] text-[#166534]' : 'bg-[#FFF0F3] text-[#B4173F]'}">${live ? 'Staying now' : 'Upcoming'}</span></div>
                <p class="mt-0.5 text-xs text-[#717171]">${esc(b.reference)} · ${fmtDate(b.checkIn)} – ${fmtDate(b.checkOut)}</p>
              </button>`;
            }).join('')}
          </div>
        </div></div>`;
      $$('[data-bk]', el).forEach(b => b.onclick = () => { selectedBookingId = +b.dataset.bk; paintBookingBar(); paintPanel(); });
    }

    function paintTabs() {
      const tabs = [
        ['laundry', `Laundry Service (${data.laundryRequests.length})`],
        ['cleaning', `Room Cleaning (${data.cleaningRequests.length})`],
        ['food', `Food Delivery (${data.foodOrders.length})`]
      ];
      $('#gs-tabs', root).innerHTML = `<div class="inline-flex flex-wrap rounded-full bg-[#F2F2F2] p-1 text-sm font-semibold" role="tablist">
        ${tabs.map(([k, l]) => `<button role="tab" data-gtab="${k}" aria-selected="${activeTab === k}" class="rounded-full px-4 py-2 transition ${activeTab === k ? 'bg-white text-[#222] shadow' : 'text-[#717171] hover:text-[#222]'}">${l}</button>`).join('')}
      </div>`;
      $$('[data-gtab]', root).forEach(b => b.onclick = () => { activeTab = b.dataset.gtab; paintTabs(); paintPanel(); });
    }

    function paintPanel() {
      const el = $('#gs-panel', root);
      if (activeTab === 'laundry') paintLaundry(el);
      else if (activeTab === 'cleaning') paintCleaning(el);
      else paintFood(el);
    }

    /* ---------------- FR-07: Laundry ---------------- */
    function paintLaundry(el) {
      const bk = selectedBooking();
      const minD = todayIso();
      const maxD = bk ? bk.checkOut : '';
      el.innerHTML = `<div class="grid gap-6 lg:grid-cols-[1fr_1.45fr]">
        <section class="rounded-2xl border border-[#EBEBEB] bg-white p-5 shadow-[0_2px_14px_rgba(0,0,0,.05)]">
          <h2 class="serif text-2xl font-semibold">New laundry request</h2>
          <p class="mt-1 text-sm text-[#717171]">Specify pickup date and garment details for wash, dry-clean, or pressing.</p>
          <form id="lr-form" class="mt-4 space-y-4">
            <div><label class="mb-1 block text-sm font-medium">Pickup date</label>
              <input id="lr-date" type="date" min="${minD}" ${maxD ? `max="${maxD}"` : ''} value="${minD}" ${!bk ? 'disabled' : ''} class="w-full rounded-xl border border-[#DDD] px-3.5 py-2.5 text-sm"></div>
            <div><span class="mb-1.5 block text-xs font-medium text-[#717171]">Quick-fill presets</span>
              <div class="flex flex-wrap gap-1.5">
                ${['2 shirts, 1 pair trousers - wash & steam press', 'Express 4-hour pressing service', 'Delicates / wool - dry clean only'].map(p =>
                  `<button type="button" data-lr-preset="${esc(p)}" class="rounded-full border border-[#DDD] px-3 py-1 text-xs hover:border-[#222]">+ ${esc(p.split(' - ')[0])}</button>`).join('')}
              </div></div>
            <div><label class="mb-1 block text-sm font-medium">Garment details &amp; care instructions</label>
              <textarea id="lr-details" rows="3" maxlength="600" placeholder="e.g., 3 cotton shirts, 2 trousers — gentle wash and hanger press" ${!bk ? 'disabled' : ''} class="w-full rounded-xl border border-[#DDD] px-3.5 py-2.5 text-sm"></textarea></div>
            <p id="lr-err" role="alert" class="hidden text-sm text-[#9B1C1C]"></p>
            <button id="lr-submit" ${!bk || busy ? 'disabled' : ''} class="w-full rounded-xl bg-[#FF385C] py-3 text-sm font-semibold text-white transition hover:bg-[#E31C5F] disabled:opacity-40">Submit laundry request</button>
          </form>
        </section>

        <section class="rounded-2xl border border-[#EBEBEB] bg-white p-5 shadow-[0_2px_14px_rgba(0,0,0,.05)]">
          <div class="flex items-center justify-between gap-2">
            <h2 class="serif text-2xl font-semibold">Live laundry tracker</h2>
            <span class="text-xs text-[#717171]">${data.laundryRequests.length} requests</span>
          </div>
          ${data.laundryRequests.length ? `<div class="mt-4 overflow-x-auto">
            <table class="w-full text-left text-sm">
              <thead><tr class="border-b border-[#EEE] text-xs uppercase text-[#717171]">
                <th class="py-2.5 pr-3">Ref</th><th class="py-2.5 pr-3">Room</th><th class="py-2.5 pr-3">Pickup</th><th class="py-2.5 pr-3">Details</th><th class="py-2.5 pr-3">Status</th><th class="py-2.5 text-right">Action</th>
              </tr></thead>
              <tbody class="divide-y divide-[#F2F2F2]">
                ${data.laundryRequests.map((r, idx) => `<tr style="--i:${idx}" class="stagger-item transition-colors hover:bg-[#FAF7F2]/60">
                  <td class="tabular-nums py-3 pr-3 font-semibold whitespace-nowrap">${esc(r.reference)}</td>
                  <td class="py-3 pr-3"><span class="font-medium">${esc(r.roomName)}</span><span class="tabular-nums block text-xs text-[#717171]">${esc(r.bookingRef)}</span></td>
                  <td class="py-3 pr-3 whitespace-nowrap">${fmtDate(r.requestDate)}</td>
                  <td class="py-3 pr-3 max-w-xs text-[#444]">${esc(r.details)}</td>
                  <td class="py-3 pr-3 whitespace-nowrap">${badge(REQ_BADGE, r.status)}</td>
                  <td class="py-3 text-right whitespace-nowrap">${r.canCancel ? `<button data-lr-cancel="${r.id}" class="rounded-lg border border-[#DDD] px-2.5 py-1 text-xs font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel</button>` : '<span class="text-xs text-[#999]">—</span>'}</td>
                </tr>`).join('')}
              </tbody>
            </table></div>` : `<p class="mt-6 rounded-xl border border-dashed border-[#DDD] p-8 text-center text-sm text-[#717171]">No laundry requests submitted yet.</p>`}
        </section>
      </div>`;

      $$('[data-lr-preset]', el).forEach(b => b.onclick = () => { const ta = $('#lr-details', el); ta.value = b.dataset.lrPreset; ta.focus(); });
      $('#lr-form', el).onsubmit = async e => {
        e.preventDefault(); if (!bk || busy) return;
        const errEl = $('#lr-err', el); errEl.classList.add('hidden');
        const details = $('#lr-details', el).value.trim(), requestDate = $('#lr-date', el).value;
        if (!requestDate) { errEl.textContent = 'Select a pickup date.'; errEl.classList.remove('hidden'); return; }
        if (details.length < 3) { errEl.textContent = 'Enter garment details (at least 3 characters).'; errEl.classList.remove('hidden'); return; }
        busy = true; $('#lr-submit', el).disabled = true;
        try {
          await api('POST', '/services/laundry', { bookingId: bk.bookingId, requestDate, details });
          say('Laundry request submitted.');
          await load(false);
        } catch (x) { errEl.textContent = x.message; errEl.classList.remove('hidden'); }
        finally { busy = false; }
      };
      $$('[data-lr-cancel]', el).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { await api('POST', `/services/laundry/${b.dataset.lrCancel}/cancel`); say('Laundry request cancelled.'); await load(false); }
        catch (x) { say(x.message); b.disabled = false; }
      });
    }

    /* ---------------- FR-08: Room Cleaning ---------------- */
    function paintCleaning(el) {
      const bk = selectedBooking();
      const defDt = defaultDateTimeLocal();
      el.innerHTML = `<div class="grid gap-6 lg:grid-cols-[1fr_1.45fr]">
        <section class="rounded-2xl border border-[#EBEBEB] bg-white p-5 shadow-[0_2px_14px_rgba(0,0,0,.05)]">
          <h2 class="serif text-2xl font-semibold">Schedule room cleaning</h2>
          <p class="mt-1 text-sm text-[#717171]">Pick your preferred date and time slot and add any housekeeping preferences.</p>
          <form id="cl-form" class="mt-4 space-y-4">
            <div><label class="mb-1 block text-sm font-medium">Preferred date &amp; time</label>
              <input id="cl-dt" type="datetime-local" value="${defDt}" ${!bk ? 'disabled' : ''} class="w-full rounded-xl border border-[#DDD] px-3.5 py-2.5 text-sm"></div>
            <div><span class="mb-1.5 block text-xs font-medium text-[#717171]">Quick housekeeping options</span>
              <div class="flex flex-wrap gap-1.5">
                ${['Fresh towels & bath amenities', 'Full bed linen change', 'Evening turndown service', 'Eco-friendly supplies only'].map(p =>
                  `<button type="button" data-cl-preset="${esc(p)}" class="rounded-full border border-[#DDD] px-3 py-1 text-xs hover:border-[#222]">+ ${esc(p)}</button>`).join('')}
              </div></div>
            <div><label class="mb-1 block text-sm font-medium">Special notes <span class="font-normal text-[#717171]">(optional)</span></label>
              <textarea id="cl-notes" rows="3" maxlength="500" placeholder="e.g., Extra bath towels, refill drinking water, please knock softly" ${!bk ? 'disabled' : ''} class="w-full rounded-xl border border-[#DDD] px-3.5 py-2.5 text-sm"></textarea></div>
            <p id="cl-err" role="alert" class="hidden text-sm text-[#9B1C1C]"></p>
            <button id="cl-submit" ${!bk || busy ? 'disabled' : ''} class="w-full rounded-xl bg-[#FF385C] py-3 text-sm font-semibold text-white transition hover:bg-[#E31C5F] disabled:opacity-40">Schedule room cleaning</button>
          </form>
        </section>

        <section class="rounded-2xl border border-[#EBEBEB] bg-white p-5 shadow-[0_2px_14px_rgba(0,0,0,.05)]">
          <div class="flex items-center justify-between gap-2">
            <h2 class="serif text-2xl font-semibold">Cleaning status tracker</h2>
            <span class="text-xs text-[#717171]">${data.cleaningRequests.length} requests</span>
          </div>
          ${data.cleaningRequests.length ? `<div class="mt-4 overflow-x-auto">
            <table class="w-full text-left text-sm">
              <thead><tr class="border-b border-[#EEE] text-xs uppercase text-[#717171]">
                <th class="py-2.5 pr-3">Ref</th><th class="py-2.5 pr-3">Room</th><th class="py-2.5 pr-3">Preferred Time</th><th class="py-2.5 pr-3">Notes</th><th class="py-2.5 pr-3">Status</th><th class="py-2.5 text-right">Action</th>
              </tr></thead>
              <tbody class="divide-y divide-[#F2F2F2]">
                ${data.cleaningRequests.map((r, idx) => `<tr style="--i:${idx}" class="stagger-item transition-colors hover:bg-[#FAF7F2]/60">
                  <td class="tabular-nums py-3 pr-3 font-semibold whitespace-nowrap">${esc(r.reference)}</td>
                  <td class="py-3 pr-3"><span class="font-medium">${esc(r.roomName)}</span><span class="tabular-nums block text-xs text-[#717171]">${esc(r.bookingRef)}</span></td>
                  <td class="py-3 pr-3 whitespace-nowrap">${fmtDateTime(r.preferredDateTime)}</td>
                  <td class="py-3 pr-3 max-w-xs text-[#444]">${esc(r.notes || 'Standard room refresh')}</td>
                  <td class="py-3 pr-3 whitespace-nowrap">${badge(REQ_BADGE, r.status)}</td>
                  <td class="py-3 text-right whitespace-nowrap">${r.canCancel ? `<button data-cl-cancel="${r.id}" class="rounded-lg border border-[#DDD] px-2.5 py-1 text-xs font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel</button>` : '<span class="text-xs text-[#999]">—</span>'}</td>
                </tr>`).join('')}
              </tbody>
            </table></div>` : `<p class="mt-6 rounded-xl border border-dashed border-[#DDD] p-8 text-center text-sm text-[#717171]">No cleaning requests scheduled yet.</p>`}
        </section>
      </div>`;

      $$('[data-cl-preset]', el).forEach(b => b.onclick = () => {
        const ta = $('#cl-notes', el);
        ta.value = ta.value.trim() ? `${ta.value.trim()}, ${b.dataset.clPreset}` : b.dataset.clPreset;
      });
      $('#cl-form', el).onsubmit = async e => {
        e.preventDefault(); if (!bk || busy) return;
        const errEl = $('#cl-err', el); errEl.classList.add('hidden');
        const preferredDateTime = $('#cl-dt', el).value, notes = $('#cl-notes', el).value.trim();
        if (!preferredDateTime) { errEl.textContent = 'Select a preferred date and time.'; errEl.classList.remove('hidden'); return; }
        busy = true; $('#cl-submit', el).disabled = true;
        try {
          await api('POST', '/services/cleaning', { bookingId: bk.bookingId, preferredDateTime, notes: notes || null });
          say('Room cleaning scheduled.');
          await load(false);
        } catch (x) { errEl.textContent = x.message; errEl.classList.remove('hidden'); }
        finally { busy = false; }
      };
      $$('[data-cl-cancel]', el).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { await api('POST', `/services/cleaning/${b.dataset.clCancel}/cancel`); say('Cleaning request cancelled.'); await load(false); }
        catch (x) { say(x.message); b.disabled = false; }
      });
    }

    /* ---------------- FR-09: Food Delivery ---------------- */
    function paintFood(el) {
      const bk = selectedBooking();
      const cats = ['All', ...new Set(data.menuItems.map(m => m.category))];
      const filteredMenu = data.menuItems.filter(m =>
        (menuCategory === 'All' || m.category === menuCategory) &&
        (!menuSearch || m.itemName.toLowerCase().includes(menuSearch) || m.description.toLowerCase().includes(menuSearch)));

      // Sync cart against currently available menu items
      const cartRows = [];
      let totalAmount = 0;
      for (const [id, qty] of cart.entries()) {
        const item = data.menuItems.find(m => m.id === id);
        if (!item || !item.isAvailable || qty <= 0) { cart.delete(id); continue; }
        const subtotal = item.price * qty;
        totalAmount += subtotal;
        cartRows.push({ item, qty, subtotal });
      }

      el.innerHTML = `
        <div class="grid gap-6 lg:grid-cols-[1.45fr_1fr]">
          <section class="rounded-2xl border border-[#EBEBEB] bg-white p-5 shadow-[0_2px_14px_rgba(0,0,0,.05)]">
            <div class="flex flex-wrap items-center justify-between gap-3">
              <div><h2 class="serif text-2xl font-semibold">In-room dining menu</h2>
                <p class="text-sm text-[#717171]">Browse dishes by category and adjust quantities for room delivery.</p></div>
              <input id="fd-search" type="search" value="${esc(menuSearch)}" placeholder="Search dishes…" class="rounded-xl border border-[#DDD] px-3.5 py-2 text-sm">
            </div>
            <div class="mt-4 flex flex-wrap gap-2" role="group" aria-label="Menu categories">
              ${cats.map(c => `<button type="button" data-cat="${esc(c)}" class="rounded-full border px-3.5 py-1.5 text-xs font-semibold transition ${menuCategory === c ? 'border-[#FF385C] bg-[#FF385C] text-white' : 'border-[#DDD] hover:border-[#222]'}">${esc(c)}</button>`).join('')}
            </div>
            <div class="mt-4 divide-y divide-[#F0F0F0]">
              ${filteredMenu.length ? filteredMenu.map((m, idx) => {
                const qty = cart.get(m.id) || 0;
                return `<div style="--i:${idx}" class="stagger-item flex flex-col justify-between gap-3 py-3.5 sm:flex-row sm:items-center ${!m.isAvailable ? 'opacity-60' : ''}">
                  <div class="min-w-0 flex-1">
                    <div class="flex flex-wrap items-center gap-2">
                      <span class="font-semibold">${esc(m.itemName)}</span>
                      <span class="rounded-full bg-[#F2F2F2] px-2.5 py-0.5 text-[11px] font-medium text-[#555]">${esc(m.category)}</span>
                      ${m.isAvailable
                        ? '<span class="rounded-full bg-[#E8F7EE] px-2 py-0.5 text-[11px] font-semibold text-[#166534]">Available</span>'
                        : '<span class="rounded-full bg-[#FDECEA] px-2 py-0.5 text-[11px] font-semibold text-[#9B1C1C]">Unavailable</span>'}
                    </div>
                    <p class="mt-0.5 text-xs text-[#717171]">${esc(m.description)}</p>
                    <p class="mt-1 text-sm font-semibold">${rs(m.price)}</p>
                  </div>
                  <div class="flex items-center gap-2 shrink-0">
                    ${m.isAvailable ? `
                      <button type="button" data-dec="${m.id}" ${qty === 0 ? 'disabled' : ''} aria-label="Decrease ${esc(m.itemName)}" class="flex h-8 w-8 items-center justify-center rounded-lg border border-[#DDD] font-semibold hover:bg-[#F7F7F7] disabled:opacity-35">−</button>
                      <span class="w-7 text-center text-sm font-semibold" aria-label="Quantity">${qty}</span>
                      <button type="button" data-inc="${m.id}" aria-label="Increase ${esc(m.itemName)}" class="flex h-8 w-8 items-center justify-center rounded-lg border border-[#222] bg-[#222] font-semibold text-white hover:bg-black">+</button>
                    ` : '<span class="text-xs font-medium text-[#9B1C1C]">Sold out</span>'}
                  </div>
                </div>`;
              }).join('') : '<p class="py-8 text-center text-sm text-[#717171]">No menu items match your filter.</p>'}
            </div>
          </section>

          <aside class="h-fit rounded-2xl border border-[#EBEBEB] bg-white p-5 shadow-[0_2px_14px_rgba(0,0,0,.06)] lg:sticky lg:top-[84px]">
            <h2 class="serif text-2xl font-semibold">Your room tray</h2>
            <p class="mt-1 text-xs text-[#717171]">${bk ? `Delivering to <b>${esc(bk.roomName)}</b> (${esc(bk.reference)})` : 'Select an active booking above to place an order.'}</p>
            ${cartRows.length ? `
              <div class="mt-4 overflow-x-auto">
                <table class="w-full text-sm">
                  <thead><tr class="border-b border-[#EEE] text-xs text-[#717171]">
                    <th class="pb-2 text-left">Item</th><th class="pb-2 text-center">Qty</th><th class="pb-2 text-right">Subtotal</th>
                  </tr></thead>
                  <tbody class="divide-y divide-[#F4F4F4]">
                    ${cartRows.map(c => `<tr>
                      <td class="py-2.5 pr-2"><span class="font-medium">${esc(c.item.ItemName || c.item.itemName)}</span><span class="block text-xs text-[#717171]">${rs(c.item.price)} each</span></td>
                      <td class="py-2.5 text-center font-semibold">${c.qty}</td>
                      <td class="py-2.5 text-right font-semibold">${rs(c.subtotal)}</td>
                    </tr>`).join('')}
                  </tbody>
                </table>
              </div>
              <div class="mt-3 flex items-center justify-between border-t border-[#EBEBEB] pt-3 text-base font-semibold">
                <span>Total Amount</span><span class="tabular-nums">${rs(totalAmount)}</span>
              </div>
              <div class="mt-4"><label class="mb-1 block text-xs font-medium text-[#717171]">Kitchen / delivery notes</label>
                <input id="fd-notes" maxlength="400" placeholder="e.g., Extra cutlery, mild spice, ring softly" class="w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></div>
              <p id="fd-err" role="alert" class="mt-3 hidden text-sm text-[#9B1C1C]"></p>
              <div class="mt-4 flex gap-2">
                <button id="fd-clear" type="button" class="rounded-xl border border-[#DDD] px-3.5 py-2.5 text-sm font-semibold hover:bg-[#F7F7F7]">Clear</button>
                <button id="fd-place" type="button" ${!bk || busy ? 'disabled' : ''} class="flex-1 rounded-xl bg-[#FF385C] py-2.5 text-sm font-semibold text-white hover:bg-[#E31C5F] disabled:opacity-40">Place order · ${rs(totalAmount)}</button>
              </div>`
              : `<div class="mt-4 rounded-xl border border-dashed border-[#DDD] p-6 text-center text-sm text-[#717171]">Use <b>+</b> next to any available dish to build your room delivery order. Line subtotals and total update automatically.</div>`}
          </aside>
        </div>

        <section class="mt-6 rounded-2xl border border-[#EBEBEB] bg-white p-5 shadow-[0_2px_14px_rgba(0,0,0,.05)]">
          <div class="flex items-center justify-between">
            <h2 class="serif text-2xl font-semibold">Food order status tracker</h2>
            <span class="text-xs text-[#717171]">${data.foodOrders.length} orders</span>
          </div>
          ${data.foodOrders.length ? `<div class="mt-4 space-y-4">
            ${data.foodOrders.map((o, idx) => {
              const stepIdx = FOOD_STEPS.indexOf(o.status);
              return `<article style="--i:${idx}" class="stagger-item rounded-2xl border border-[#DDDDDD] bg-white p-4 shadow-[0_6px_20px_-8px_rgba(34,34,34,0.06)]">
                <div class="flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <div class="flex flex-wrap items-center gap-2">
                      <span class="tabular-nums font-semibold">${esc(o.reference)}</span>
                      <span class="text-sm text-[#717171]">${esc(o.deliveryRoom)} · <span class="tabular-nums">${esc(o.bookingRef)}</span></span>
                      ${badge(FOOD_BADGE, o.status)}
                    </div>
                    <p class="mt-0.5 text-xs text-[#717171]">Ordered ${fmtDateTime(o.orderDateTimeUtc)}${o.notes ? ` · Note: "${esc(o.notes)}"` : ''}</p>
                  </div>
                  <div class="flex items-center gap-3">
                    <span class="serif text-xl font-semibold tabular-nums">${rs(o.totalAmount)}</span>
                    ${o.canCancel ? `<button data-fd-cancel="${o.id}" class="rounded-lg border border-[#DDD] px-3 py-1.5 text-xs font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel order</button>` : ''}
                  </div>
                </div>
                ${o.status !== 'Cancelled' ? `<div class="mt-4 grid grid-cols-4 gap-2">
                  ${FOOD_STEPS.map((st, sIdx) => {
                    const reached = stepIdx >= sIdx;
                    return `<div class="text-center">
                      <div class="h-1.5 overflow-hidden rounded-full bg-[#F4EFE6]"><div class="step-fill h-full rounded-full ${reached ? 'bg-[#FF385C]' : ''}" style="width:${reached ? '100%' : '0%'}"></div></div>
                      <p class="mt-1 text-[11px] font-medium ${reached ? 'text-[#222]' : 'text-[#999]'}">${st}</p>
                    </div>`;
                  }).join('')}
                </div>` : ''}
                <div class="mt-4 overflow-x-auto rounded-xl bg-[#FAFAFA] p-3">
                  <table class="w-full text-xs">
                    <thead><tr class="border-b border-[#E5E5E5] text-[#717171]"><th class="pb-1.5 text-left">Item</th><th class="pb-1.5 text-left">Category</th><th class="pb-1.5 text-right">Qty</th><th class="pb-1.5 text-right">Unit Price</th><th class="pb-1.5 text-right">Subtotal</th></tr></thead>
                    <tbody class="divide-y divide-[#EFEFEF]">
                      ${o.items.map(i => `<tr><td class="py-1.5 font-medium">${esc(i.itemName)}</td><td class="py-1.5 text-[#717171]">${esc(i.category)}</td><td class="py-1.5 text-right">${i.quantity}</td><td class="py-1.5 text-right">${rs(i.unitPrice)}</td><td class="py-1.5 text-right font-semibold">${rs(i.subtotal)}</td></tr>`).join('')}
                    </tbody>
                  </table>
                </div>
              </article>`;
            }).join('')}
          </div>` : `<p class="mt-6 rounded-xl border border-dashed border-[#DDD] p-8 text-center text-sm text-[#717171]">You haven’t placed any room food orders yet.</p>`}
        </section>`;

      $('#fd-search', el).oninput = e => { menuSearch = e.target.value.trim().toLowerCase(); paintFood(el); const inp = $('#fd-search', el); inp.focus(); inp.setSelectionRange(inp.value.length, inp.value.length); };
      $$('[data-cat]', el).forEach(b => b.onclick = () => { menuCategory = b.dataset.cat; paintFood(el); });
      $$('[data-inc]', el).forEach(b => b.onclick = () => { const id = +b.dataset.inc; cart.set(id, Math.min(50, (cart.get(id) || 0) + 1)); paintFood(el); });
      $$('[data-dec]', el).forEach(b => b.onclick = () => { const id = +b.dataset.dec; const n = (cart.get(id) || 0) - 1; if (n <= 0) cart.delete(id); else cart.set(id, n); paintFood(el); });
      if ($('#fd-clear', el)) $('#fd-clear', el).onclick = () => { cart.clear(); paintFood(el); };
      if ($('#fd-place', el)) $('#fd-place', el).onclick = async () => {
        if (!bk || !cartRows.length || busy) return;
        const errEl = $('#fd-err', el); errEl.classList.add('hidden');
        busy = true; $('#fd-place', el).disabled = true;
        try {
          const notes = $('#fd-notes', el)?.value.trim() || null;
          const payload = { bookingId: bk.bookingId, items: cartRows.map(c => ({ menuItemId: c.item.id, quantity: c.qty })), notes };
          const placed = await api('POST', '/services/food-orders', payload);
          cart.clear();
          say(`Order ${placed.reference} placed for ${placed.deliveryRoom}.`);
          await load(false);
        } catch (x) { errEl.textContent = x.message; errEl.classList.remove('hidden'); }
        finally { busy = false; }
      };
      $$('[data-fd-cancel]', el).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { await api('POST', `/services/food-orders/${b.dataset.fdCancel}/cancel`); say('Food order cancelled.'); await load(false); }
        catch (x) { say(x.message); b.disabled = false; }
      });
    }

    load(false);
    pollTimer = setInterval(() => { if (document.contains(root)) load(false); else clearInterval(pollTimer); }, 15000);

    return {
      kind: 'services',
      stop: () => { if (pollTimer) clearInterval(pollTimer); }
    };
  }

  return { mount };
})();
