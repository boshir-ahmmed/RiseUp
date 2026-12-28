// Pitch Studio uploads: reads the video's length and grabs a poster frame in the browser, then uploads with progress.
// The server re-reads the MP4/MOV duration itself and enforces every limit; the browser values are only a convenience.
const token = () => document.querySelector('meta[name="csrf-token"]')?.content ?? '';

function probe(file) {
  return new Promise(resolve => {
    const url = URL.createObjectURL(file);
    const v = document.createElement('video');
    v.preload = 'metadata'; v.muted = true; v.playsInline = true; v.src = url;
    let done = false;
    const finish = (dur, blob) => { if (done) return; done = true; URL.revokeObjectURL(url); resolve({ duration: dur, poster: blob }); };
    v.onerror = () => finish(null, null);
    v.onloadedmetadata = () => {
      const dur = isFinite(v.duration) ? v.duration : null;
      v.currentTime = Math.min(1, (dur || 2) / 3);
      v.onseeked = () => {
        const c = document.createElement('canvas'); c.width = 640; c.height = 360;
        try { c.getContext('2d').drawImage(v, 0, 0, 640, 360); c.toBlob(b => finish(dur, b), 'image/jpeg', 0.82); } catch { finish(dur, null); }
      };
    };
    setTimeout(() => finish(null, null), 15000);
  });
}

document.addEventListener('change', async e => {
  const input = e.target.closest('input[type=file][data-video-upload]');
  if (!input || !input.files[0]) return;
  const form = input.closest('form');
  const file = input.files[0];
  const status = form.querySelector('[data-status]'), bar = form.querySelector('.progress-line i');
  const max = parseInt(input.dataset.maxSeconds || '0', 10);
  status.textContent = 'Reading video…';
  const { duration, poster } = await probe(file);
  if (duration && max && duration > max + 0.5) { status.textContent = `Too long: ${Math.round(duration)}s (max ${max}s). Trim it and try again.`; input.value = ''; return; }
  const fd = new FormData();
  fd.append('video', file);
  if (poster) fd.append('poster', poster, 'poster.jpg');
  if (duration) fd.append('clientDuration', String(duration));
  const xhr = new XMLHttpRequest();
  xhr.open('POST', form.action); xhr.setRequestHeader('X-CSRF-TOKEN', token()); xhr.setRequestHeader('Accept', 'application/json');
  xhr.upload.onprogress = ev => { if (ev.lengthComputable) { const p = Math.round(ev.loaded / ev.total * 100); bar.style.width = p + '%'; status.textContent = `Uploading… ${p}%`; } };
  xhr.onload = () => {
    let r = {}; try { r = JSON.parse(xhr.responseText); } catch { /* ignore */ }
    if (xhr.status < 400 && r.ok !== false) location.reload();
    else { status.textContent = r.title || 'Upload failed.'; bar.style.width = '0'; input.value = ''; }
  };
  xhr.onerror = () => { status.textContent = 'Network error. Please try again.'; };
  xhr.send(fd);
});

// Auto-submit simple toggles and file pickers marked data-autosubmit.
document.addEventListener('change', e => {
  const el = e.target.closest('[data-autosubmit]');
  if (el && el.form) el.form.requestSubmit();
});

const desktop = matchMedia('(min-width:1001px)');
// The server binds rows by order. Keep names stable when removing or adding a row.
for (const kind of ['Slide', 'Use of funds']) {
  const selector = '[data-repeat="' + kind + '"]';
  const first = document.querySelector(selector);
  if (!first) continue;
  const parent = first.parentNode;
  const rows = () => Array.from(parent.querySelectorAll(selector));
  const add = document.createElement('button');
  add.type = 'button';
  add.className = 'btn btn-outline btn-sm mt8';
  add.textContent = kind === 'Slide' ? '+ Add slide' : '+ Add category';
  rows().at(-1).after(add);
  const limit = Number(first.dataset.limit);
  function refresh() {
    const items = rows();
    add.hidden = items.length >= limit;
    items.forEach((row, index) => {
      const position = index + 1;
      if (kind === 'Slide') row.querySelector('span').textContent = position;
      for (const input of row.querySelectorAll('input,textarea')) {
        input.ariaLabel = input.ariaLabel.replace(/\d+/, String(position));
      }
      const remove = row.querySelector('.studio-remove');
      if (remove) remove.ariaLabel = 'Remove ' + kind.toLowerCase() + ' ' + position;
    });
  }
  if (desktop.matches) {
    for (const row of rows()) {
      const body = row.querySelector('[name=bodies]');
      if (body) {
        const area = document.createElement('textarea');
        area.name = body.name;
        area.className = body.className;
        area.ariaLabel = body.ariaLabel;
        area.maxLength = body.maxLength;
        area.placeholder = body.placeholder;
        area.rows = 3;
        area.defaultValue = body.value;
        body.replaceWith(area);
      }
      const remove = document.createElement('button');
      remove.type = 'button';
      remove.className = 'desktop-only studio-remove';
      remove.textContent = '×';
      row.append(remove);
    }
    parent.addEventListener('click', event => {
      if (!event.target.matches('.studio-remove')) return;
      const row = event.target.closest(selector);
      if (!row) return;
      const index = rows().indexOf(row);
      if (rows().length > 1) row.remove();
      else row.querySelectorAll('input,textarea').forEach(input => { input.value = ''; });
      refresh();
      const next = rows()[index]?.querySelector('input') || add;
      next.focus();
      next.dispatchEvent(new Event('input', { bubbles: true }));
    });
  }
  refresh();
  add.onclick = () => {
    if (rows().length >= limit) return;
    const next = rows()[0].cloneNode(true);
    for (const input of next.querySelectorAll('input,textarea')) input.value = input.defaultValue = '';
    add.before(next);
    refresh();
    next.querySelector('input').focus();
  };
}

