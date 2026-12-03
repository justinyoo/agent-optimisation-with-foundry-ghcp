// Client behaviour for the workshop site. Every feature degrades to plain, readable HTML without JavaScript.

type Shell = 'bash' | 'powershell';

const root = document.documentElement;
const KEYS = { shell: 'workshop-shell', projector: 'workshop-projector', steps: 'workshop-steps-done' };

function read(key: string): string | null {
  try {
    return localStorage.getItem(key);
  } catch {
    return null;
  }
}

function write(key: string, value: string): void {
  try {
    localStorage.setItem(key, value);
  } catch {
    // Private browsing can refuse storage; the page still works for this visit.
  }
}

const announcer = document.querySelector<HTMLElement>('[data-announcer]');
function announce(message: string): void {
  if (!announcer) {
    return;
  }

  announcer.textContent = '';
  window.setTimeout(() => {
    announcer.textContent = message;
  }, 50);
}

/** Runs a change that moves content, then scrolls so the anchor stays where the reader saw it. */
function keepInPlace(anchor: Element | null, change: () => void): void {
  const before = anchor?.getBoundingClientRect().top;
  change();
  if (anchor && before !== undefined) {
    window.scrollBy(0, anchor.getBoundingClientRect().top - before);
  }
}

function stripHeight(): number {
  const strip = document.querySelector<HTMLElement>('.signs');
  return strip && getComputedStyle(strip).position === 'sticky' ? strip.offsetHeight : 0;
}

function headerOffset(): number {
  return stripHeight() + 32;
}

/** A section becomes "here" once its heading rises a third of the way up the page under the sign strip. */
function spyLine(): number {
  const strip = stripHeight();
  return strip + Math.max(32, (window.innerHeight - strip) / 3);
}

function currentIndex(elements: (HTMLElement | null)[], line = headerOffset()): number {
  let index = -1;
  elements.forEach((element, position) => {
    if (element && element.getBoundingClientRect().top <= line) {
      index = position;
    }
  });
  return index;
}

function hashTarget(): HTMLElement | null {
  try {
    return location.hash ? document.getElementById(decodeURIComponent(location.hash.slice(1))) : null;
  } catch {
    return null;
  }
}

/** The section the reader is in. A heading they just jumped to stays "here" while it sits near the top. */
function spyIndex(elements: (HTMLElement | null)[]): number {
  const line = spyLine();
  const index = currentIndex(elements, line);
  const target = hashTarget();
  const jumped = target ? elements.indexOf(target) : -1;
  if (target && jumped >= 0 && jumped < index) {
    const top = target.getBoundingClientRect().top;
    if (top >= stripHeight() - 2 && top <= line) {
      return jumped;
    }
  }

  return index;
}

/** The block under the header that the reader is looking at, outside the sticky route. */
function topAnchor(): Element | null {
  const line = headerOffset() - 16;
  let best: Element | null = null;
  let bestTop = -Infinity;
  for (const block of document.querySelectorAll('main :is(h1, h2, h3, h4, p, li, pre, tr, blockquote, .alert, .step-head)')) {
    if (block.closest('.route')) {
      continue;
    }

    const { top, bottom } = block.getBoundingClientRect();
    if (bottom <= line) {
      continue;
    }

    if (top > line) {
      return best ?? block;
    }

    if (top > bestTop) {
      best = block;
      bestTop = top;
    }
  }

  return best;
}

// ── The page signs: when they scroll sideways, show the current page's sign ──
const signRow = document.querySelector<HTMLElement>('.sign-nav');
const currentSign = signRow?.querySelector<HTMLElement>('[aria-current="page"]');
function showCurrentSign(): void {
  if (!signRow || !currentSign || signRow.scrollWidth <= signRow.clientWidth) {
    return;
  }

  // Scrolls only the row, never the page, so a link to a section still lands where it should.
  const row = signRow.getBoundingClientRect();
  const sign = currentSign.getBoundingClientRect();
  if (sign.right > row.right) {
    signRow.scrollLeft += sign.right - row.right;
  } else if (sign.left < row.left) {
    signRow.scrollLeft -= row.left - sign.left;
  }
}

showCurrentSign();
window.addEventListener('resize', showCurrentSign, { passive: true });

// ── Shell tabs ───────────────────────────────────────────
function applyShell(shell: Shell): void {
  root.dataset.shell = shell;
  for (const tab of document.querySelectorAll<HTMLButtonElement>('.code-tab')) {
    const selected = tab.dataset.shell === shell;
    tab.setAttribute('aria-selected', String(selected));
    tab.tabIndex = selected ? 0 : -1;
  }
}

function setShell(shell: Shell, anchor: Element | null): void {
  keepInPlace(anchor, () => applyShell(shell));
  write(KEYS.shell, shell);
}

applyShell(root.dataset.shell === 'powershell' ? 'powershell' : 'bash');

