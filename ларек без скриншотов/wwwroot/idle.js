const shell = document.querySelector('#game-shell');
const world = document.querySelector('#idle-world');
const clock = document.querySelector('#idle-countdown');
const bar = document.querySelector('#idle-progress');
const toggle = document.querySelector('#idle-toggle');
const dialog = document.querySelector('#game-dialog');
const dialogError = document.querySelector('#dialog-error');
const shortageDetails = document.querySelector('#shortage-details');
const money = new Intl.NumberFormat('ru-RU', { style: 'currency', currency: 'RUB', maximumFractionDigits: 2 });
const secondsPerDay = Number(shell.dataset.seconds);
let deadline = shell.dataset.remaining ? performance.now() + Number(shell.dataset.remaining) * 1000 : null;
const syncCustomers = animateCustomers(document.getElementById("pedestrians"), secondsPerDay, deadline);
let nextRefresh = performance.now() + 3000;
let retryAt = 0;
let fetching = false;
let trading = false;
let tradeRevision = 0;
let shortageSignature;

function showGameDialog(incident, hasShortage, force = false) {
    const key = 'larek-last-shortage';
    const newShortage = hasShortage && sessionStorage.getItem(key) !== incident;
    if (newShortage) sessionStorage.setItem(key, incident);
    if (dialog.open || (!newShortage && !force && dialogError.hidden)) return;

    text('dialog-title', hasShortage ? 'Смена закрыта из-за нехватки товаров' : 'Действие не выполнено');
    dialog.showModal();
}

dialog.addEventListener('close', () => { dialogError.hidden = true; });
shortageDetails.addEventListener('click', () => showGameDialog(shell.dataset.shortageIncident, true, true));

function text(id, value) {
    const element = document.getElementById(id);
    if (element) element.textContent = value;
}

function renderShortages(shortages, incident) {
    shell.dataset.shortageIncident = incident;
    const signature = JSON.stringify([incident, shortages]);
    if (signature === shortageSignature) return;

    shortageSignature = signature;
    const alert = document.querySelector('#shortage-alert');
    const list = document.querySelector('#shortage-list');
    const rows = shortages.map(shortage => {
        const row = document.createElement('div');
        row.className = 'shortage-row';
        const description = document.createElement('span');
        const name = document.createElement('strong');
        name.textContent = shortage.name;
        description.append(name, ' · ' + shortage.products);
        const link = document.createElement('a');
        link.href = shortage.url;
        link.textContent = 'Пополнить полки →';
        row.append(description, link);
        return row;
    });
    list.replaceChildren(...rows);
    alert.hidden = rows.length === 0;
    shortageDetails.hidden = rows.length === 0;
    showGameDialog(incident, rows.length > 0);
}

function renderWorld(state) {
    const blocked = state.shortages.length > 0;
    const running = state.remaining !== null;
    world.classList.toggle('running', running);
    syncCustomers?.(deadline, state.purchases);
    text('idle-timer-label', blocked ? 'Нужно пополнить полки' : running ? 'До конца смены' : 'Лавка закрыта');
    toggle.disabled = blocked;
    toggle.value = running ? 'idlePause' : 'idleStart';
    toggle.textContent = running ? 'Ⅱ Пауза' : '▶ Открыть смену';
    toggle.classList.toggle('quiet', running);
    toggle.classList.toggle('primary', !running);
    document.querySelector('.game-extras button[value="simulate"]').disabled = blocked;
    text('idle-goal-cash', state.cash);
    text('shift-earnings', '+' + state.lastShiftRevenue);
    document.querySelector('#shift-earned').hidden = state.day === 1;

    document.querySelectorAll('[data-idle-stock]').forEach(label => {
        const count = state.stock[Number(label.dataset.idleStock)];
        label.textContent = count + ' шт.';
        const card = label.closest('.slot');
        card.classList.toggle('empty-slot', count === 0);
        card.querySelector('button[value="sell"]').disabled = count === 0;
    });
    const upgrade = document.querySelector('#idle-upgrade');
    const goal = document.querySelector('#idle-goal');
    if (upgrade && goal) {
        upgrade.disabled = !state.canUpgrade;
        goal.value = Math.min(goal.max, state.rawCash);
        document.querySelector('#expansion-shortfall').hidden = state.expansionFunded;
        text('expansion-shortfall-value', state.expansionShortfall);
    }
    const secondShopStock = document.querySelector('#second-shop-stock');
    if (secondShopStock) {
        secondShopStock.hidden = state.secondShopMissing.length === 0;
        document.querySelector('#network-stock-ready').hidden = !secondShopStock.hidden;
        text('second-shop-needed', state.secondShopMissing);
    }
    if (state.lastDay) {
        const day = state.lastDay;
        text('idle-last-day', `Смена ${day.day} · покупателей ${day.served} из ${day.buyers} · не хватило ${day.missingUnits} шт.`);
    }
    if (state.update) {
        const update = state.update;
        const report = document.querySelector('#idle-report');
        const limit = update.skippedDays ? ` Достигнут лимит пропущенных смен: ${update.days}.` : '';
        report.hidden = false;
        report.textContent = `Смен: ${update.days} · покупателей: ${update.customers} · выручка: +${money.format(update.revenue)} · закупки: ${money.format(-update.supplyCost)}.${limit}`;
        world.classList.remove('just-sold');
        if (update.revenue > 0) {
            text('sale-pop', '+' + state.lastShiftRevenue);
            requestAnimationFrame(() => requestAnimationFrame(() => world.classList.add('just-sold')));
        }
    }
}

