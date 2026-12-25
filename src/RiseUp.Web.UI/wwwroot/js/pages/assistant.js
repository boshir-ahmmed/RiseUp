import { post } from '../core/http.js';

const button = document.querySelector('#ask-riseup');
const panel = document.querySelector('#rise-guide');
if (button && panel) setup();

function setup() {
  const desktop = matchMedia('(min-width: 1001px)');
  const form = panel.querySelector('form');
  const input = form.querySelector('textarea');
  const log = panel.querySelector('[role=log]');
  const status = panel.querySelector('[role=status]');
  const stop = panel.querySelector('[data-stop]');
  const welcome = panel.querySelector('.guide-welcome');
  const body = panel.querySelector('.guide-body');
  const viewer = panel.dataset.viewer;
  const key = 'riseup-guide';
  let turns = [], busy = false, request = null;

  function save() {
    try {
      sessionStorage.setItem(key, JSON.stringify({ viewer, open: !panel.hidden, turns: turns.slice(-8) }));
    } catch { /* Private browsing can block storage. */ }
  }
  function position() {
    if (!panel.hidden) panel.style.setProperty('--guide-top', Math.ceil(button.closest('.tb').getBoundingClientRect().bottom + 10) + 'px');
  }
  function toggle(open, focus = true) {
    panel.hidden = !open || !desktop.matches;
    button.setAttribute('aria-expanded', String(!panel.hidden));
    position();
    if (focus) (panel.hidden ? button : input).focus({ preventScroll: true });
    body.scrollTop = body.scrollHeight;
    save();
  }
  function node(tag, content, css) {
    const item = document.createElement(tag);
    item.textContent = content;
    if (css) item.className = css;
    return item;
  }
  function draw() {
    welcome.hidden = !!turns.length;
    log.replaceChildren();
    for (const turn of turns) {
      const { question, answer, generated, links, canExplain } = turn;
      log.append(node('p', question, 'guide-question'));
      if (!answer) continue;
      log.append(node('span', generated ? 'RiseUp AI' : 'RiseUp guide', 'guide-source'), node('p', answer));
      const actions = node('div', '', 'guide-links');
      for (const link of links) {
        const url = new URL(link.href, location.origin);
        if (url.origin !== location.origin || !link.href.startsWith('/')) continue;
        const a = node('a', link.label);
        a.href = url.pathname + url.search + url.hash;
        actions.append(a);
      }
      if (links.length) log.append(actions);
      if (turn === turns.at(-1) && turn.suggestion && !request) {
        const follow = node('button', turn.suggestion, 'guide-follow');
        follow.type = 'button';
        follow.dataset.follow = '';
        log.append(follow);
      }
      if (!request && !generated && canExplain && turn === turns.at(-1)) {
        const explain = node('button', turn.topic === 'clarify' ? 'Find with AI' : 'Explain with AI');
        explain.type = 'button';
        explain.dataset.explain = '';
        explain.disabled = busy;
        log.append(explain);
      }
    }
    stop.hidden = !request || busy;
    form.querySelector('button').disabled = busy;
    body.scrollTop = body.scrollHeight;
  }
  function cancel() {
    request?.abort();
    request = null;
    busy = false;
    status.textContent = '';
  }

  async function ask(question, explain = false) {
    if (busy || !question) return;
    cancel();
    const turn = explain ? turns.at(-1) : { question, page: location.pathname };
    if (!explain) {
      turns.push(turn);
      turns = turns.slice(-8);
      input.value = '';
    }
    const prior = turns.slice(0, -1).reverse().find(t => t.topic && !['tools', 'clarify'].includes(t.topic));
    const payload = { question, topic: prior?.topic, language: turns.at(-2)?.language, page: turn.page ?? location.pathname };
    const controller = new AbortController();
    request = controller;
    async function send(quick) {
      const result = await post('/assistant/ask', { ...payload, quick }, controller.signal);
      if (request !== controller || !result.ok) throw new Error();
      Object.assign(turn, result.value);
    }
    try {
      if (!explain) {
        busy = true;
        status.textContent = 'Finding an answer…';
        draw();
        await send(true);
        status.textContent = '';
        save();
        if (!turn.autoExplain) return;
      }
      // The initial answer stays available while local inference runs. A new question cancels it.
      busy = false;
      status.textContent = turn.topic === 'clarify' ? 'Searching RiseUp with local AI…' : 'Thinking with local AI…';
      draw();
      await send(false);
      status.textContent = turn.generated || turn.topic === 'clarify' ? '' : 'Showing the verified guide.';
    } catch {
      if (request !== controller) return;
      if (!turn.answer) {
        turns.pop();
        if (!input.value) input.value = question;
      }
      status.textContent = turn.answer ? 'Local AI unavailable. You can still use the guide.' : 'Could not load help. Please try again shortly.';
    } finally {
      if (request === controller) {
        busy = false;
        request = null;
        draw();
        save();
      }
    }
  }

  stop.addEventListener('click', () => {
    cancel();
    draw();
    input.focus();
  });

  button.hidden = !desktop.matches;
  desktop.addEventListener('change', () => { button.hidden = !desktop.matches; if (button.hidden) toggle(false, false); });
  button.addEventListener('click', () => toggle(panel.hidden));
  panel.querySelector('[data-close]').addEventListener('click', () => toggle(false));
  panel.querySelector('[data-clear]').addEventListener('click', () => {
    cancel();
    turns = [];
    busy = false;
    status.textContent = input.value = '';
    draw();
    save();
    input.focus();
  });
  panel.querySelectorAll('[data-suggestion]').forEach(b => b.addEventListener('click', () => ask(b.firstChild.textContent.trim())));
  log.addEventListener('click', e => {
    if (e.target.closest('[data-follow]')) ask(turns.at(-1).suggestion);
    if (e.target.closest('[data-explain]')) ask(turns.at(-1).question, true);
  });
  form.addEventListener('submit', e => { e.preventDefault(); ask(input.value.trim()); });
  input.addEventListener('keydown', e => {
    if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); form.requestSubmit(); }
  });
  document.addEventListener('keydown', e => { if (e.key === 'Escape' && !panel.hidden) toggle(false); });
  document.addEventListener('submit', e => {
    if (e.target.matches('form[action="/logout"]')) {
      cancel();
      turns = [];
      toggle(false, false);
      draw();
    }
  });
  window.addEventListener('scroll', position, { passive: true });
  try {
    const prior = JSON.parse(sessionStorage.getItem(key));
    if (prior?.viewer === viewer) {
      turns = prior.turns.filter(t => t.answer).slice(-8);
      draw();
      toggle(prior.open, false);
    } else sessionStorage.removeItem(key);
  } catch { turns = []; draw(); }
}