document.addEventListener('keydown', (event) => {
  const tab = (event.target as Element).closest?.<HTMLButtonElement>('.code-tab');
  if (!tab) {
    return;
  }

  const tabs = [...tab.parentElement!.querySelectorAll<HTMLButtonElement>('.code-tab')];
  const index = tabs.indexOf(tab);
  const next =
    event.key === 'ArrowRight' ? tabs[(index + 1) % tabs.length] :
    event.key === 'ArrowLeft' ? tabs[(index - 1 + tabs.length) % tabs.length] :
    event.key === 'Home' ? tabs[0] :
    event.key === 'End' ? tabs[tabs.length - 1] :
    undefined;
  if (next) {
    event.preventDefault();
    setShell(next.dataset.shell as Shell, next);
    next.focus();
  }
});

// ── Copy buttons ─────────────────────────────────────────
async function copyText(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.append(area);
    area.select();
    const copied = document.execCommand('copy');
    area.remove();
    return copied;
  }
}

async function onCopy(button: HTMLButtonElement): Promise<void> {
  const block = button.closest('.code-block');
  const text = button.dataset.copy ?? block?.querySelector('pre code')?.textContent ?? '';
  if (!text || !(await copyText(text.replace(/\n$/, '')))) {
    return;
  }

  const label = button.querySelector<HTMLElement>('.btn-label');
  const original = label?.textContent ?? '';
  const copied = button.dataset.copied ?? 'Copied';
  button.classList.add('is-copied');
  if (label) {
    label.textContent = copied;
  }

  announce(copied);
  window.setTimeout(() => {
    button.classList.remove('is-copied');
    if (label) {
      label.textContent = original;
    }
  }, 1600);
}

// ── Step checklist ───────────────────────────────────────
function loadSteps(): Set<string> {
  try {
    const value: unknown = JSON.parse(read(KEYS.steps) ?? '[]');
    return new Set(Array.isArray(value) ? value.map(String) : []);
  } catch {
    return new Set();
  }
}

let doneSteps = loadSteps();

function renderSteps(): void {
  const buttons = [...document.querySelectorAll<HTMLButtonElement>('.step-check')];
  for (const button of buttons) {
    const done = doneSteps.has(button.dataset.step ?? '');
    button.setAttribute('aria-pressed', String(done));
    button.closest('.step-head')?.classList.toggle('is-done', done);
  }

  for (const item of document.querySelectorAll<HTMLElement>('.toc-item[data-step]')) {
    item.classList.toggle('is-done', doneSteps.has(item.dataset.step ?? ''));
  }

  const progress = document.querySelector<HTMLElement>('[data-progress]');
  const text = progress?.querySelector<HTMLElement>('[data-progress-text]');
  if (progress && text) {
    const done = buttons.filter((button) => doneSteps.has(button.dataset.step ?? '')).length;
    text.textContent = (progress.dataset.format ?? '').replace('{done}', String(done)).replace('{total}', progress.dataset.total ?? '0');
    progress.hidden = false;
  }
}

function toggleStep(button: HTMLButtonElement): void {
  const step = button.dataset.step;
  if (!step) {
    return;
  }

  if (doneSteps.has(step)) {
    doneSteps.delete(step);
  } else {
    doneSteps.add(step);
  }

  write(KEYS.steps, JSON.stringify([...doneSteps]));
  renderSteps();
}

renderSteps();
window.addEventListener('storage', (event) => {
  if (event.key === KEYS.steps) {
    doneSteps = loadSteps();
    renderSteps();
  }
});

// ── Projector mode ───────────────────────────────────────
const projectorButtons = document.querySelectorAll<HTMLButtonElement>('[data-action="projector"]');
function applyProjector(on: boolean): void {
  root.classList.toggle('is-presenting', on);
  for (const button of projectorButtons) {
    button.setAttribute('aria-pressed', String(on));
  }
}

applyProjector(root.classList.contains('is-presenting'));

// ── The route: where the reader is ───────────────────────
const routeItems = [...document.querySelectorAll<HTMLElement>('.toc-item[data-target]')];
const routeTargets = routeItems.map((item) => document.getElementById(item.dataset.target ?? ''));
const routePanel = document.querySelector<HTMLElement>('[data-route]');
const here = document.querySelector<HTMLElement>('[data-here]');
let activeItem = -2;