function applyStatus(state) {
    const now = performance.now();
    deadline = state.remaining === null ? null : now + state.remaining * 1000;
    nextRefresh = now + 3000;
    text('idle-cash', state.cash);
    text('available-withdrawal', state.availableWithdrawal);
    text('owner-withdrawn', state.ownerWithdrawn);
    const withdraw = document.querySelector('#withdraw-button');
    if (withdraw) withdraw.disabled = !state.canWithdraw;
    document.querySelectorAll('[data-minimum-cash]').forEach(button => {
        button.disabled = state.rawCash < Number(button.dataset.minimumCash);
    });
    document.querySelectorAll('[data-idle-day]').forEach(label => label.textContent = state.day);
    renderShortages(state.shortages, state.shortageIncident);
    if (world) renderWorld(state);
}

async function refresh() {
    if (fetching || trading || performance.now() < retryAt) return;
    fetching = true;
    const revision = tradeRevision;
    try {
        const response = await fetch(shell.dataset.statusUrl, { cache: 'no-store' });
        if (!response.ok) throw new Error('Idle update failed.');
        const state = await response.json();

        if (revision === tradeRevision) applyStatus(state);
    } catch {
        text('idle-timer-label', 'Связь прервалась, повторяем');
        retryAt = performance.now() + 3000;
    } finally {
        fetching = false;
    }
}

for (const form of document.querySelectorAll('.slot-form')) {
    const quantity = form.elements.namedItem('quantity');
    const total = form.querySelector('output');
    const feedback = form.querySelector('.trade-feedback');
    quantity.addEventListener('input', () => {
        total.value = quantity.validity.valid ? money.format(Number(form.dataset.unitCost) * quantity.valueAsNumber) : '—';
    });

    form.addEventListener('submit', async event => {
        const action = event.submitter?.value ?? 'buy';
        event.preventDefault();
        if (trading) return;

        trading = true;
        tradeRevision++;
        form.setAttribute('aria-busy', 'true');
        const data = new FormData(form);
        data.set('action', action);
        let needsRefresh = true;
        try {
            const response = await fetch(form.getAttribute('action') || window.location.href, {
                method: 'POST', headers: { Accept: 'application/json' }, body: data
            });
            if (!response.ok) throw new Error('Trade request failed.');
            const result = await response.json();
            const position = { top: window.scrollY, left: window.scrollX, behavior: 'instant' };
            if (result.state) {
                applyStatus(result.state);
                needsRefresh = false;
            }
            feedback.textContent = result.notice ?? '';
            if (result.error) {
                dialogError.textContent = result.error;
                dialogError.hidden = false;
                showGameDialog(shell.dataset.shortageIncident, !shortageDetails.hidden, true);
            }
            window.scrollTo(position);
        } catch {
            feedback.textContent = 'Не удалось получить подтверждение. Сверь остаток и кассу.';
        } finally {
            form.removeAttribute('aria-busy');
            trading = false;
            if (needsRefresh) void refresh();
        }
    });
}

function updateClock() {
    if (document.hidden) return;
    const now = performance.now();
    const remaining = deadline === null ? null : Math.max(0, (deadline - now) / 1000);
    if (clock) {
        clock.textContent = remaining === null ? '—' : Math.ceil(remaining) + ' с';
        bar.value = remaining === null ? 0 : secondsPerDay - remaining;
    }
    if (remaining === 0 || now >= nextRefresh) void refresh();
}

showGameDialog(shell.dataset.shortageIncident, !shortageDetails.hidden);
updateClock();
window.setInterval(updateClock, 250);
document.addEventListener('visibilitychange', () => {
    if (!document.hidden) void refresh();
});
