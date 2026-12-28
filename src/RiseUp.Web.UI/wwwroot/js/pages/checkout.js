const checkout = document.querySelector('[data-checkout]');
if (checkout) {
    const submit = checkout.querySelector('button[type=submit]');
    const text = submit.querySelector('span');
    const label = text.textContent;
    checkout.addEventListener('submit', () => {
        submit.disabled = true;
        text.textContent = ' Opening SSLCOMMERZ…';
    });
    window.addEventListener('pageshow', () => {
        submit.disabled = false;
        text.textContent = label;
    });
}

const printButton = document.querySelector('[data-print-receipt]');
if (printButton) {
    printButton.hidden = false;
    printButton.addEventListener('click', () => window.print());
}
