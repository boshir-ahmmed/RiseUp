const input = document.querySelector('#fund-amount');
const money = n => '৳' + n.toLocaleString('en-IN', { maximumFractionDigits: 2 });
function update() {
    const n = input.valueAsNumber;
    const cap = Number(input.dataset.cap);
    const valid = input.validity.valid && n > 0;
    document.querySelector('#fund-preview').textContent = valid ? money(n) : '—';
    document.querySelector('#fund-route').textContent = !valid
        ? 'Enter a positive BDT amount with up to two decimal places.'
        : input.dataset.hosted !== '1' || cap < 10
        ? 'Bank transfer only. Hosted sandbox checkout is unavailable.'
        : n < 10 || n > cap
        ? 'Bank transfer only. Test checkout accepts ৳10 through ' + money(cap) + '. Use one transfer for the full amount.'
        : 'SSLCOMMERZ sandbox or bank transfer. Your payment channel may have a lower limit.';
}
input.addEventListener('input', update);
document.querySelectorAll('[data-amount]').forEach(button => button.addEventListener('click', () => {
    input.value = button.dataset.amount;
    update();
}));
if (input.value) update();
