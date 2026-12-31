import { post } from '../core/http.js';

const button = document.querySelector('#ask-riseup');
const panel = document.querySelector('#rise-guide');
if (button && panel) setup();

function setup() {
  // Below this width the panel covers most of the page, as in razor.css.
  const wide = matchMedia('(min-width: 901px)');
  const form = panel.querySelector('form');
  const input = form.querySelector('textarea');
  const log = panel.querySelector('[role=log]');
  const status = panel.querySelector('[role=status]');
  const dots = panel.querySelector('.guide-typing');
  const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
  const stop = panel.querySelector('[data-stop]');
  const welcome = panel.querySelector('.guide-welcome');
  const body = panel.querySelector('.guide-body');
  const close = panel.querySelector('[data-close]');
  const viewer = panel.dataset.viewer;
  // Set when a cloud AI writes the answers. Without it nothing typed here leaves the RiseUp server.
  const cloud = panel.dataset.cloud === 'true';
  const key = 'riseup-guide';
  let turns = [], busy = false, request = null;

  function save() {
    try {
      sessionStorage.setItem(key, JSON.stringify({ viewer, open: !panel.hidden && wide.matches, turns: turns.slice(-8) }));
    } catch { /* Private browsing can block storage. */ }
  }
  function position() {
    if (panel.hidden) return;
    panel.style.setProperty('--guide-top', Math.max(8, Math.ceil(button.closest('.tb').getBoundingClientRect().bottom + 10)) + 'px');
    // An on-screen keyboard shrinks only the visual viewport, so CSS units alone would leave the question field behind it.
    const view = window.visualViewport;
    const typing = !!view && !wide.matches && view.scale === 1 && view.height < innerHeight - 120;
    panel.classList.toggle('typing', typing);
    panel.style.setProperty('--guide-view', typing ? Math.floor(view.height) + 'px' : '100dvh');
  }
  function toggle(open, focus = true) {
    panel.hidden = !open;
    button.setAttribute('aria-expanded', String(!panel.hidden));
    position();
    // On a phone, focusing the field would open the keyboard over the suggestions.
    if (focus) (panel.hidden ? button : wide.matches ? input : close).focus({ preventScroll: true });
    body.scrollTop = body.scrollHeight;
    save();
  }
  function node(tag, content, css) {
    const item = document.createElement(tag);
    item.textContent = content;
    if (css) item.className = css;
    return item;
  }
  let typingTimer;
  function showTyping(visible) {
    dots.hidden = !visible;
    status.classList.toggle('sr', visible);
  }
  function draw() {
    welcome.hidden = !!turns.length;
    log.replaceChildren();
    for (const turn of turns) {
      const { question, answer, links, canExplain } = turn;
      log.append(node('p', question, 'guide-question'));
      if (!answer) continue;
      log.append(node('span', turn.written ? 'RiseUp guide · written by AI' : turn.generated ? 'RiseUp guide · chosen by AI' : 'RiseUp guide', 'guide-source'), node('p', answer));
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
      if (!request && canExplain && turn === turns.at(-1)) {
        const explain = node('button', turn.topic === 'clarify' ? 'Find with AI' : 'Not what you meant? Look again with AI');
        explain.type = 'button';
        explain.dataset.explain = '';
        explain.disabled = busy;
        log.append(explain);
      }
    }
    if (!request) {
      clearTimeout(typingTimer);
      showTyping(false);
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
    turns = turns.filter(t => t.answer);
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
    // The cloud needs the recent exchanges to follow the conversation. The server keeps no chat.
    const history = turns.slice(0, -1).filter(t => t.answer).slice(-4)
      .map(t => ({ question: t.question.slice(0, 500), answer: t.answer.slice(0, 800) }));
    // Briefly show the dots for instant answers. Network time counts toward this once per question.
    const showUntil = performance.now() + 420;
    clearTimeout(typingTimer);
    showTyping(!reducedMotion.matches);
    if (!reducedMotion.matches) typingTimer = setTimeout(() => showTyping(false), 1600);
    async function send(quick, write = false) {
      const result = await post('/assistant/ask', { ...payload, quick, choose: explain, ...(write && { write, history }) }, controller.signal);
      const remaining = showUntil - performance.now();
      if (result.ok && remaining > 0 && !reducedMotion.matches) {
        await new Promise(resolve => setTimeout(resolve, remaining));
      }
      if (request !== controller || !result.ok) throw new Error();
      Object.assign(turn, result.value);
    }
    try {
      if (!explain) {
        // Writing takes a few seconds, so it can be stopped or replaced by another question.
        busy = !cloud;
        status.textContent = cloud ? 'Writing an answer…' : 'Finding an answer…';
        draw();
        await send(true, cloud);
        status.textContent = turn.backup ? 'The cloud AI could not answer this one, so this is the standard guide.' : '';
        save();
        if (!turn.autoExplain) return;
      }
      // The initial answer stays available while local inference runs. A new question cancels it.
      busy = false;
      status.textContent = 'Looking for the best guide with local AI…';
      draw();
      await send(false);
      status.textContent = explain && !turn.generated ? 'No better guide was found.' : '';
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
    const waiting = turns.at(-1);
    cancel();
    if (waiting && !waiting.answer && !input.value) input.value = waiting.question;
    draw();
    input.focus();
  });

  button.hidden = false;
  wide.addEventListener('change', () => { position(); save(); });
  window.visualViewport?.addEventListener('resize', position);
  button.addEventListener('click', () => toggle(panel.hidden));
  close.addEventListener('click', () => toggle(false));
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
    // The link may only move within this page, which the panel would still cover on a phone.
    if (e.target.closest('a') && !wide.matches) toggle(false, false);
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
      // Where the panel covers the page, a link in an answer should show the page it opened.
      toggle(prior.open && wide.matches, false);
    } else sessionStorage.removeItem(key);
  } catch { turns = []; draw(); }
}
