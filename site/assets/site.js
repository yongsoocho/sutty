// Runs in <head> so the saved language and theme apply before the first paint.
// Everything here is progressive: without it the page stays readable in English.
(() => {
  const root = document.documentElement;
  const store = {
    get(key) { try { return localStorage.getItem(key); } catch { return null; } },
    set(key, value) { try { localStorage.setItem(key, value); } catch { /* private mode */ } },
  };
  const all = (selector, scope = document) => [...scope.querySelectorAll(selector)];
  const t = (en, ko) => (root.lang === 'ko' ? ko : en);

  // English is the default. A shared ?lang=ko link wins over the saved choice.
  const asked = new URLSearchParams(location.search).get('lang');
  const lang = asked || store.get('sutty-lang');
  root.lang = lang === 'ko' ? 'ko' : 'en';

  // Windows is the default. iPads also say "Mac", but have a touch screen.
  const platform = navigator.userAgentData?.platform || navigator.platform || '';
  root.dataset.visitor = /^mac/i.test(platform) && navigator.maxTouchPoints < 2 ? 'mac' : 'win';

  // No data-theme attribute means "follow the browser". CSS falls back to light.
  const saved = store.get('sutty-theme');
  if (saved === 'light' || saved === 'dark') root.dataset.theme = saved;

  const redraw = [];

  function applyLanguage() {
    const { titleEn, titleKo } = document.body.dataset;
    document.title = t(titleEn, titleKo);
    for (const el of all('[data-label-ko]')) {
      el.dataset.labelEn ??= el.getAttribute('aria-label');
      el.setAttribute('aria-label', t(el.dataset.labelEn, el.dataset.labelKo));
    }
    for (const b of all('[data-set-lang]')) b.setAttribute('aria-pressed', b.dataset.setLang === root.lang);
    for (const b of all('.copy')) b.textContent = t('Copy', '복사');
    for (const draw of redraw) draw();
  }

  function applyTheme() {
    const now = root.dataset.theme || 'system';
    for (const b of all('[data-set-theme]')) b.setAttribute('aria-pressed', b.dataset.setTheme === now);
  }

  // Arrow keys move between tabs, as in the ARIA tabs pattern.
  function tabs(list, onSelect) {
    const items = all('[role=tab]', list);
    const select = (item, focus) => {
      for (const other of items) {
        const on = other === item;
        other.setAttribute('aria-selected', on);
        other.tabIndex = on ? 0 : -1;
      }
      if (focus) item.focus();
      onSelect(item);
    };
    for (const item of items) item.addEventListener('click', () => select(item));
    list.addEventListener('keydown', (event) => {
      const at = items.indexOf(document.activeElement);
      const next = { ArrowRight: at + 1, ArrowLeft: at - 1, Home: 0, End: items.length - 1 }[event.key];
      if (at < 0 || next === undefined) return;
      event.preventDefault();
      select(items[(next + items.length) % items.length], true);
    });
  }

  function copyButtons() {
    for (const block of all('.cmd')) {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'copy';
      button.setAttribute('aria-live', 'polite');
      button.addEventListener('click', async () => {
        const code = block.querySelector('code');
        try {
          await navigator.clipboard.writeText(code.textContent.trim());
          button.textContent = t('Copied', '복사됨');
        } catch {
          getSelection().selectAllChildren(code);
          button.textContent = t('Selected', '선택됨');
        }
        setTimeout(() => { button.textContent = t('Copy', '복사'); }, 1600);
      });
      block.append(button);
    }
  }

  // Mirrors the rules in src/sutty.Command: SuttyLaunchRequest, ExternalLaunch, TelnetLaunch.
  function builder(form) {
    const el = (name) => form.elements[name];
    const output = document.getElementById('command');
    const error = document.getElementById('error');
    const defaults = { ssh: '22', sftp: '22', telnet: '23' };
    let protocol = 'ssh';
    let place = 'powershell';

    function check() {
      const host = el('host').value.trim();
      const port = el('port').value.trim();
      const user = el('user').value.trim();
      const path = el('path').value.trim();
      const name = /^(?=.{1,253}$)[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)*$/i;
      const ipv6 = /^\[?[0-9a-f:.]*:[0-9a-f:.]*\]?$/i;
      const bad = {};
      if (!name.test(host) && !ipv6.test(host)) bad.host = t('Enter a host name or IP address, without spaces.', '호스트 이름이나 IP 주소를 공백 없이 입력하세요.');
      if (port && !(/^\d{1,5}$/.test(port) && +port >= 1 && +port <= 65535)) bad.port = t('Use a port from 1 to 65535.', '포트는 1에서 65535 사이로 입력하세요.');
      if (protocol !== 'telnet' && user && !/^[\w.\\-]{1,128}$/.test(user)) bad.user = t('Use letters, numbers, dots, dashes or underscores for the user.', '사용자 이름에는 영문, 숫자, 점, 하이픈, 밑줄을 사용하세요.');
      if (protocol === 'sftp' && (/\\/.test(path) || path.split('/').some((part) => part === '.' || part === '..'))) bad.path = t('Use a full folder path with forward slashes.', '슬래시(/)로 구분한 전체 폴더 경로를 입력하세요.');
      return { host, port, user, path, bad };
    }

    function draw() {
      const { host, port, user, path, bad } = check();
      for (const name of ['host', 'port', 'user', 'path']) el(name).setAttribute('aria-invalid', name in bad);
      for (const label of all('[data-for]', form)) label.hidden = !label.dataset.for.includes(protocol);
      el('port').placeholder = defaults[protocol];
      for (const view of all('[data-opens]')) view.hidden = view.dataset.opens !== protocol;
      for (const note of all('[data-place-note]')) note.hidden = note.dataset.placeNote !== place;
      error.textContent = Object.values(bad)[0] || '';
      output.parentElement.hidden = Boolean(error.textContent);
      if (error.textContent) return;

      const plain = host.replace(/^\[|\]$/g, '');
      const target = plain.includes(':') ? `[${plain}]` : plain;
      const login = user && protocol !== 'telnet' ? `${user}@${target}` : target;
      const other = port && +port !== +defaults[protocol] ? String(+port) : '';
      let args;
      if (protocol === 'sftp') {
        const folder = path.split('/').filter(Boolean).map(encodeURIComponent).join('/');
        args = `"sftp://${login}${other && `:${other}`}/${folder && `${folder}/`}"`;
      } else if (protocol === 'telnet') {
        args = `-telnet ${login}${other && ` ${other}`}`;
      } else {
        args = `-ssh ${login}${other && ` -P ${other}`}`;
      }
      const exe = '"C:\\Tools\\sutty\\sutty.exe"';
      output.textContent = {
        powershell: `.\\sutty.exe ${args}`,
        shortcut: `${exe} ${args}`,
        // A batch file reads % as a variable, so percent-encoded paths need %%.
        batch: `start "" /wait ${exe} ${args.replaceAll('%', '%%')}\necho %errorlevel%`,
      }[place];
    }

    tabs(form.querySelector('[data-tabs=protocol]'), (item) => { protocol = item.dataset.value; draw(); });
    tabs(document.querySelector('[data-tabs=place]'), (item) => { place = item.dataset.value; draw(); });
    form.addEventListener('input', draw);
    form.addEventListener('submit', (event) => event.preventDefault());
    redraw.push(draw);
  }

  // Every grey text below is what the app's own dictionary (autosuggest/commands.json)
  // offers for that input: [typed length from which it shows, full command].
  const examples = [
    { type: 'df', offers: [[2, 'df -h']],
      out: 'Filesystem  Size  Used Avail Use% Mounted on\n/dev/sda2    80G   31G   49G  39% /\n/dev/sdb1   500G  212G  288G  43% /data' },
    { type: 'kubectl get e', offers: [[2, 'kubectl '], [7, 'kubectl get pods'], [13, 'kubectl get events --sort-by=.lastTimestamp']],
      out: 'LAST SEEN  TYPE    REASON     OBJECT\n3m         Normal  Scheduled  pod/web-7d9f\n2m         Normal  Pulled     pod/web-7d9f\n2m         Normal  Started    pod/web-7d9f' },
    { type: 'ps -eo c', offers: [[2, 'ps -ef'], [6, 'ps -eo pid,ppid,cmd,%mem,%cpu --sort=-%cpu | head'], [8, 'ps -eo comm | sort | uniq -c | sort -rn | head -20']],
      out: '      8 nginx\n      4 php-fpm\n      2 sshd\n      1 systemd' },
  ];

  // Plays only while on screen. With reduced motion the still picture in the markup stays.
  function suggestDemo(app) {
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    const [typed, ghost, out] = ['typed', 'ghost', 'out'].map((name) => app.querySelector(`[data-${name}]`));
    const button = document.getElementById('suggest-pause');
    let visible = false;
    let paused = false;
    let resume = () => {};
    const wait = async (ms) => {
      await new Promise((done) => { setTimeout(done, ms); });
      while (paused || !visible) await new Promise((done) => { resume = done; });
    };
    const press = async (name) => {
      const keys = all(`[data-key=${name}]`);
      for (const key of keys) key.classList.add('down');
      await wait(260);
      for (const key of keys) key.classList.remove('down');
    };

    async function play() {
      for (let at = 0; ; at = (at + 1) % examples.length) {
        const { type, offers, out: result } = examples[at];
        typed.textContent = ghost.textContent = out.textContent = '';
        await wait(700);
        for (let n = 1; n <= type.length; n += 1) {
          typed.textContent = type.slice(0, n);
          const offer = offers.findLast(([from]) => from <= n);
          ghost.textContent = offer ? offer[1].slice(n) : '';
          await wait(130);
        }
        await wait(1100);
        const filled = document.createElement('span');
        filled.className = 'filled';
        filled.textContent = ghost.textContent;
        ghost.textContent = '';
        typed.append(filled);
        await press('accept');
        await wait(1300);
        filled.className = '';
        out.textContent = `\n${result}`;
        await press('enter');
        await wait(2400);
      }
    }

    button.hidden = false;
    button.addEventListener('click', () => {
      paused = !paused;
      button.toggleAttribute('data-paused', paused);
      resume();
    });
    new IntersectionObserver(([entry]) => {
      visible = entry.isIntersecting;
      resume();
    }, { threshold: 0.3 }).observe(app);
    wait(0).then(play);
  }

  function contents(toc) {
    const links = all('a', toc);
    const sections = links.map((link) => document.querySelector(link.hash));
    const mark = () => {
      let at = sections.findLastIndex((section) => section.getBoundingClientRect().top < 160);
      if (innerHeight + scrollY >= document.body.scrollHeight - 4) at = sections.length - 1;
      links.forEach((link, i) => (i === Math.max(at, 0) ? link.setAttribute('aria-current', 'true') : link.removeAttribute('aria-current')));
    };
    addEventListener('scroll', mark, { passive: true });
    mark();
  }

  document.addEventListener('DOMContentLoaded', () => {
    copyButtons();
    const scenes = document.querySelector('[data-tabs=scene]');
    if (scenes) {
      tabs(scenes, (item) => {
        for (const part of all('[data-scene]')) part.hidden = part.dataset.scene !== item.dataset.value;
        for (const icon of all('[data-on]')) icon.classList.toggle('on', icon.dataset.on === item.dataset.value);
      });
    }
    const form = document.getElementById('builder');
    if (form) builder(form);
    const demo = document.getElementById('suggest-demo');
    if (demo) suggestDemo(demo);
    const toc = document.querySelector('.toc');
    if (toc) contents(toc);

    for (const b of all('[data-set-lang]')) {
      b.addEventListener('click', () => {
        root.lang = b.dataset.setLang;
        store.set('sutty-lang', root.lang);
        // Drop ?lang= so a reload keeps the choice just made.
        if (asked) history.replaceState(null, '', location.pathname + location.hash);
        applyLanguage();
      });
    }
    for (const b of all('[data-set-theme]')) {
      b.addEventListener('click', () => {
        const value = b.dataset.setTheme;
        if (value === 'system') delete root.dataset.theme;
        else root.dataset.theme = value;
        store.set('sutty-theme', value);
        applyTheme();
      });
    }
    applyLanguage();
    applyTheme();
  });
})();
