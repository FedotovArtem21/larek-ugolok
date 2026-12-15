const priceFormat = new Intl.NumberFormat('ru-RU', {
    style: 'currency',
    currency: 'RUB',
    maximumFractionDigits: 2
});

for (const form of document.querySelectorAll('.supply-form')) {
    const quantity = form.elements.namedItem('quantity');
    const total = form.querySelector('output');
    const cost = Number(form.dataset.unitCost);
    quantity.addEventListener('input', () => {
        total.value = quantity.validity.valid ? priceFormat.format(cost * quantity.valueAsNumber) : '—';
    });
}