function updateRoute(): void {
  if (!routeItems.length) {
    return;
  }

  const atBottom = window.innerHeight + window.scrollY >= document.documentElement.scrollHeight - 2;
  const index = atBottom ? routeItems.length - 1 : Math.max(spyIndex(routeTargets), 0);
  if (index === activeItem) {
    return;
  }

  activeItem = index;
  routeItems.forEach((item, position) => {
    item.classList.toggle('is-passed', position < index);
    item.classList.toggle('is-active', position === index);
    const link = item.querySelector('a');
    if (position === index) {
      link?.setAttribute('aria-current', 'location');
    } else {
      link?.removeAttribute('aria-current');
    }
  });

  const active = routeItems[index];
  if (here) {
    here.textContent = active.dataset.label ?? '';
  }

  if (routePanel && routePanel.scrollHeight > routePanel.clientHeight && getComputedStyle(routePanel).position === 'sticky') {
    const box = active.getBoundingClientRect();
    const frame = routePanel.getBoundingClientRect();
    if (box.top < frame.top + 40 || box.bottom > frame.bottom - 40) {
      routePanel.scrollTop += box.top - frame.top - frame.height / 3;
    }
  }
}

let scheduled = false;
function scheduleRoute(): void {
  if (!scheduled) {
    scheduled = true;
    requestAnimationFrame(() => {
      scheduled = false;
      updateRoute();
    });
  }
}

window.addEventListener('scroll', scheduleRoute, { passive: true });
window.addEventListener('resize', scheduleRoute, { passive: true });
updateRoute();

// ── The route sheet on narrow screens ────────────────────
const routeOpener = document.querySelector<HTMLButtonElement>('[data-action="open-route"]');

/** Scrolls the sheet so the active station sits a third of the way down, with a whole row under the head. */
function showActiveStation(panel: HTMLElement, link: HTMLElement): void {
  const head = panel.querySelector<HTMLElement>('.route-head');
  const headHeight = head && getComputedStyle(head).position === 'sticky' ? head.offsetHeight : 0;
  const frameTop = panel.getBoundingClientRect().top;
  const contentTop = (element: Element) => element.getBoundingClientRect().top - frameTop + panel.scrollTop;
  const wanted = contentTop(link) - headHeight - (panel.clientHeight - headHeight) / 3;
  const rows = [...panel.querySelectorAll('.toc-item')].map(contentTop);
  const firstRow = rows.filter((top) => top - headHeight - 12 <= wanted).pop();
  panel.scrollTop = firstRow === undefined || firstRow === rows[0] ? 0 : firstRow - headHeight - 12;
}

function setRouteOpen(open: boolean, returnFocus = true): void {
  document.body.classList.toggle('route-open', open);
  if (routeOpener) {
    routeOpener.setAttribute('aria-expanded', String(open));
    routeOpener.textContent = (open ? routeOpener.dataset.closeLabel : routeOpener.dataset.openLabel) ?? routeOpener.textContent;
  }

  if (open) {
    requestAnimationFrame(() => {
      const link =
        routePanel?.querySelector<HTMLElement>('.toc-item.is-active .toc-link') ?? routePanel?.querySelector<HTMLElement>('.toc-link');
      link?.focus({ preventScroll: true });
      if (routePanel && link) {
        showActiveStation(routePanel, link);
      }
    });
  } else if (returnFocus) {
    routeOpener?.focus({ preventScroll: true });
  }
}

document.addEventListener('keydown', (event) => {
  if (event.key === 'Escape' && document.body.classList.contains('route-open')) {
    setRouteOpen(false);
  }
});

// ── Language: the same section in the other language ─────
const languageSelect = document.querySelector<HTMLSelectElement>('[data-lang-select]');
languageSelect?.addEventListener('change', () => {
  const current: string[] = JSON.parse(languageSelect.dataset.current ?? '[]');
  const other: string[] = JSON.parse(languageSelect.dataset.other ?? '[]');
  const index = spyIndex(current.map((id) => document.getElementById(id)));
  const hash = index >= 0 && other[index] ? `#${other[index]}` : '';
  window.location.href = `${languageSelect.value}${hash}`;
});

// ── One click handler for every control ──────────────────
document.addEventListener('click', (event) => {
  const target = event.target as Element;
  const tab = target.closest<HTMLButtonElement>('.code-tab');
  if (tab) {
    setShell(tab.dataset.shell as Shell, tab);
    return;
  }

  const copy = target.closest<HTMLButtonElement>('.copy-btn');
  if (copy) {
    void onCopy(copy);
    return;
  }

  const step = target.closest<HTMLButtonElement>('.step-check');
  if (step) {
    toggleStep(step);
    return;
  }

  const action = target.closest<HTMLElement>('[data-action]')?.dataset.action;
  if (action === 'projector') {
    keepInPlace(topAnchor(), () => applyProjector(!root.classList.contains('is-presenting')));
    write(KEYS.projector, root.classList.contains('is-presenting') ? '1' : '0');
    return;
  }

  if (action === 'open-route') {
    setRouteOpen(!document.body.classList.contains('route-open'));
    return;
  }

  if (action === 'close-route') {
    setRouteOpen(false);
    return;
  }

  if (target.closest('.toc-link') && document.body.classList.contains('route-open')) {
    setRouteOpen(false, false);
  }
});
