/* Solène Stays — Module 5: Admin Control Panel (FR-10).
   Covers: Add/Edit Rooms & Room Images, Approve/Cancel Bookings, Toggle Menu Availability,
   and Advance Laundry, Cleaning, and FoodOrder statuses. */
window.AdminPanel = (() => {
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => [...r.querySelectorAll(s)];

  const BK_BADGE = {
    Pending:   { l: 'Pending',   dot: '#D97706', bg: '#FEF3C7', fg: '#92400E' },
    Confirmed: { l: 'Confirmed', dot: '#15803D', bg: '#E8F7EE', fg: '#166534' },
    Cancelled: { l: 'Cancelled', dot: '#9B1C1C', bg: '#FDECEA', fg: '#9B1C1C' }
  };
  const PAY_BADGE = {
    Paid:     { l: 'Paid',     dot: '#15803D', bg: '#E8F7EE', fg: '#166534' },
    Pending:  { l: 'Pending',  dot: '#D97706', bg: '#FEF3C7', fg: '#92400E' },
    Refunded: { l: 'Refunded', dot: '#1D4ED8', bg: '#E0EEFF', fg: '#1D4ED8' }
  };
  const SVC_BADGE = {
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

  const badge = (map, st) => {
    const t = map[st] || { l: st, dot: '#555', bg: '#F2F2F2', fg: '#444' };
    return `<span class="inline-flex items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold" style="background:${t.bg};color:${t.fg}"><span class="h-1.5 w-1.5 rounded-full" style="background:${t.dot}"></span>${t.l}</span>`;
  };
  const fmtDate = s => new Date(s + 'T00:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
  const fmtDateTime = s => new Date(s).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });

  function mount(root, ctx, mountCatalogFn) {
    const { api, esc, rs, say } = ctx;
    let tab = 'rooms';
    let catalogHandle = null;
    let bookings = [];
    let bookingFilter = 'All';
    let menu = [];
    let menuCat = 'All';
    let services = { laundryRequests: [], cleaningRequests: [], foodOrders: [] };
    let serviceSubTab = 'laundry';
    let roomTypes = [];

    root.innerHTML = `<div class="mx-auto max-w-7xl px-4 pb-20 pt-8 sm:px-6 lg:px-8">
      <div class="flex flex-wrap items-end justify-between gap-4 border-b border-[#EBEBEB] pb-5">
        <div>
          <span class="inline-flex items-center rounded-full bg-[#222] px-2.5 py-0.5 text-xs font-semibold text-white">Admin Console · Operations</span>
          <h1 class="serif mt-2 text-3xl font-semibold sm:text-4xl">Property &amp; hospitality operations</h1>
          <p class="mt-1 text-[#717171]">Manage rooms &amp; photos, approve bookings, control dining availability, and dispatch guest requests.</p>
        </div>
        <div class="flex flex-wrap gap-2">
          <button id="adm-add-room" class="rounded-xl bg-[#FF385C] px-4 py-2.5 text-sm font-semibold text-white hover:bg-[#E31C5F]">+ Add room</button>
          <button id="adm-refresh" class="rounded-xl border border-[#DDD] px-4 py-2.5 text-sm font-semibold hover:bg-[#F7F7F7]">Refresh</button>
        </div>
      </div>

      <div id="adm-tabs" class="mt-6 flex flex-wrap gap-2" role="tablist"></div>
      <div id="adm-body" class="mt-6"></div>
    </div>`;

    $('#adm-add-room', root).onclick = () => openRoomModal(null);
    $('#adm-refresh', root).onclick = () => {
      if (tab === 'rooms' && catalogHandle) catalogHandle.reload();
      else loadTabData(true);
    };

    async function ensureRoomTypes() {
      if (roomTypes.length) return roomTypes;
      const meta = await api('GET', '/rooms/filters');
      roomTypes = meta.types || [];
      return roomTypes;
    }

    function paintTabs() {
      const pendingBk = bookings.filter(b => b.status === 'Pending').length;
      const openSvc = services.laundryRequests.filter(x => x.status === 'Pending' || x.status === 'InProgress').length
        + services.cleaningRequests.filter(x => x.status === 'Pending' || x.status === 'InProgress').length
        + services.foodOrders.filter(x => x.status !== 'Delivered' && x.status !== 'Cancelled').length;
      const defs = [
        ['rooms', 'Rooms & Images'],
        ['bookings', `Bookings${pendingBk ? ` (${pendingBk} pending)` : ''}`],
        ['menu', `Food Menu (${menu.length || '…'})`],
        ['services', `Service Queue${openSvc ? ` (${openSvc} open)` : ''}`]
      ];
      $('#adm-tabs', root).innerHTML = `<div class="inline-flex flex-wrap rounded-full bg-[#F2F2F2] p-1 text-sm font-semibold">
        ${defs.map(([k, l]) => `<button role="tab" data-atab="${k}" aria-selected="${tab === k}" class="rounded-full px-4 py-2 transition ${tab === k ? 'bg-white text-[#222] shadow' : 'text-[#717171] hover:text-[#222]'}">${l}</button>`).join('')}
      </div>`;
      $$('[data-atab]', root).forEach(b => b.onclick = () => { tab = b.dataset.atab; paintTabs(); renderTab(); });
    }

    async function preloadCounts() {
      try {
        const [bks, mn, sv] = await Promise.all([
          api('GET', '/admin/bookings'),
          api('GET', '/admin/menu'),
          api('GET', '/admin/services')
        ]);
        bookings = bks; menu = mn; services = sv;
        paintTabs();
      } catch { /* ignore background badge refresh errors */ }
    }

    async function loadTabData(notify = false) {
      const body = $('#adm-body', root);
      try {
        if (tab === 'bookings') bookings = await api('GET', '/admin/bookings');
        else if (tab === 'menu') menu = await api('GET', '/admin/menu');
        else if (tab === 'services') services = await api('GET', '/admin/services');
        paintTabs();
        renderActivePanel(body);
        if (notify) say('Data refreshed.');
      } catch (e) {
        if (e.message !== 'session') body.innerHTML = `<div role="alert" class="rounded-2xl border border-[#F4C7C3] bg-[#FDECEA] p-5 text-[#9B1C1C]">${esc(e.message)}</div>`;
      }
    }

    function renderTab() {
      const body = $('#adm-body', root);
      if (tab === 'rooms') {
        catalogHandle = mountCatalogFn(body, 'admin', { embedded: true, onEditRoom: id => openRoomModal(id) });
        return;
      }
      body.innerHTML = '<div class="shimmer h-56 rounded-2xl border border-[#EBEBEB]"></div>';
      loadTabData(false);
    }

    function renderActivePanel(body) {
      if (tab === 'bookings') paintBookings(body);
      else if (tab === 'menu') paintMenu(body);
      else if (tab === 'services') paintServices(body);
    }

    /* ---------------- Tab 2: Bookings (Approve / Cancel) ---------------- */
    function paintBookings(body) {
      const pend = bookings.filter(b => b.status === 'Pending').length;
      const conf = bookings.filter(b => b.status === 'Confirmed').length;
      const canc = bookings.filter(b => b.status === 'Cancelled').length;
      const rev = bookings.filter(b => b.status === 'Confirmed').reduce((s, b) => s + b.total, 0);
      const list = bookingFilter === 'All' ? bookings : bookings.filter(b => b.status === bookingFilter);

      body.innerHTML = `
        <div class="grid grid-cols-2 gap-3 sm:grid-cols-4">
          <div style="--i:0" class="stagger-item rounded-2xl border border-[#DDDDDD] bg-white p-4 shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]"><p class="text-xs text-[#717171]">Pending approval</p><p class="serif mt-1 text-2xl font-semibold tabular-nums text-[#92400E]">${pend}</p></div>
          <div style="--i:1" class="stagger-item rounded-2xl border border-[#DDDDDD] bg-white p-4 shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]"><p class="text-xs text-[#717171]">Confirmed</p><p class="serif mt-1 text-2xl font-semibold tabular-nums text-[#166534]">${conf}</p></div>
          <div style="--i:2" class="stagger-item rounded-2xl border border-[#DDDDDD] bg-white p-4 shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]"><p class="text-xs text-[#717171]">Cancelled</p><p class="serif mt-1 text-2xl font-semibold tabular-nums text-[#9B1C1C]">${canc}</p></div>
          <div style="--i:3" class="stagger-item rounded-2xl border border-[#DDDDDD] bg-white p-4 shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]"><p class="text-xs text-[#717171]">Confirmed revenue</p><p class="serif mt-1 text-2xl font-semibold tabular-nums">${rs(rev)}</p></div>
        </div>
        <div class="mt-5 flex flex-wrap gap-2">
          ${['All', 'Pending', 'Confirmed', 'Cancelled'].map(s =>
            `<button data-bkf="${s}" class="rounded-full border px-4 py-1.5 text-sm font-medium ${bookingFilter === s ? 'border-[#222] bg-[#222] text-white' : 'border-[#DDD] bg-white hover:border-[#222]'}">${s}</button>`).join('')}
        </div>
        <div class="mt-4 overflow-x-auto rounded-2xl border border-[#DDDDDD] bg-white shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]">
          <table class="w-full text-left text-sm">
            <thead><tr class="border-b border-[#EEE] bg-[#F4EFE6] text-xs uppercase text-[#595959]">
              <th class="px-4 py-3">Ref</th><th class="px-4 py-3">Guest</th><th class="px-4 py-3">Room</th><th class="px-4 py-3">Stay</th><th class="px-4 py-3">Total &amp; Payment</th><th class="px-4 py-3">Booking Status</th><th class="px-4 py-3 text-right">Actions</th>
            </tr></thead>
            <tbody class="divide-y divide-[#F0F0F0]">
              ${list.length ? list.map((b, idx) => `<tr style="--i:${idx}" class="stagger-item transition-colors hover:bg-[#FAF7F2]/60">
                <td class="tabular-nums px-4 py-3 font-semibold whitespace-nowrap">${esc(b.reference)}</td>
                <td class="px-4 py-3"><span class="font-medium">${esc(b.guestName)}</span><span class="block text-xs text-[#717171]">${esc(b.guestEmail)}</span></td>
                <td class="px-4 py-3"><span class="font-medium">${esc(b.roomName)}</span><span class="block text-xs text-[#717171]">${esc(b.location)}</span></td>
                <td class="px-4 py-3 whitespace-nowrap"><span>${fmtDate(b.checkIn)} – ${fmtDate(b.checkOut)}</span><span class="block text-xs text-[#717171]">${b.nights} nights · ${b.guests} guests</span></td>
                <td class="px-4 py-3 whitespace-nowrap"><span class="font-semibold">${rs(b.total)}</span><div class="mt-1">${badge(PAY_BADGE, b.payment.status)} <span class="text-xs text-[#717171]">${esc(b.payment.method)}</span></div></td>
                <td class="px-4 py-3 whitespace-nowrap">${badge(BK_BADGE, b.status)}</td>
                <td class="px-4 py-3 text-right whitespace-nowrap">
                  <div class="inline-flex gap-2">
                    <button data-bk-view="${b.id}" class="rounded-lg border border-[#DDD] bg-white px-3 py-1.5 text-xs font-semibold text-[#222] hover:bg-[#F7F7F7]">Details</button>
                    ${b.status === 'Pending' ? `<button data-bk-approve="${b.id}" class="rounded-lg bg-[#15803D] px-3 py-1.5 text-xs font-semibold text-white hover:bg-[#166534]">Approve</button>` : ''}
                    ${b.status !== 'Cancelled' ? `<button data-bk-cancel="${b.id}" class="rounded-lg border border-[#DDD] px-3 py-1.5 text-xs font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel</button>` : '<span class="text-xs text-[#999]">Closed</span>'}
                  </div>
                </td>
              </tr>`).join('') : '<tr><td colspan="7" class="px-4 py-8 text-center text-[#717171]">No bookings match this filter.</td></tr>'}
            </tbody>
          </table>
        </div>`;

      $$('[data-bkf]', body).forEach(b => b.onclick = () => { bookingFilter = b.dataset.bkf; paintBookings(body); });
      $$('[data-bk-view]', body).forEach(b => b.onclick = () => {
        const bk = bookings.find(x => String(x.id) === b.dataset.bkView);
        if (bk) openBookingDetailModal(bk, body);
      });
      $$('[data-bk-approve]', body).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try {
          const updated = await api('POST', `/admin/bookings/${b.dataset.bkApprove}/approve`);
          say(`${updated.reference} approved and confirmed.`);
          await loadTabData(false);
        } catch (e) { say(e.message); b.disabled = false; }
      });
      $$('[data-bk-cancel]', body).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try {
          const updated = await api('POST', `/admin/bookings/${b.dataset.bkCancel}/cancel`);
          say(`${updated.reference} cancelled${updated.payment.status === 'Refunded' ? ' and payment refunded' : ''}.`);
          await loadTabData(false);
        } catch (e) { say(e.message); b.disabled = false; }
      });
    }

    /* ---------------- Tab 3: Food Menu Availability ---------------- */
    function paintMenu(body) {
      const cats = ['All', ...new Set(menu.map(m => m.category))];
      const list = menuCat === 'All' ? menu : menu.filter(m => m.category === menuCat);
      const availCount = menu.filter(m => m.isAvailable).length;

      body.innerHTML = `
        <div class="flex flex-wrap items-center justify-between gap-3">
          <div class="flex flex-wrap gap-2">
            ${cats.map(c => `<button data-mcat="${esc(c)}" class="rounded-full border px-3.5 py-1.5 text-xs font-semibold ${menuCat === c ? 'border-[#222] bg-[#222] text-white' : 'border-[#DDD] hover:border-[#222]'}">${esc(c)}</button>`).join('')}
          </div>
          <div class="flex items-center gap-3">
            <span class="text-sm text-[#717171]">${availCount} of ${menu.length} items available</span>
            <button id="adm-add-menu" class="rounded-xl bg-[#222] px-4 py-2 text-sm font-semibold text-white hover:bg-black">+ Add menu item</button>
          </div>
        </div>
        <div class="mt-4 overflow-x-auto rounded-2xl border border-[#DDDDDD] bg-white shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]">
          <table class="w-full text-left text-sm">
            <thead><tr class="border-b border-[#EEE] bg-[#F4EFE6] text-xs uppercase text-[#595959]">
              <th class="px-4 py-3">Dish</th><th class="px-4 py-3">Category</th><th class="px-4 py-3">Price</th><th class="px-4 py-3">Availability</th><th class="px-4 py-3 text-right">Toggle</th>
            </tr></thead>
            <tbody class="divide-y divide-[#F0F0F0]">
              ${list.map((m, idx) => `<tr style="--i:${idx}" class="stagger-item transition-colors hover:bg-[#FAF7F2]/60">
                <td class="px-4 py-3"><span class="font-semibold">${esc(m.itemName)}</span><span class="block text-xs text-[#717171]">${esc(m.description)}</span></td>
                <td class="px-4 py-3 whitespace-nowrap"><span class="rounded-full bg-[#F4EFE6] px-2.5 py-1 text-xs font-medium">${esc(m.category)}</span></td>
                <td class="px-4 py-3 font-semibold tabular-nums whitespace-nowrap">${rs(m.price)}</td>
                <td class="px-4 py-3 whitespace-nowrap">${m.isAvailable
                  ? '<span class="inline-flex items-center gap-1.5 rounded-full bg-[#E8F7EE] px-2.5 py-1 text-xs font-semibold text-[#166534]"><span class="h-1.5 w-1.5 rounded-full bg-[#15803D]"></span>Available</span>'
                  : '<span class="inline-flex items-center gap-1.5 rounded-full bg-[#FDECEA] px-2.5 py-1 text-xs font-semibold text-[#9B1C1C]"><span class="h-1.5 w-1.5 rounded-full bg-[#9B1C1C]"></span>Unavailable</span>'}</td>
                <td class="px-4 py-3 text-right whitespace-nowrap">
                  <button data-mtoggle="${m.id}" role="switch" aria-checked="${m.isAvailable}" class="inline-flex items-center gap-2 rounded-full border px-3 py-1.5 text-xs font-semibold transition ${m.isAvailable ? 'border-[#15803D]/30 bg-[#E8F7EE] text-[#166534] hover:bg-[#DCF2E4]' : 'border-[#DDD] bg-[#F7F7F7] text-[#444] hover:bg-[#EEE]'}">
                    <span class="h-2.5 w-2.5 rounded-full ${m.isAvailable ? 'bg-[#15803D]' : 'bg-[#999]'}"></span>
                    ${m.isAvailable ? 'Mark Unavailable' : 'Mark Available'}
                  </button>
                </td>
              </tr>`).join('')}
            </tbody>
          </table>
        </div>`;

      $$('[data-mcat]', body).forEach(b => b.onclick = () => { menuCat = b.dataset.mcat; paintMenu(body); });
      $('#adm-add-menu', body).onclick = openMenuModal;
      $$('[data-mtoggle]', body).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try {
          const updated = await api('PUT', `/admin/menu/${b.dataset.mtoggle}/availability`);
          say(`${updated.itemName} is now ${updated.availabilityStatus}.`);
          await loadTabData(false);
        } catch (e) { say(e.message); b.disabled = false; }
      });
    }

    /* ---------------- Tab 4: Service Queue (Laundry, Cleaning, FoodOrders) ---------------- */
    function paintServices(body) {
      const subTabs = [
        ['laundry', `Laundry (${services.laundryRequests.length})`],
        ['cleaning', `Cleaning (${services.cleaningRequests.length})`],
        ['food', `Food Orders (${services.foodOrders.length})`]
      ];
      body.innerHTML = `
        <div class="flex flex-wrap gap-2">
          ${subTabs.map(([k, l]) => `<button data-ssub="${k}" class="rounded-full border px-4 py-1.5 text-sm font-semibold ${serviceSubTab === k ? 'border-[#222] bg-[#222] text-white' : 'border-[#DDD] hover:border-[#222]'}">${l}</button>`).join('')}
        </div>
        <div id="adm-svc-content" class="mt-4"></div>`;

      $$('[data-ssub]', body).forEach(b => b.onclick = () => { serviceSubTab = b.dataset.ssub; paintServices(body); });
      const slot = $('#adm-svc-content', body);
      if (serviceSubTab === 'laundry') paintAdminLaundry(slot);
      else if (serviceSubTab === 'cleaning') paintAdminCleaning(slot);
      else paintAdminFood(slot);
    }

    function paintAdminLaundry(slot) {
      const list = services.laundryRequests;
      slot.innerHTML = `<div class="overflow-x-auto rounded-2xl border border-[#DDDDDD] bg-white shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]">
        <table class="w-full text-left text-sm">
          <thead><tr class="border-b border-[#EEE] bg-[#F4EFE6] text-xs uppercase text-[#595959]">
            <th class="px-4 py-3">Ref</th><th class="px-4 py-3">Guest &amp; Room</th><th class="px-4 py-3">Pickup Date</th><th class="px-4 py-3">Details</th><th class="px-4 py-3">Status</th><th class="px-4 py-3 text-right">Advance / Cancel</th>
          </tr></thead>
          <tbody class="divide-y divide-[#F0F0F0]">
            ${list.length ? list.map((r, idx) => `<tr style="--i:${idx}" class="stagger-item transition-colors hover:bg-[#FAF7F2]/60">
              <td class="tabular-nums px-4 py-3 font-semibold whitespace-nowrap">${esc(r.reference)}</td>
              <td class="px-4 py-3"><span class="font-medium">${esc(r.guestName)}</span><span class="block text-xs text-[#717171]">${esc(r.roomName)} · <span class="tabular-nums">${esc(r.bookingRef)}</span></span></td>
              <td class="px-4 py-3 whitespace-nowrap">${fmtDate(r.requestDate)}</td>
              <td class="px-4 py-3 max-w-xs text-[#444]">${esc(r.details)}</td>
              <td class="px-4 py-3 whitespace-nowrap">${badge(SVC_BADGE, r.status)}</td>
              <td class="px-4 py-3 text-right whitespace-nowrap"><div class="inline-flex gap-2">
                ${r.nextStatus ? `<button data-adv-lr="${r.id}" class="rounded-lg bg-[#222] px-3 py-1.5 text-xs font-semibold text-white hover:bg-black">Advance → ${r.nextStatus === 'InProgress' ? 'In Progress' : r.nextStatus}</button>` : ''}
                ${r.status !== 'Completed' && r.status !== 'Cancelled' ? `<button data-can-lr="${r.id}" class="rounded-lg border border-[#DDD] px-2.5 py-1.5 text-xs font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel</button>` : '<span class="text-xs text-[#999]">Final</span>'}
              </div></td>
            </tr>`).join('') : '<tr><td colspan="6" class="px-4 py-8 text-center text-[#717171]">No laundry requests found.</td></tr>'}
          </tbody>
        </table></div>`;

      $$('[data-adv-lr]', slot).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { const u = await api('PUT', `/admin/laundry/${b.dataset.advLr}/status`, { advance: true }); say(`${u.reference} moved to ${u.status}.`); await loadTabData(false); }
        catch (e) { say(e.message); b.disabled = false; }
      });
      $$('[data-can-lr]', slot).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { const u = await api('PUT', `/admin/laundry/${b.dataset.canLr}/status`, { status: 'Cancelled' }); say(`${u.reference} cancelled.`); await loadTabData(false); }
        catch (e) { say(e.message); b.disabled = false; }
      });
    }

    function paintAdminCleaning(slot) {
      const list = services.cleaningRequests;
      slot.innerHTML = `<div class="overflow-x-auto rounded-2xl border border-[#DDDDDD] bg-white shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]">
        <table class="w-full text-left text-sm">
          <thead><tr class="border-b border-[#EEE] bg-[#F4EFE6] text-xs uppercase text-[#595959]">
            <th class="px-4 py-3">Ref</th><th class="px-4 py-3">Guest &amp; Room</th><th class="px-4 py-3">Preferred Time</th><th class="px-4 py-3">Notes</th><th class="px-4 py-3">Status</th><th class="px-4 py-3 text-right">Advance / Cancel</th>
          </tr></thead>
          <tbody class="divide-y divide-[#F0F0F0]">
            ${list.length ? list.map((r, idx) => `<tr style="--i:${idx}" class="stagger-item transition-colors hover:bg-[#FAF7F2]/60">
              <td class="tabular-nums px-4 py-3 font-semibold whitespace-nowrap">${esc(r.reference)}</td>
              <td class="px-4 py-3"><span class="font-medium">${esc(r.guestName)}</span><span class="block text-xs text-[#717171]">${esc(r.roomName)} · <span class="tabular-nums">${esc(r.bookingRef)}</span></span></td>
              <td class="px-4 py-3 whitespace-nowrap">${fmtDateTime(r.preferredDateTime)}</td>
              <td class="px-4 py-3 max-w-xs text-[#444]">${esc(r.notes || 'Standard room refresh')}</td>
              <td class="px-4 py-3 whitespace-nowrap">${badge(SVC_BADGE, r.status)}</td>
              <td class="px-4 py-3 text-right whitespace-nowrap"><div class="inline-flex gap-2">
                ${r.nextStatus ? `<button data-adv-cl="${r.id}" class="rounded-lg bg-[#222] px-3 py-1.5 text-xs font-semibold text-white hover:bg-black">Advance → ${r.nextStatus === 'InProgress' ? 'In Progress' : r.nextStatus}</button>` : ''}
                ${r.status !== 'Completed' && r.status !== 'Cancelled' ? `<button data-can-cl="${r.id}" class="rounded-lg border border-[#DDD] px-2.5 py-1.5 text-xs font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel</button>` : '<span class="text-xs text-[#999]">Final</span>'}
              </div></td>
            </tr>`).join('') : '<tr><td colspan="6" class="px-4 py-8 text-center text-[#717171]">No cleaning requests found.</td></tr>'}
          </tbody>
        </table></div>`;

      $$('[data-adv-cl]', slot).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { const u = await api('PUT', `/admin/cleaning/${b.dataset.advCl}/status`, { advance: true }); say(`${u.reference} moved to ${u.status}.`); await loadTabData(false); }
        catch (e) { say(e.message); b.disabled = false; }
      });
      $$('[data-can-cl]', slot).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { const u = await api('PUT', `/admin/cleaning/${b.dataset.canCl}/status`, { status: 'Cancelled' }); say(`${u.reference} cancelled.`); await loadTabData(false); }
        catch (e) { say(e.message); b.disabled = false; }
      });
    }

    function paintAdminFood(slot) {
      const list = services.foodOrders;
      slot.innerHTML = `<div class="overflow-x-auto rounded-2xl border border-[#DDDDDD] bg-white shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)]">
        <table class="w-full text-left text-sm">
          <thead><tr class="border-b border-[#EEE] bg-[#F4EFE6] text-xs uppercase text-[#595959]">
            <th class="px-4 py-3">Order</th><th class="px-4 py-3">Guest &amp; Delivery Room</th><th class="px-4 py-3">Items</th><th class="px-4 py-3">Total</th><th class="px-4 py-3">Status</th><th class="px-4 py-3 text-right">Advance / Cancel</th>
          </tr></thead>
          <tbody class="divide-y divide-[#F0F0F0]">
            ${list.length ? list.map((o, idx) => `<tr style="--i:${idx}" class="stagger-item transition-colors hover:bg-[#FAF7F2]/60">
              <td class="px-4 py-3 whitespace-nowrap"><span class="tabular-nums font-semibold">${esc(o.reference)}</span><span class="block text-xs text-[#717171]">${fmtDateTime(o.orderDateTimeUtc)}</span></td>
              <td class="px-4 py-3"><span class="font-medium">${esc(o.guestName)}</span><span class="block text-xs text-[#717171]">${esc(o.deliveryRoom)} (<span class="tabular-nums">${esc(o.bookingRef)}</span>)</span>${o.notes ? `<span class="block text-xs italic text-[#555]">“${esc(o.notes)}”</span>` : ''}</td>
              <td class="px-4 py-3 text-xs">${o.items.map(i => `<div><b>${i.quantity}×</b> ${esc(i.itemName)} <span class="text-[#717171] tabular-nums">(${rs(i.subtotal)})</span></div>`).join('')}</td>
              <td class="px-4 py-3 font-semibold tabular-nums whitespace-nowrap">${rs(o.totalAmount)}</td>
              <td class="px-4 py-3 whitespace-nowrap">${badge(FOOD_BADGE, o.status)}</td>
              <td class="px-4 py-3 text-right whitespace-nowrap"><div class="inline-flex gap-2">
                ${o.nextStatus ? `<button data-adv-fd="${o.id}" class="rounded-lg bg-[#222] px-3 py-1.5 text-xs font-semibold text-white hover:bg-black">Advance → ${esc(o.nextStatus)}</button>` : ''}
                ${o.status !== 'Delivered' && o.status !== 'Cancelled' ? `<button data-can-fd="${o.id}" class="rounded-lg border border-[#DDD] px-2.5 py-1.5 text-xs font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel</button>` : '<span class="text-xs text-[#999]">Final</span>'}
              </div></td>
            </tr>`).join('') : '<tr><td colspan="6" class="px-4 py-8 text-center text-[#717171]">No food orders found.</td></tr>'}
          </tbody>
        </table></div>`;

      $$('[data-adv-fd]', slot).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { const u = await api('PUT', `/admin/food-orders/${b.dataset.advFd}/status`, { advance: true }); say(`${u.reference} moved to ${u.status}.`); await loadTabData(false); }
        catch (e) { say(e.message); b.disabled = false; }
      });
      $$('[data-can-fd]', slot).forEach(b => b.onclick = async () => {
        b.disabled = true;
        try { const u = await api('PUT', `/admin/food-orders/${b.dataset.canFd}/status`, { status: 'Cancelled' }); say(`${u.reference} cancelled.`); await loadTabData(false); }
        catch (e) { say(e.message); b.disabled = false; }
      });
    }

    /* ---------------- Modal: Full Booking & Property Details (Admin Review) ---------------- */
    async function openBookingDetailModal(b, body) {
      let room = null;
      try { room = await api('GET', `/rooms/${b.roomId}`); } catch { /* render available booking details */ }
      const dlg = document.createElement('div');
      dlg.className = 'sol-backdrop fixed inset-0 z-[80] flex items-center justify-center bg-black/50 p-4 backdrop-blur-[2px]';
      const imgs = room?.images || [];
      const amenities = room?.amenities || [];
      dlg.innerHTML = `<div role="dialog" aria-modal="true" class="sol-modal max-h-[90vh] w-full max-w-2xl overflow-y-auto rounded-2xl bg-white p-6 shadow-2xl">
        <div class="flex items-start justify-between gap-3 border-b border-[#EEE] pb-3">
          <div>
            <div class="flex items-center gap-2"><span class="tabular-nums text-xs font-semibold text-[#717171]">${esc(b.reference)}</span>${badge(BK_BADGE, b.status)}${badge(PAY_BADGE, b.payment.status)}</div>
            <h2 class="serif mt-1 text-2xl font-semibold">${esc(room?.name || b.roomName)}</h2>
            <p class="text-sm text-[#717171]">${esc(room ? `${room.city} · ${room.area}` : b.location)}${room?.typeName ? ` · ${esc(room.typeName)}` : ''}</p>
          </div>
          <button id="bd-x" class="rounded-lg p-1.5 text-[#717171] hover:bg-[#F2F2F2]" aria-label="Close">✕</button>
        </div>

        ${imgs.length ? `<div class="mt-4 grid grid-cols-2 gap-2 sm:grid-cols-3">
          ${imgs.slice(0, 6).map(im => `<figure class="overflow-hidden rounded-xl border border-[#EBEBEB] bg-[#F4EFE6]">
            <img src="${esc(im.url)}" alt="${esc(im.caption || 'Room photo')}" class="h-28 w-full object-cover">
            <figcaption class="truncate px-2 py-1 text-[11px] text-[#555]">${esc(im.caption || (im.isPrimary ? 'Cover photo' : 'Photo'))}</figcaption>
          </figure>`).join('')}
        </div>` : ''}

        <div class="mt-4 grid gap-3 rounded-xl bg-[#FAF7F2] p-4 text-sm sm:grid-cols-2">
          <div><span class="text-xs font-semibold uppercase text-[#717171]">Guest</span><p class="font-medium">${esc(b.guestName)}</p><p class="text-xs text-[#717171]">${esc(b.guestEmail)}</p></div>
          <div><span class="text-xs font-semibold uppercase text-[#717171]">Stay Dates</span><p class="font-medium">${fmtDate(b.checkIn)} – ${fmtDate(b.checkOut)}</p><p class="text-xs text-[#717171]">${b.nights} nights · ${b.guests} guest${b.guests === 1 ? '' : 's'}${room?.maxGuests ? ` (max ${room.maxGuests})` : ''}</p></div>
          <div><span class="text-xs font-semibold uppercase text-[#717171]">Pricing</span><p class="font-semibold">${rs(b.total)} total</p><p class="text-xs text-[#717171]">${room?.price ? `${rs(room.price)} / night · ` : ''}Method: ${esc(b.payment.method)}</p></div>
          <div><span class="text-xs font-semibold uppercase text-[#717171]">Room Status</span><p class="font-medium">${esc(room?.status || '—')}</p></div>
        </div>

        ${room?.description ? `<div class="mt-4"><h3 class="text-xs font-semibold uppercase text-[#717171]">Description</h3><p class="mt-1 text-sm leading-relaxed text-[#333]">${esc(room.description)}</p></div>` : ''}
        ${amenities.length ? `<div class="mt-4"><h3 class="text-xs font-semibold uppercase text-[#717171]">Amenities</h3><div class="mt-2 flex flex-wrap gap-1.5">${amenities.map(a => `<span class="rounded-full bg-[#F4EFE6] px-2.5 py-1 text-xs font-medium text-[#333]">${esc(a)}</span>`).join('')}</div></div>` : ''}

        <div class="mt-6 flex flex-wrap justify-end gap-2 border-t border-[#EEE] pt-4">
          <button type="button" id="bd-close" class="rounded-xl border border-[#DDD] px-4 py-2 text-sm font-semibold hover:bg-[#F7F7F7]">Close</button>
          ${b.status !== 'Cancelled' ? `<button type="button" id="bd-cancel" class="rounded-xl border border-[#DDD] px-4 py-2 text-sm font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel Booking</button>` : ''}
          ${b.status === 'Pending' ? `<button type="button" id="bd-approve" class="rounded-xl bg-[#15803D] px-5 py-2 text-sm font-semibold text-white hover:bg-[#166534]">Approve Booking</button>` : ''}
        </div>
      </div>`;
      document.body.appendChild(dlg);
      const close = () => dlg.remove();
      $('#bd-x', dlg).onclick = close;
      $('#bd-close', dlg).onclick = close;
      dlg.onclick = e => { if (e.target === dlg) close(); };
      const ap = $('#bd-approve', dlg);
      if (ap) ap.onclick = async () => {
        ap.disabled = true;
        try { const u = await api('POST', `/admin/bookings/${b.id}/approve`); say(`${u.reference} approved and confirmed.`); close(); await loadTabData(false); }
        catch (e) { say(e.message); ap.disabled = false; }
      };
      const cn = $('#bd-cancel', dlg);
      if (cn) cn.onclick = async () => {
        cn.disabled = true;
        try { const u = await api('POST', `/admin/bookings/${b.id}/cancel`); say(`${u.reference} cancelled${u.payment.status === 'Refunded' ? ' and payment refunded' : ''}.`); close(); await loadTabData(false); }
        catch (e) { say(e.message); cn.disabled = false; }
      };
    }

    /* ---------------- Modal: Add / Edit Room & Room Images ---------------- */
    async function openRoomModal(roomId) {
      const types = await ensureRoomTypes();
      let room = null;
      if (roomId) {
        try { room = await api('GET', `/rooms/${roomId}`); }
        catch (e) { say(e.message); return; }
      }

      const dlg = document.createElement('div');
      dlg.className = 'sol-backdrop fixed inset-0 z-[80] flex items-center justify-center bg-black/50 p-4 backdrop-blur-[2px]';
      dlg.innerHTML = `<div role="dialog" aria-modal="true" class="sol-modal max-h-[90vh] w-full max-w-2xl overflow-y-auto rounded-2xl bg-white p-6 shadow-2xl">
        <div class="flex items-center justify-between border-b border-[#EEE] pb-3">
          <h2 class="serif text-2xl font-semibold">${room ? `Edit ${esc(room.name)}` : 'Add new room'}</h2>
          <button id="rm-x" class="rounded-lg p-1.5 text-[#717171] hover:bg-[#F2F2F2]" aria-label="Close">✕</button>
        </div>
        <form id="rm-form" class="mt-4 space-y-4">
          <div class="grid gap-3 sm:grid-cols-2">
            <label class="block text-sm font-medium">Room name<input id="rm-name" value="${esc(room?.name || '')}" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></label>
            <label class="block text-sm font-medium">Room type
              <select id="rm-type" class="mt-1 w-full rounded-xl border border-[#DDD] bg-white px-3 py-2 text-sm">
                ${types.map(t => `<option value="${t.id}" ${room?.typeId === t.id ? 'selected' : ''}>${esc(t.name)}</option>`).join('')}
              </select></label>
            <label class="block text-sm font-medium">City<input id="rm-city" value="${esc(room?.city || '')}" placeholder="Lahore" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></label>
            <label class="block text-sm font-medium">Area<input id="rm-area" value="${esc(room?.area || '')}" placeholder="Gulberg III" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></label>
            <label class="block text-sm font-medium">Price per night (PKR)<input id="rm-price" type="number" min="1" step="100" value="${room?.price || 12000}" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></label>
            <div class="grid grid-cols-2 gap-2">
              <label class="block text-sm font-medium">Max guests<input id="rm-guests" type="number" min="1" max="12" value="${room?.maxGuests || 2}" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></label>
              <label class="block text-sm font-medium">Status
                <select id="rm-status" class="mt-1 w-full rounded-xl border border-[#DDD] bg-white px-3 py-2 text-sm">
                  ${['Available', 'Booked', 'Maintenance'].map(s => `<option value="${s}" ${(room?.status || 'Available') === s ? 'selected' : ''}>${s}</option>`).join('')}
                </select></label>
            </div>
          </div>
          <label class="block text-sm font-medium">Amenities <span class="font-normal text-[#717171]">(comma-separated)</span>
            <input id="rm-am" value="${esc((room?.amenities || ['Wi-Fi', 'Air conditioning', 'Backup power']).join(', '))}" class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></label>
          <label class="block text-sm font-medium">Description<textarea id="rm-desc" rows="3" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm">${esc(room?.description || '')}</textarea></label>
          ${!room ? `<div class="grid gap-2 rounded-xl bg-[#F7F7F7] p-3 sm:grid-cols-2">
            <label class="block text-xs font-medium">Initial cover photo URL / path<input id="rm-init-img" value="https://images.unsplash.com/photo-1611892440504-42a792e24d32?auto=format&fit=crop&w=1600&q=80" class="mt-1 w-full rounded-lg border border-[#DDD] bg-white px-2.5 py-1.5 text-sm"></label>
            <label class="block text-xs font-medium">Photo caption<input id="rm-init-cap" value="Bedroom" class="mt-1 w-full rounded-lg border border-[#DDD] bg-white px-2.5 py-1.5 text-sm"></label>
          </div>` : ''}
          <p id="rm-err" role="alert" class="hidden text-sm text-[#9B1C1C]"></p>
          <div class="flex justify-end gap-2">
            <button type="button" id="rm-cancel" class="rounded-xl border border-[#DDD] px-4 py-2 text-sm font-semibold hover:bg-[#F7F7F7]">Close</button>
            <button id="rm-save" class="rounded-xl bg-[#FF385C] px-5 py-2 text-sm font-semibold text-white hover:bg-[#E31C5F]">${room ? 'Save room details' : 'Create room'}</button>
          </div>
        </form>
        <div id="rm-images-box" class="mt-6 border-t border-[#EEE] pt-5 ${room ? '' : 'hidden'}"></div>
      </div>`;

      document.body.appendChild(dlg);
      const close = () => { dlg.remove(); };
      $('#rm-x', dlg).onclick = close;
      $('#rm-cancel', dlg).onclick = close;
      dlg.onclick = e => { if (e.target === dlg) close(); };

      function paintImagesSection() {
        if (!room) return;
        const box = $('#rm-images-box', dlg);
        box.classList.remove('hidden');
        box.innerHTML = `
          <h3 class="font-semibold">Room images (${room.images.length})</h3>
          <div class="mt-3 grid gap-3 sm:grid-cols-2">
            ${room.images.map(im => `<div class="flex items-center gap-3 rounded-xl border border-[#EBEBEB] p-2.5">
              <img src="${esc(im.url)}" alt="" class="h-14 w-20 shrink-0 rounded-lg object-cover bg-[#F2F2F2]">
              <div class="min-w-0 flex-1">
                <p class="truncate text-xs font-semibold">${esc(im.caption || 'Room photo')}</p>
                <p class="truncate text-[11px] text-[#717171]">${esc(im.url)}</p>
                <div class="mt-1.5 flex flex-wrap gap-1.5">
                  ${im.isPrimary ? '<span class="rounded-full bg-[#E8F7EE] px-2 py-0.5 text-[11px] font-semibold text-[#166534]">Cover</span>'
                    : `<button type="button" data-img-prim="${im.id}" class="rounded-lg border border-[#DDD] px-2 py-0.5 text-[11px] font-semibold hover:bg-[#F7F7F7]">Set cover</button>`}
                  <button type="button" data-img-del="${im.id}" class="rounded-lg border border-[#DDD] px-2 py-0.5 text-[11px] font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Delete</button>
                </div>
              </div>
            </div>`).join('')}
          </div>
          <div class="mt-4 grid gap-2 rounded-xl bg-[#F7F7F7] p-3 sm:grid-cols-[1.4fr_1fr_auto]">
            <input id="img-url" placeholder="https://images.unsplash.com/..." class="rounded-lg border border-[#DDD] bg-white px-2.5 py-1.5 text-sm">
            <input id="img-cap" placeholder="Caption (e.g., Balcony)" class="rounded-lg border border-[#DDD] bg-white px-2.5 py-1.5 text-sm">
            <button type="button" id="img-add" class="rounded-lg bg-[#222] px-3.5 py-1.5 text-xs font-semibold text-white hover:bg-black">Add photo</button>
          </div>`;

        $$('[data-img-prim]', box).forEach(b => b.onclick = async () => {
          b.disabled = true;
          try { room = await api('PUT', `/admin/rooms/${room.id}/images/${b.dataset.imgPrim}/primary`); paintImagesSection(); if (catalogHandle) catalogHandle.reload(); say('Cover photo updated.'); }
          catch (e) { say(e.message); b.disabled = false; }
        });
        $$('[data-img-del]', box).forEach(b => b.onclick = async () => {
          b.disabled = true;
          try { room = await api('DELETE', `/admin/rooms/${room.id}/images/${b.dataset.imgDel}`); paintImagesSection(); if (catalogHandle) catalogHandle.reload(); say('Photo removed.'); }
          catch (e) { say(e.message); b.disabled = false; }
        });
        $('#img-add', box).onclick = async () => {
          const url = $('#img-url', box).value.trim(), caption = $('#img-cap', box).value.trim() || null;
          if (!url) return say('Enter an image URL or /img/ path.');
          try { room = await api('POST', `/admin/rooms/${room.id}/images`, { url, caption, isPrimary: room.images.length === 0 }); paintImagesSection(); if (catalogHandle) catalogHandle.reload(); say('Photo added.'); }
          catch (e) { say(e.message); }
        };
      }
      if (room) paintImagesSection();

      $('#rm-form', dlg).onsubmit = async e => {
        e.preventDefault();
        const errEl = $('#rm-err', dlg); errEl.classList.add('hidden');
        const payload = {
          name: $('#rm-name', dlg).value.trim(),
          typeId: +$('#rm-type', dlg).value,
          city: $('#rm-city', dlg).value.trim(),
          area: $('#rm-area', dlg).value.trim(),
          price: +$('#rm-price', dlg).value,
          maxGuests: +$('#rm-guests', dlg).value,
          status: $('#rm-status', dlg).value,
          amenities: $('#rm-am', dlg).value.split(',').map(x => x.trim()).filter(Boolean),
          description: $('#rm-desc', dlg).value.trim()
        };
        if (!room) {
          const initUrl = $('#rm-init-img', dlg).value.trim();
          const initCap = $('#rm-init-cap', dlg).value.trim() || null;
          payload.images = initUrl ? [{ url: initUrl, caption: initCap, isPrimary: true }] : [];
        }
        try {
          if (room) {
            room = await api('PUT', `/admin/rooms/${room.id}`, payload);
            say(`${room.name} updated.`);
          } else {
            room = await api('POST', '/admin/rooms', payload);
            say(`${room.name} created. You can add more photos below.`);
            paintImagesSection();
          }
          if (catalogHandle) catalogHandle.reload();
        } catch (x) { errEl.textContent = x.message; errEl.classList.remove('hidden'); }
      };
    }

    /* ---------------- Modal: Add MenuItem ---------------- */
    function openMenuModal() {
      const dlg = document.createElement('div');
      dlg.className = 'sol-backdrop fixed inset-0 z-[80] flex items-center justify-center bg-black/50 p-4 backdrop-blur-[2px]';
      dlg.innerHTML = `<div role="dialog" aria-modal="true" class="sol-modal w-full max-w-md rounded-2xl bg-white p-6 shadow-2xl">
        <h2 class="serif text-2xl font-semibold">Add menu item</h2>
        <form id="mn-form" class="mt-4 space-y-3">
          <label class="block text-sm font-medium">Item name<input id="mn-name" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></label>
          <div class="grid grid-cols-2 gap-3">
            <label class="block text-sm font-medium">Category
              <select id="mn-cat" class="mt-1 w-full rounded-xl border border-[#DDD] bg-white px-3 py-2 text-sm">
                <option>Breakfast</option><option>Mains</option><option>Snacks</option><option>Beverages</option><option>Desserts</option>
              </select></label>
            <label class="block text-sm font-medium">Price (PKR)<input id="mn-price" type="number" min="1" step="10" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></label>
          </div>
          <label class="block text-sm font-medium">Description<textarea id="mn-desc" rows="2" required class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2 text-sm"></textarea></label>
          <p id="mn-err" role="alert" class="hidden text-sm text-[#9B1C1C]"></p>
          <div class="mt-4 flex justify-end gap-2">
            <button type="button" id="mn-no" class="rounded-xl border border-[#DDD] px-4 py-2 text-sm font-semibold">Cancel</button>
            <button class="rounded-xl bg-[#FF385C] px-4 py-2 text-sm font-semibold text-white hover:bg-[#E31C5F]">Add item</button>
          </div>
        </form>
      </div>`;
      document.body.appendChild(dlg);
      $('#mn-no', dlg).onclick = () => dlg.remove();
      dlg.onclick = e => { if (e.target === dlg) dlg.remove(); };
      $('#mn-form', dlg).onsubmit = async e => {
        e.preventDefault();
        const errEl = $('#mn-err', dlg); errEl.classList.add('hidden');
        try {
          const item = await api('POST', '/admin/menu', {
            itemName: $('#mn-name', dlg).value.trim(),
            category: $('#mn-cat', dlg).value,
            price: +$('#mn-price', dlg).value,
            description: $('#mn-desc', dlg).value.trim(),
            available: true
          });
          dlg.remove();
          say(`${item.itemName} added to menu.`);
          await loadTabData(false);
        } catch (x) { errEl.textContent = x.message; errEl.classList.remove('hidden'); }
      };
    }

    paintTabs();
    renderTab();
    preloadCounts();

    return {
      kind: 'admin',
      openRoomEditor: openRoomModal,
      reload: () => { if (catalogHandle) catalogHandle.reload(); else loadTabData(false); }
    };
  }

  return { mount };
})();
