/* Solène Stays — Module 3: booking form (inside the room drawer) and "My bookings".
   app.js passes a ctx = { api, esc, rs, say, ICON, FALLBACK }. All rules are enforced again by the server. */
window.Bookings = (() => {
  const $ = (s, r = document) => r.querySelector(s);
  const pad = n => String(n).padStart(2, '0');
  const iso = d => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
  const parse = s => new Date(s + 'T00:00:00');
  const addDays = (s, n) => { const d = parse(s); d.setDate(d.getDate() + n); return iso(d); };
  const todayIso = () => iso(new Date());
  const fmt = s => parse(s).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
  const fmtShort = s => parse(s).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' });
  const MAX_NIGHTS = 30;

  /* ---- small visual helpers ---- */
  const PAY = {
    Paid:     { l: 'Paid',      bg: '#E8F7EE', fg: '#166534' },
    Pending:  { l: 'Payment pending', bg: '#FEF3C7', fg: '#92400E' },
    Refunded: { l: 'Refunded',  bg: '#E0EEFF', fg: '#1D4ED8' },
    None:     { l: 'No charge', bg: '#F2F2F2', fg: '#555' }
  };
  const PHASE = {
    Pending:   { l: 'Pending approval', bg: '#FEF3C7', fg: '#92400E' },
    Upcoming:  { l: 'Upcoming',   bg: '#FFF0F3', fg: '#B4173F' },
    InStay:    { l: 'Staying now', bg: '#E8F7EE', fg: '#166534' },
    Completed: { l: 'Completed',  bg: '#F2F2F2', fg: '#444' },
    Cancelled: { l: 'Cancelled',  bg: '#FDECEA', fg: '#9B1C1C' }
  };
  const badge = (t, bg, fg) => `<span class="inline-flex items-center rounded-full px-2.5 py-1 text-xs font-semibold" style="background:${bg};color:${fg}">${t}</span>`;
  const payBadge = b => { const k = b.status === 'Cancelled' && b.payment.status === 'Pending' ? 'None' : b.payment.status; return badge(PAY[k].l, PAY[k].bg, PAY[k].fg); };

  /* ======================= Booking form ======================= */
  function mountForm(slot, room, ctx) {
    if (!slot) return;
    const { api, esc, rs } = ctx;
    if (room.status !== 'Available') {
      slot.innerHTML = `<div class="mt-8 rounded-2xl border border-[#EBEBEB] bg-[#F7F7F7] p-5 text-sm text-[#555]" role="status">
        <p class="font-semibold text-[#222]">Not open for booking</p><p class="mt-1">${room.status === 'Booked' ? 'This room is currently booked.' : 'This room is under maintenance.'} Try another room or check back soon.</p></div>`;
      return;
    }
    const min = todayIso();
    slot.innerHTML = `
      <section class="mt-8 rounded-2xl border border-[#EBEBEB] p-5 shadow-[0_2px_14px_rgba(0,0,0,.06)]" aria-labelledby="bk-h">
        <h3 id="bk-h" class="serif text-xl font-semibold">Book this room</h3>
        <div id="bk-blocked" class="mt-2 text-xs text-[#717171]"></div>
        <div id="bk-form">
          <div class="mt-4 grid grid-cols-2 gap-3">
            <label class="block text-sm font-medium">Check-in<input id="bk-in" type="date" min="${min}" class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2.5 text-sm"></label>
            <label class="block text-sm font-medium">Check-out<input id="bk-out" type="date" min="${addDays(min, 1)}" class="mt-1 w-full rounded-xl border border-[#DDD] px-3 py-2.5 text-sm"></label>
          </div>
          <label class="mt-3 block text-sm font-medium">Guests
            <select id="bk-guests" class="mt-1 w-full rounded-xl border border-[#DDD] bg-white px-3 py-2.5 text-sm">${Array.from({ length: room.maxGuests }, (_, i) => `<option value="${i + 1}">${i + 1} ${i ? 'guests' : 'guest'}</option>`).join('')}</select></label>
          <fieldset class="mt-4"><legend class="text-sm font-medium">Payment method</legend>
            <div class="mt-1.5 grid grid-cols-1 gap-2 sm:grid-cols-3" role="radiogroup" aria-label="Payment method">
              <label class="flex cursor-pointer items-center gap-2 rounded-xl border border-[#DDD] p-2.5 text-sm transition-all duration-150 hover:border-[#C81446]/60 has-[:checked]:border-[#C81446] has-[:checked]:bg-[#FFF5F7] has-[:checked]:shadow-sm">
                <input type="radio" name="bk-pay" value="JazzCash" checked class="accent-[#C81446]">
                <span><b class="block leading-tight">JazzCash</b><span class="text-xs text-[#595959]">Mobile wallet</span></span>
              </label>
              <label class="flex cursor-pointer items-center gap-2 rounded-xl border border-[#DDD] p-2.5 text-sm transition-all duration-150 hover:border-[#C81446]/60 has-[:checked]:border-[#C81446] has-[:checked]:bg-[#FFF5F7] has-[:checked]:shadow-sm">
                <input type="radio" name="bk-pay" value="Easypaisa" class="accent-[#C81446]">
                <span><b class="block leading-tight">Easypaisa</b><span class="text-xs text-[#595959]">Mobile account</span></span>
              </label>
              <label class="flex cursor-pointer items-center gap-2 rounded-xl border border-[#DDD] p-2.5 text-sm transition-all duration-150 hover:border-[#C81446]/60 has-[:checked]:border-[#C81446] has-[:checked]:bg-[#FFF5F7] has-[:checked]:shadow-sm">
                <input type="radio" name="bk-pay" value="PayAtProperty" class="accent-[#C81446]">
                <span><b class="block leading-tight">Pay at property</b><span class="text-xs text-[#595959]">Pay on arrival</span></span>
              </label>
            </div>
            <div id="bk-wallet-box" class="mt-3 rounded-xl border border-[#E5E5E5] bg-[#FAF7F2] p-3 text-sm transition-all">
              <div class="flex items-center justify-between">
                <span id="bk-wallet-badge" class="inline-flex items-center gap-1.5 rounded-full bg-[#C81446] px-2.5 py-0.5 text-xs font-semibold text-white">JazzCash</span>
                <span class="text-xs text-[#595959]">Simulated PK gateway</span>
              </div>
              <div id="bk-wallet-fields" class="mt-2.5 space-y-2">
                <label class="block text-xs font-medium text-[#333]">Mobile number (03XX-XXXXXXX)
                  <input id="bk-mobile" type="tel" inputmode="numeric" maxlength="12" placeholder="0300-1234567" class="mt-1 w-full rounded-lg border border-[#DDD] bg-white px-3 py-2 text-sm tabular-nums">
                </label>
                <div class="grid grid-cols-2 gap-2">
                  <label class="block text-xs font-medium text-[#333]">CNIC last 6 digits
                    <input id="bk-cnic" type="password" inputmode="numeric" maxlength="6" placeholder="••••••" class="mt-1 w-full rounded-lg border border-[#DDD] bg-white px-3 py-2 text-sm tabular-nums">
                  </label>
                  <label class="block text-xs font-medium text-[#333]">4-digit MPIN
                    <input id="bk-mpin" type="password" inputmode="numeric" maxlength="4" placeholder="••••" class="mt-1 w-full rounded-lg border border-[#DDD] bg-white px-3 py-2 text-sm tabular-nums">
                  </label>
                </div>
              </div>
              <p id="bk-wallet-note" class="mt-2 hidden text-xs text-[#595959]"></p>
            </div>
          </fieldset>
          <div id="bk-alert" role="alert" class="mt-4 hidden rounded-xl border border-[#F4C7C3] bg-[#FDECEA] p-3 text-sm text-[#9B1C1C]"></div>
          <div id="bk-sum" class="mt-4 text-sm" aria-live="polite"></div>
          <button id="bk-go" disabled class="mt-4 flex w-full items-center justify-center gap-2 rounded-xl bg-[#C81446] py-3 font-semibold text-white transition hover:bg-[#A80F39] disabled:cursor-not-allowed disabled:opacity-40">Reserve &amp; Pay</button>
        </div>
      </section>`;
    const inEl = $('#bk-in', slot), outEl = $('#bk-out', slot), go = $('#bk-go', slot), alertEl = $('#bk-alert', slot), sum = $('#bk-sum', slot);
    const walletBox = $('#bk-wallet-box', slot), walletBadge = $('#bk-wallet-badge', slot), walletFields = $('#bk-wallet-fields', slot), walletNote = $('#bk-wallet-note', slot);
    const mobileEl = $('#bk-mobile', slot), cnicEl = $('#bk-cnic', slot), mpinEl = $('#bk-mpin', slot);
    let seq = 0, ok = false, busy = false;

    const selectedMethod = () => slot.querySelector('input[name=bk-pay]:checked').value;
    function syncPayUi() {
      const m = selectedMethod();
      walletBadge.textContent = m === 'PayAtProperty' ? 'Pay at Property' : m;
      walletBadge.className = 'inline-flex items-center gap-1.5 rounded-full px-2.5 py-0.5 text-xs font-semibold text-white ' +
        (m === 'JazzCash' ? 'bg-[#C81446]' : m === 'Easypaisa' ? 'bg-[#15803D]' : 'bg-[#595959]');
      const isWallet = m === 'JazzCash' || m === 'Easypaisa';
      walletFields.classList.toggle('hidden', !isWallet);
      walletNote.classList.toggle('hidden', isWallet);
      if (m === 'PayAtProperty') walletNote.textContent = 'Your booking is held and payment stays Pending until check-in.';
      go.textContent = m === 'PayAtProperty' ? 'Reserve' : `Pay with ${m}`;
    }
    slot.querySelectorAll('input[name=bk-pay]').forEach(r => r.addEventListener('change', () => { showAlert(''); syncPayUi(); }));
    if (mobileEl) mobileEl.addEventListener('input', () => {
      let d = mobileEl.value.replace(/\D/g, '').slice(0, 11);
      mobileEl.value = d.length > 4 ? d.slice(0, 4) + '-' + d.slice(4) : d;
    });
    syncPayUi();

    const showAlert = msg => { alertEl.textContent = msg || ''; alertEl.classList.toggle('hidden', !msg); };
    const setReady = v => { ok = v; go.disabled = !v || busy; };
    const loadBlocked = async () => {
      try {
        const rows = await api('GET', `/rooms/${room.id}/blocked`);
        $('#bk-blocked', slot).innerHTML = rows.length
          ? `<p class="font-medium text-[#444]">Already reserved:</p><div class="mt-1 flex flex-wrap gap-1.5">${rows.map(r => `<span class="rounded-full bg-[#F2F2F2] px-2.5 py-1">${fmtShort(r.checkIn)} to ${fmtShort(r.checkOut)}</span>`).join('')}</div>`
          : 'No upcoming reservations. Every date is free.';
      } catch { /* the live check still protects the booking */ }
    };

    // Same rules as the server, so mistakes are caught instantly. The server re-checks everything.
    function localError(a, b) {
      if (!a || !b) return null;
      if (b <= a) return 'Check-out must be after check-in. Choose a later check-out date.';
      if (a < min) return 'Check-in can’t be in the past. Pick today or a later date.';
      const nights = Math.round((parse(b) - parse(a)) / 864e5);
      if (nights > MAX_NIGHTS) return `You can book at most ${MAX_NIGHTS} nights at a time.`;
      return null;
    }
    async function refresh() {
      const a = inEl.value, b = outEl.value;
      if (a) outEl.min = addDays(a, 1);
      setReady(false); showAlert('');
      if (!a || !b) { sum.innerHTML = '<p class="text-[#717171]">Pick your dates to see the price.</p>'; return; }
      const bad = localError(a, b);
      if (bad) { sum.innerHTML = ''; return showAlert(bad); }
      const my = ++seq; sum.innerHTML = '<p class="text-[#717171]">Checking availability…</p>';
      try {
        const r = await api('GET', `/rooms/${room.id}/availability?checkIn=${a}&checkOut=${b}`);
        if (my !== seq) return;
        if (!r.valid) { sum.innerHTML = ''; return showAlert(r.message); }
        sum.innerHTML = `<div class="rounded-xl bg-[#F7F7F7] p-3"><div class="flex justify-between"><span>${rs(r.pricePerNight)} × ${r.nights} ${r.nights === 1 ? 'night' : 'nights'}</span><span>${rs(r.total)}</span></div>
          <div class="mt-2 flex justify-between border-t border-[#E5E5E5] pt-2 text-base font-semibold"><span>Total</span><span>${rs(r.total)}</span></div></div>`;
        if (!r.available) return showAlert(r.message);
        setReady(true);
      } catch (e) { if (my === seq && e.message !== 'session') { sum.innerHTML = ''; showAlert(e.message); } }
    }
    inEl.onchange = refresh; outEl.onchange = refresh; inEl.oninput = refresh; outEl.oninput = refresh;

    go.onclick = async () => {
      if (!ok || busy) return;
      const uiMethod = selectedMethod();
      let gwMeta = null;
      if (uiMethod === 'JazzCash' || uiMethod === 'Easypaisa') {
        const mob = (mobileEl.value || '').replace(/\D/g, '');
        const cnic = (cnicEl.value || '').replace(/\D/g, '');
        const pin = (mpinEl.value || '').replace(/\D/g, '');
        if (!/^03\d{9}$/.test(mob)) return showAlert(`Enter a valid ${uiMethod} mobile number (03XX-XXXXXXX).`);
        if (cnic.length !== 6) return showAlert('Enter the last 6 digits of your CNIC.');
        if (pin.length !== 4) return showAlert('Enter your 4-digit MPIN.');
        gwMeta = { channel: uiMethod, mobile: mob.slice(0, 4) + '-***' + mob.slice(-4), ref: (uiMethod === 'JazzCash' ? 'JC-' : 'EP-') + Math.floor(100000 + Math.random() * 900000) };
      }

      busy = true; go.disabled = true; showAlert('');
      const spin = '<svg class="animate-spin" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="3"><circle cx="12" cy="12" r="9" opacity=".25"/><path d="M21 12a9 9 0 0 0-9-9"/></svg>';
      try {
        if (uiMethod === 'JazzCash' || uiMethod === 'Easypaisa') {
          go.innerHTML = `${spin} Connecting to ${uiMethod}…`;
          await new Promise(r => setTimeout(r, 650));
          go.innerHTML = `${spin} Verifying MPIN…`;
          await new Promise(r => setTimeout(r, 650));
        } else {
          go.innerHTML = `${spin} Confirming…`;
        }
        const backendMethod = uiMethod === 'PayAtProperty' ? 'PayAtProperty' : 'Card';
        const b = await api('POST', '/bookings', { roomId: room.id, checkIn: inEl.value, checkOut: outEl.value,
          guests: +$('#bk-guests', slot).value, method: backendMethod });
        confirmation(b, gwMeta);
      } catch (e) {
        if (e.message === 'session') return;
        showAlert(e.message); loadBlocked(); refresh().then(() => showAlert(e.message));   // someone may have just taken these dates
      } finally { busy = false; syncPayUi(); go.disabled = !ok; }
    };

    function confirmation(b, gwMeta) {
      $('#bk-form', slot).innerHTML = `
        <div class="sol-modal mt-4 text-center" role="status">
          <span class="mx-auto flex h-14 w-14 items-center justify-center rounded-full bg-[#E8F7EE] text-[#15803D]"><svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"><path class="tick" d="M5 12.5l4.5 4.5L19 7.5"/></svg></span>
          <h4 class="serif mt-3 text-2xl font-semibold">Reservation confirmed</h4>
          <p class="text-sm text-[#595959]">Reference <b class="tabular-nums text-[#222]">${esc(b.reference)}</b></p></div>
        <dl class="mt-4 space-y-2 rounded-xl bg-[#FAF7F2] p-4 text-sm">
          <div class="flex justify-between gap-3"><dt class="text-[#595959]">Stay</dt><dd class="text-right font-medium">${fmt(b.checkIn)} to ${fmt(b.checkOut)}</dd></div>
          <div class="flex justify-between"><dt class="text-[#595959]">Nights</dt><dd class="font-medium">${b.nights} × ${rs(b.pricePerNight)}</dd></div>
          <div class="flex justify-between"><dt class="text-[#595959]">Guests</dt><dd class="font-medium">${b.guests}</dd></div>
          <div class="flex justify-between border-t border-[#E5E5E5] pt-2 text-base"><dt class="font-semibold">Total</dt><dd class="font-semibold">${rs(b.total)}</dd></div>
          <div class="flex items-center justify-between"><dt class="text-[#595959]">Payment</dt><dd>${payBadge(b)}</dd></div>
          ${gwMeta ? `<div class="flex justify-between"><dt class="text-[#595959]">Gateway</dt><dd class="font-medium">${esc(gwMeta.channel)} (${esc(gwMeta.mobile)})</dd></div>` : ''}
          ${(gwMeta?.ref || b.payment.transactionRef) ? `<div class="flex justify-between"><dt class="text-[#595959]">Receipt Ref</dt><dd class="font-medium tabular-nums">${esc(gwMeta?.ref || b.payment.transactionRef)}</dd></div>` : ''}
        </dl>
        <a href="#/bookings" class="mt-4 flex w-full items-center justify-center rounded-xl bg-[#C81446] py-3 font-semibold text-white hover:bg-[#A80F39]">View my bookings</a>`;
      loadBlocked();
    }
    sum.innerHTML = '<p class="text-[#717171]">Pick your dates to see the price.</p>';
    loadBlocked();
  }

  /* ======================= My bookings ======================= */
  function mountList(root, ctx) {
    const { api, esc, rs, say, FALLBACK } = ctx;
    let all = [], tab = null, busyId = null;
    root.innerHTML = `<div class="mx-auto max-w-4xl px-4 pb-20 pt-8 sm:px-6">
      <h1 class="serif text-3xl font-semibold sm:text-4xl">My bookings</h1>
      <p class="mt-1 text-[#717171]">Your current and past reservations.</p>
      <div id="bk-tabs" class="mt-6" role="tablist" aria-label="Reservations"></div>
      <div id="bk-list" class="mt-5 space-y-4" aria-live="polite"><div class="shimmer h-40 rounded-2xl border border-[#EBEBEB]"></div><div class="shimmer h-40 rounded-2xl border border-[#EBEBEB]"></div></div></div>`;

    const current = b => b.phase === 'Pending' || b.phase === 'Upcoming' || b.phase === 'InStay';
    async function load() {
      try {
        all = await api('GET', '/bookings');
        if (!tab) tab = all.some(current) || !all.length ? 'current' : 'past';
        paint();
      } catch (e) {
        if (e.message === 'session') return;
        $('#bk-list', root).innerHTML = `<div role="alert" class="rounded-2xl border border-[#F4C7C3] bg-[#FDECEA] p-5 text-[#9B1C1C]">${esc(e.message)}
          <button id="bk-retry" class="ml-2 font-semibold underline">Try again</button></div>`;
        $('#bk-retry', root).onclick = load;
      }
    }
    function paint() {
      const cur = all.filter(current).sort((a, b) => a.checkIn.localeCompare(b.checkIn));
      const past = all.filter(b => !current(b)).sort((a, b) => b.checkIn.localeCompare(a.checkIn));
      $('#bk-tabs', root).innerHTML = `<div class="inline-flex rounded-full bg-[#F2F2F2] p-1 text-sm font-semibold">${[['current', `Current & upcoming (${cur.length})`], ['past', `Past & cancelled (${past.length})`]]
        .map(([k, l]) => `<button role="tab" data-tab="${k}" aria-selected="${tab === k}" class="rounded-full px-4 py-2 transition ${tab === k ? 'bg-white shadow text-[#222]' : 'text-[#717171]'}">${l}</button>`).join('')}</div>`;
      root.querySelectorAll('[data-tab]').forEach(b => b.onclick = () => { tab = b.dataset.tab; paint(); });
      const list = tab === 'current' ? cur : past;
      $('#bk-list', root).innerHTML = list.length ? list.map(card).join('') : `<div class="rounded-2xl border border-dashed border-[#DDD] p-10 text-center">
          <p class="serif text-2xl font-semibold">${tab === 'current' ? 'No upcoming stays' : 'Nothing here yet'}</p>
          <p class="mt-1 text-[#717171]">${tab === 'current' ? 'Find a room and reserve your dates.' : 'Completed and cancelled reservations will appear here.'}</p>
          ${tab === 'current' ? '<a href="#/rooms" class="mt-4 inline-block rounded-xl bg-[#FF385C] px-5 py-2.5 font-semibold text-white hover:bg-[#E31C5F]">Browse rooms</a>' : ''}</div>`;
      root.querySelectorAll('[data-cancel]').forEach(b => b.onclick = () => askCancel(all.find(x => x.id === +b.dataset.cancel), b));
    }
    function card(b, idx) {
      const ph = PHASE[b.phase];
      const faded = b.phase === 'Cancelled' ? 'opacity-80' : '';
      return `<article style="--i:${idx}" class="stagger-item sol-card overflow-hidden rounded-2xl border border-[#DDDDDD] bg-white shadow-[0_12px_32px_-8px_rgba(34,34,34,0.06)] sm:flex ${faded}" aria-label="${esc(b.roomName)}, ${fmt(b.checkIn)} to ${fmt(b.checkOut)}">
        <a href="#/rooms/${b.roomId}" class="block overflow-hidden sm:w-52 sm:shrink-0" aria-label="View ${esc(b.roomName)}"><img src="${esc(b.cover || FALLBACK)}" alt="" class="sol-card-img h-44 w-full object-cover sm:h-full ${b.phase === 'Cancelled' ? 'saturate-[.5]' : ''}"></a>
        <div class="flex-1 p-4 sm:p-5">
          <div class="flex flex-wrap items-center gap-2">${badge(ph.l, ph.bg, ph.fg)}${payBadge(b)}<span class="tabular-nums ml-auto text-xs text-[#717171]">${esc(b.reference)}</span></div>
          <h2 class="serif mt-2 text-xl font-semibold leading-snug">${esc(b.roomName)}</h2>
          <p class="text-sm text-[#717171]">${esc(b.location)}</p>
          <div class="mt-3 grid grid-cols-2 gap-3 text-sm sm:grid-cols-4">
            <div><p class="text-xs text-[#717171]">Check-in</p><p class="font-medium">${fmt(b.checkIn)}</p></div>
            <div><p class="text-xs text-[#717171]">Check-out</p><p class="font-medium">${fmt(b.checkOut)}</p></div>
            <div><p class="text-xs text-[#717171]">Stay</p><p class="font-medium">${b.nights} ${b.nights === 1 ? 'night' : 'nights'} · ${b.guests} ${b.guests === 1 ? 'guest' : 'guests'}</p></div>
            <div><p class="text-xs text-[#717171]">Total</p><p class="font-semibold">${rs(b.total)}</p></div></div>
          <div class="mt-4 flex flex-wrap items-center justify-between gap-3 border-t border-[#F0F0F0] pt-3">
            <p class="text-xs text-[#717171]">${b.payment.status === 'Refunded' ? `${rs(b.payment.amount)} refunded` : b.payment.transactionRef ? `Transaction ${esc(b.payment.transactionRef)}` : b.status === 'Cancelled' ? 'Cancelled before payment' : 'Pay when you arrive'}</p>
            <div class="flex flex-wrap items-center gap-2">
              ${b.status === 'Confirmed' && (b.phase === 'InStay' || b.phase === 'Upcoming')
                ? `<a href="#/services?bookingId=${b.id}" class="rounded-xl border border-[#222] px-4 py-2 text-sm font-semibold text-[#222] hover:bg-[#F7F7F7]">Guest services</a>`
                : ''}
              ${b.canCancel ? `<button data-cancel="${b.id}" class="rounded-xl border border-[#DDD] px-4 py-2 text-sm font-semibold text-[#9B1C1C] hover:bg-[#FDECEA]">Cancel reservation</button>`
                : b.phase === 'InStay' || b.phase === 'Upcoming' || b.phase === 'Pending' ? `<p class="text-xs text-[#717171]">${esc(b.cancelNote || '')}</p>` : ''}
            </div></div>
        </div></article>`;
    }

    /* ----- cancel dialog (our own modal, no browser alert) ----- */
    function askCancel(b, opener) {
      if (!b) return;
      const refund = b.payment.status === 'Paid';
      const dlg = document.createElement('div');
      dlg.className = 'sol-backdrop fixed inset-0 z-[80] flex items-end justify-center bg-black/50 p-4 backdrop-blur-[2px] sm:items-center';
      dlg.innerHTML = `<div role="dialog" aria-modal="true" aria-labelledby="cx-h" class="sol-modal w-full max-w-md rounded-2xl bg-white p-6 shadow-2xl">
        <h2 id="cx-h" class="serif text-2xl font-semibold">Cancel this reservation?</h2>
        <p class="mt-2 text-sm text-[#555]"><b>${esc(b.roomName)}</b><br>${fmt(b.checkIn)} to ${fmt(b.checkOut)} · ${rs(b.total)}</p>
        <p class="mt-3 rounded-xl bg-[#F7F7F7] p-3 text-sm">${refund ? `Your wallet payment of <b>${rs(b.payment.amount)}</b> will be marked <b>Refunded</b>.` : 'You haven’t paid yet, so there is nothing to refund.'} The dates become available to other guests right away.</p>
        <p id="cx-err" role="alert" class="mt-3 hidden text-sm text-[#9B1C1C]"></p>
        <div class="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <button id="cx-no" class="rounded-xl border border-[#DDD] px-4 py-2.5 text-sm font-semibold hover:bg-[#F7F7F7]">Keep reservation</button>
          <button id="cx-yes" class="rounded-xl bg-[#C13515] px-4 py-2.5 text-sm font-semibold text-white hover:bg-[#9B1C1C] disabled:opacity-50">Yes, cancel it</button></div></div>`;
      document.body.appendChild(dlg);
      const close = () => { dlg.remove(); document.removeEventListener('keydown', esc2); opener?.focus(); };
      const esc2 = e => { if (e.key === 'Escape') close(); };
      document.addEventListener('keydown', esc2);
      dlg.onclick = e => { if (e.target === dlg) close(); };
      $('#cx-no', dlg).onclick = close; $('#cx-no', dlg).focus();
      $('#cx-yes', dlg).onclick = async () => {
        const yes = $('#cx-yes', dlg); yes.disabled = true; yes.textContent = 'Cancelling…';
        try {
          const r = await api('POST', `/bookings/${b.id}/cancel`);
          close(); say(r.payment.status === 'Refunded' ? `${r.reference} cancelled. ${rs(r.payment.amount)} refunded.` : `${r.reference} cancelled.`);
          tab = 'past'; await load();
        } catch (e) {
          if (e.message === 'session') return;
          const er = $('#cx-err', dlg); er.textContent = e.message; er.classList.remove('hidden'); yes.disabled = false; yes.textContent = 'Yes, cancel it';
        }
      };
    }
    load();
  }

  return { mountForm, mountList };
})();