const ask = document.querySelector('#ask');
if (ask) {
  const update = () => {
    let total = 0;
    for (const row of ask.querySelectorAll('[data-repeat]')) {
      const label = row.querySelector('[name=fundLabels]');
      const portion = row.querySelector('[name=fundPercents]');
      label.setCustomValidity(!label.value.trim() && Number(portion.value) ? 'Name this allocation.' : '');
      if (label.value.trim()) total += Number(portion.value);
    }
    const remaining = 100 - total;
    const output = ask.querySelector('output');
    output.textContent = remaining === 0 ? '100% allocated' :
      total + '% allocated · ' + Math.abs(remaining) + (remaining > 0 ? '% remaining' : '% over budget');
    ask.querySelector('[name=fundPercents]').setCustomValidity(remaining ? 'Allocate exactly 100% before saving.' : '');
  };
  ask.addEventListener('input', update);
  update();
}

const send = document.querySelector('[data-review-pitch]');
if (send) {
  const dialog = document.querySelector('.pitch-review');
  const note = send.form.elements.text;
  const label = send.textContent;
  let reviewed = false;
  let sending = false;
  function markSending() {
    sending = true;
    send.disabled = true;
    send.textContent = 'Checking and sending…';
  }
  window.addEventListener('pageshow', () => {
    if (!sending) return;
    sending = false;
    send.disabled = false;
    send.textContent = label;
  });
  note.addEventListener('input', () => note.setCustomValidity(''));
  send.form.addEventListener('submit', event => {
    if (sending) { event.preventDefault(); return; }
    if (event.submitter?.hasAttribute('formnovalidate')) return;
    if (note.value.trim().length < note.minLength) {
      event.preventDefault();
      note.setCustomValidity('Write at least ' + note.minLength + ' characters explaining the opportunity.');
      note.reportValidity();
      return;
    }
    if (reviewed) { markSending(); return; }
    const recipient = send.form.querySelector('#pitch-investor').selectedOptions[0];
    const files = [...send.form.querySelectorAll('[name=documentIds]:checked')].map(el => el.closest('label').innerText.trim());
    if (!desktop.matches || !dialog?.showModal) {
      const message = ['Send to ' + recipient.textContent.trim() + '?', 'Documents: ' + (files.join(', ') || 'None'),
        'One credit will be spent on delivery. This cannot be undone.'];
      if (window.confirm(message.join('\n\n'))) markSending();
      else event.preventDefault();
      return;
    }
    event.preventDefault();
    dialog.querySelector('[data-review-recipient]').textContent = recipient.textContent.trim();
    dialog.querySelector('[data-review-files]').textContent = files.join(', ') || 'None selected';
    dialog.querySelector('[data-review-text]').textContent = send.form.elements.text.value;
    dialog.showModal();
  });
  dialog?.querySelector('[data-review-cancel]').addEventListener('click', () => dialog.close());
  dialog?.querySelector('[data-review-confirm]').addEventListener('click', () => {
    dialog.close();
    reviewed = true;
    try { send.form.requestSubmit(send); } finally { reviewed = false; }
  });
}

// Warn before a different form, upload or navigation discards edits.
const dirty = new Set();
for (const form of document.querySelectorAll('form:is(#ask,#story,[action="/pitches/package/slides"],[action="/pitches/send"])')) {
  form.addEventListener('input', () => {
    dirty.add(form);
    if (desktop.matches && !form.querySelector('.studio-unsaved')) {
      const message = document.createElement('span');
      message.className = 'desktop-only studio-unsaved';
      message.setAttribute('role', 'status');
      message.textContent = 'Unsaved changes';
      form.append(message);
    }
  });
  form.addEventListener('submit', event => {
    if (!event.defaultPrevented) dirty.delete(form);
  });
}
window.addEventListener('beforeunload', event => {
  if (dirty.size) { event.preventDefault(); event.returnValue = true; }
});

const sentTable = document.querySelector('.sent-table');
if (sentTable) {
  const headings = Array.from(sentTable.querySelectorAll('th'), cell => cell.textContent);
  for (const row of sentTable.tBodies[0].rows)
    for (const cell of row.cells) cell.dataset.heading = headings[cell.cellIndex];
}
