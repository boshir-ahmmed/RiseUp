// The server independently validates the decision against the current submission.
const reviewForm = document.querySelector('[data-business-review]');
if (reviewForm) {
    const approve = reviewForm.querySelector('[value="Approved"]');
    const needsPreview = approve.disabled;
    const help = reviewForm.querySelector('[data-review-help]');
    const refresh = () => {
        const remaining = reviewForm.querySelectorAll('[name=checkedFields]:not(:checked)').length;
        const fields = reviewForm.elements;
        const expiry = fields.expires.dataset.validThrough;
        const reason = needsPreview ? 'Preview the requested document first.'
            : remaining ? "Check the remaining fields or request a correction or proof."
            : !fields.nameMatches.checked ? 'Confirm that the company matches.'
            : fields.source.value.trim().length < 5 ? 'Record the source you checked.'
            : expiry && fields.expires.value !== expiry ? 'Match the submitted expiry date.'
            : fields.note.value.trim().length < 5 ? 'Write a short message for the founder.' : '';
        approve.disabled = Boolean(reason);
        help.textContent = reason || 'All fields confirmed. You can approve this check.';
    };
    reviewForm.addEventListener('input', refresh);
    refresh();
}
