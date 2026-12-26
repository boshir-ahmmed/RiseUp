// Navigation drawer on small screens. ui.js already toggles #side and handles Escape.
const menu = document.querySelector('[aria-controls="side"]');
document.querySelector('.scrim')?.addEventListener('click', () => menu?.click());
