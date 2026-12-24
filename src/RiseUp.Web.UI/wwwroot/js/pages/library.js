// Refresh only status and grant controls, preserving unfinished forms and selected uploads.
let stopped = false;
window.addEventListener('pagehide', () => { stopped = true; });
async function refresh() {
  if (stopped || !document.querySelector('[data-scan-row][data-scan="Pending"]')) return;
  try {
    const response = await fetch('/library/scan-status', { cache: 'no-store', credentials: 'same-origin', redirect: 'error' });
    if (!response.ok) return;
    for (const item of await response.json()) {
      const row = document.querySelector(`[data-scan-row="${Number(item.id)}"]`);
      if (!row || !['Pending', 'Clean', 'Infected'].includes(item.scan)) continue;
      row.dataset.scan = item.scan;
      const label = row.querySelector('[data-scan-status]');
      label.textContent = item.scan === 'Pending' ? 'Scanning — sharing unlocks after a clean result' : 'Scan: ' + item.scan;
      label.className = 'badge ' + (item.scan === 'Clean' ? 'b-ver' : item.scan === 'Pending' ? 'b-pend' : 'b-warn');
      const download = row.querySelector('[data-owner-download]');
      if (download) download.hidden = item.scan !== 'Clean';
      row.querySelectorAll('[data-grant]').forEach(button => { button.disabled = item.scan !== 'Clean'; });
    }
  } catch { /* Keep the current state; server authorization still protects every grant. */ }
  if (!stopped) setTimeout(refresh, 10000);
}
if (document.querySelector('[data-scan-row][data-scan="Pending"]')) setTimeout(refresh, 5000);
