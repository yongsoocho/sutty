'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const { test } = require('node:test');
let chromium;
try { ({ chromium } = require('playwright')); } catch { /* Optional browser runtime. */ }

function contrastRatio(first, second) {
  const luminance = color => {
    const channels = color.startsWith('#')
      ? [1, 3, 5].map(offset => parseInt(color.slice(offset, offset + 2), 16))
      : color.match(/\d+/g).slice(0, 3).map(Number);
    const linear = channels.map(value => {
      const channel = value / 255;
      return channel <= 0.04045 ? channel / 12.92 : Math.pow((channel + 0.055) / 1.055, 2.4);
    });
    return linear[0] * 0.2126 + linear[1] * 0.7152 + linear[2] * 0.0722;
  };
  const a = luminance(first);
  const b = luminance(second);
  return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
}

async function fixture() {
  const browser = await chromium.launch({
    headless: true,
    ...(process.platform === 'win32' ? { channel: 'msedge' } : {})
  });
  const page = await browser.newPage({ viewport: { width: 900, height: 600 } });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.addInitScript(() => {
    const state = window.__suttyTest = { messages: [], hostMessage: null, terminal: null };
    window.chrome = window.chrome || {};
    window.chrome.webview = {
      postMessage(message) { state.messages.push(message); },
      addEventListener(name, callback) { if (name === 'message') state.hostMessage = callback; }
    };
    let constructor;
    Object.defineProperty(window, 'Terminal', {
      configurable: true,
      get() { return constructor; },
      set(value) {
        constructor = new Proxy(value, {
          construct(target, args) {
            const terminal = Reflect.construct(target, args);
            state.terminal = terminal;
            return terminal;
          }
        });
      }
    });
  });
  await page.goto(pathToFileURL(path.resolve(
    __dirname, '../../src/sutty.UI/Assets/Terminal/index.html')).href);
  await page.waitForFunction(() => window.__suttyTest.messages.some(message => message.type === 'ready'));
  await page.waitForFunction(() => window.__suttyTest.messages.some(message => message.type === 'resize'));
  // Size the actual browser viewport to the native capture's 80x24 cells, so a
  // later production fit cannot silently reflow it back to another column count.
  const viewport = await page.evaluate(() => {
    const terminal = window.__suttyTest.terminal;
    const cell = terminal._core._renderService.dimensions.css.cell;
    return {
      width: Math.ceil(innerWidth + (80 - terminal.cols) * cell.width),
      height: Math.ceil(innerHeight + (24 - terminal.rows) * cell.height)
    };
  });
  await page.setViewportSize(viewport);
  await page.waitForFunction(() => window.__suttyTest.terminal.cols === 80 &&
    window.__suttyTest.terminal.rows === 24);
  let id = 0;
  const send = message => page.evaluate(message =>
    window.__suttyTest.hostMessage({ data: { version: 1, ...message } }), message);
  const write = async data => {
    const writeId = ++id;
    await send({ type: 'write', id: writeId, data: Buffer.from(data).toString('base64') });
    await page.waitForFunction(id => window.__suttyTest.messages.some(
      message => message.type === 'writeComplete' && message.id === id), writeId);
    return writeId;
  };
  const input = data => page.evaluate(data => window.__suttyTest.terminal.input(data, true), data);
  const copy = async () => {
    const copyId = ++id;
    await send({ type: 'copyScreen', id: copyId });
    await page.waitForFunction(id => window.__suttyTest.messages.some(
      message => message.type === 'outputCopyEnd' && message.id === id), copyId);
    return page.evaluate(id => window.__suttyTest.messages.filter(
      message => message.type === 'outputCopyChunk' && message.id === id)
      .map(message => message.text).join(''), copyId);
  };
  const close = async () => {
    const bridgeErrors = await page.evaluate(() => window.__suttyTest.messages
      .filter(message => message.type === 'error').map(message => message.text));
    await browser.close();
    assert.deepEqual(errors, [], 'browser script errors');
    assert.deepEqual(bridgeErrors, [], 'production bridge errors');
  };
  return { page, send, write, input, copy, close };
}

test('inline suggestions only accept a visible suffix once and preserve Enter order', { skip: !chromium }, async () => {
  const f = await fixture();
  const keys = f.page.keyboard;
  const ghost = f.page.locator('.sutty-ghost');
  const frames = () => f.page.evaluate(() => new Promise(resolve =>
    requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
  const sent = () => f.page.evaluate(() => window.__suttyTest.messages.splice(0)
    .filter(m => ['input', 'acceptSuggestion', 'moveKey'].includes(m.type))
    .map(m => [m.type, m.data, m.id]));
  const type = async text => { await keys.type(text); await f.write(text); await frames(); };
  const prompt = 'root@server:/home# ';
  try {
    await f.send({ type: 'suggestions', id: 7, text: 'unix', number: 1, action: 'Ctrl+Semicolon' });
    await f.send({ type: 'focus' });
    await f.write(prompt);
    await type('d');
    assert.equal(await ghost.count(), 0);
    await type('f');
    assert.deepEqual(await ghost.allTextContents(), [' -h']);
    assert.equal((await f.copy()).trim(), prompt + 'df');
    assert.deepEqual(await sent(), [['input', 'd', undefined], ['input', 'f', undefined]]);
    await keys.down('Control');
    await keys.down('Semicolon');
    await keys.down('Semicolon');
    await keys.up('Semicolon');
    await keys.up('Control');
    assert.equal(await ghost.count(), 0);
    await keys.press('Enter');
    assert.deepEqual(await sent(), [['acceptSuggestion', ' -h', 7], ['input', '\r', undefined]]);
    await f.write(' -h\r\nroot@server:/var/log# ');
    assert.equal(await ghost.count(), 0);
    await type('ls');
    assert.deepEqual(await ghost.allTextContents(), [' -al']);
    await type('b');
    assert.deepEqual(await ghost.allTextContents(), ['lk']);
    await keys.press('Enter');
    assert.deepEqual((await sent()).map(m => m[1]), ['l', 's', 'b', '\r']);
    await f.write('\r\n' + prompt);
    await keys.type('lsb');
    await f.write('ls');
    await frames();
    assert.equal(await ghost.count(), 0, 'still waiting for the third cell');
    await f.write('b');
    await frames();
    assert.deepEqual(await ghost.allTextContents(), ['lk']);
    await keys.press('Backspace');
    assert.equal(await ghost.count(), 0);
    await f.write('\b \b');
    await frames();
    assert.deepEqual(await ghost.allTextContents(), [' -al']);
    await keys.press('Tab');
    assert.equal(await ghost.count(), 0);
    assert.deepEqual((await sent()).map(m => m[1]), ['l', 's', 'b', '\x7f', '\t']);
  } finally { await f.close(); }
});

test('inline suggestions continue short commands and pipelines only after new input and full echo', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const keys = f.page.keyboard;
    const ghost = f.page.locator('.sutty-ghost');
    const expectGhost = async text => {
      await f.page.evaluate(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r))));
      assert.deepEqual(await ghost.allTextContents(), text ? [text] : []);
    };
    const accepts = () => f.page.evaluate(() => window.__suttyTest.messages.splice(0)
      .filter(m => m.type === 'acceptSuggestion' || (m.type === 'input' && m.data === '\r')).map(m => m.data));
    await f.send({ type: 'suggestions', id: 7, text: 'unix', number: 1, action: 'Ctrl+Semicolon' });
    await f.send({ type: 'focus' });
    for (const [prefix, first, next, second] of [
      ['git l', 'og --oneline', ' ', '-20'],
      ['mp', 'stat -P ALL', ' ', '1 3'],
      ['journalctl -n', ' 100', ' | gr', 'ep '],
      ['ps -ef | grep nginx | wc', ' -l', ' | gr', 'ep '],
      ['ps -ef | grep nginx | so', 'rt -rn', ' | un', 'iq -c']
    ]) {
      await f.write('\r\nuser@host:~$ ');
      await keys.type(prefix);
      await f.write(prefix);
      await expectGhost(first);
      await keys.press('Control+Semicolon');
      if (prefix === 'git l') {
        await f.write(first);
        await expectGhost(null);
        await keys.type(next);
        await f.write(next);
      } else {
        // The next keystrokes may reach the server before the accepted text is echoed.
        await keys.type(next);
        await f.write(first.slice(0, next.length));
        await expectGhost(null);
        await f.write(first.slice(next.length) + next);
      }
      await expectGhost(second);
      await keys.press('Control+Semicolon');
      assert.deepEqual(await accepts(), [first, second]);
      await keys.press('Enter');
      await f.write(second);
      assert.deepEqual(await accepts(), ['\r']);
    }
  } finally { await f.close(); }
});

test('inline suggestions ignore stale edits and same-row redraws until a fresh prompt', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const keys = f.page.keyboard;
    const prompt = 'user@host:~$ ';
    const configure = text => f.send({ type: 'suggestions', id: 7, text, number: 1, action: 'Ctrl+Semicolon' });
    const ghost = f.page.locator('.sutty-ghost');
    const echo = async text => {
      await f.write(text);
      await f.page.evaluate(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r))));
    };
    const accepts = () => f.page.evaluate(() => window.__suttyTest.messages.splice(0)
      .filter(m => m.type === 'acceptSuggestion').map(m => m.data));
    await configure('unix');
    await f.send({ type: 'focus' });
    await f.write(prompt);
    await keys.type('df');
    await echo('df');
    await keys.press('Control+Semicolon');
    assert.deepEqual(await accepts(), [' -h']);
    await keys.type('x');
    await echo(' ');
    assert.equal(await ghost.count(), 0);
    await keys.press('Control+Semicolon');
    assert.deepEqual(await accepts(), []);
    await echo('-hx');
    await keys.press('Enter');
    await f.write('\r\n' + prompt);
    await keys.type('lsb');
    await echo('lsb');
    await keys.press('Tab');
    await keys.type('xyz');
    await echo('lk ');
    assert.equal(await ghost.count(), 0);
    await keys.press('Control+Semicolon');
    assert.deepEqual(await accepts(), []);
    await echo('xyz');
    await keys.press('Enter');
    for (const edit of ['paste', 'off', 'Tab', 'Shift+Tab', 'ArrowUp', 'composition']) {
      await f.write('\r\n' + prompt);
      if (edit === 'paste') {
        await f.send({ type: 'paste', text: 'df' });
      } else if (edit === 'off') {
        await configure(null);
        await keys.type('df');
        await configure('unix');
      } else if (edit === 'composition') {
        await f.page.evaluate(() => {
          const target = window.__suttyTest.terminal.textarea;
          for (const type of ['compositionstart', 'compositionend']) {
            target.dispatchEvent(new CompositionEvent(type, { bubbles: true, data: '한' }));
          }
        });
      } else {
        await keys.press(edit);
      }
      // An empty redraw in the same row can precede the delayed text.
      await f.write('\r\x1b[K' + prompt);
      await keys.type('xx');
      await echo('df');
      assert.equal(await ghost.count(), 0, edit);
      await keys.press('Control+Semicolon');
      assert.deepEqual(await accepts(), [], edit);
      await echo('xx');
      const pipeline = 'ps aux | gr';
      await f.write('\r\x1b[K' + prompt);
      await keys.type(pipeline);
      await echo(pipeline);
      assert.equal(await ghost.count(), 0, edit);
      await keys.press('Control+c');
      await f.write('\r\x1b[K' + prompt);
      await keys.type(pipeline);
      await echo(pipeline);
      assert.deepEqual(await ghost.allTextContents(), ['ep '], edit);
      await keys.press('Enter');
    }
  } finally { await f.close(); }
});

for (const [edit, typed, echo] of [
  ['Backspace', 'sb', '\b \bsb'],
  ['Control+u', 'df', '\r\x1b[Kuser@host:~$ df']
]) {
  test(`inline suggestions ignore delayed output after ${edit} until the next prompt`, { skip: !chromium }, async () => {
    const f = await fixture();
    try {
      const keys = f.page.keyboard;
      const ghost = f.page.locator('.sutty-ghost');
      const frames = () => f.page.evaluate(() => new Promise(resolve =>
        requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
      const accepts = () => f.page.evaluate(() => window.__suttyTest.messages
        .filter(m => m.type === 'acceptSuggestion').map(m => m.data));
      await f.send({ type: 'suggestions', id: 7, text: 'unix', number: 1, action: 'Ctrl+Semicolon' });
      await f.send({ type: 'focus' });
      await f.page.evaluate(() => {
        window.passed = 0;
        window.__suttyTest.terminal.textarea.addEventListener('keydown', e => {
          if (e.code === 'Semicolon' && e.ctrlKey) window.passed++;
        }, true);
      });
      await f.write('user@host:~$ ');
      await keys.type('ls');
      await keys.press(edit);
      await keys.type(typed);
      await f.write('ls');
      await frames();
      const stale = await ghost.allTextContents();
      await keys.press('Control+Semicolon');
      assert.deepEqual({ stale, accepted: await accepts(), passed: await f.page.evaluate(() => window.passed) },
        { stale: [], accepted: [], passed: 1 });
      await f.write(echo);
      await frames();
      assert.equal(await ghost.count(), 0);

      await keys.press('Enter');
      await f.write('\r\nuser@host:/tmp$ ');
      await keys.type('df');
      await f.write('df');
      await frames();
      assert.deepEqual(await ghost.allTextContents(), [' -h']);
      await keys.press('Control+Semicolon');
      assert.deepEqual(await accepts(), [' -h']);
    } finally { await f.close(); }
  });
}

test('inline suggestions respect prompt identity, local shells and visible space', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const keys = f.page.keyboard;
    const ghost = f.page.locator('.sutty-ghost');
    await f.send({ type: 'focus' });
    const check = async (prompt, input, expected, redraw = input) => {
      await f.write('\r\n' + prompt);
      await keys.type(input);
      await f.write(redraw);
      await f.page.evaluate(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(() => r()))));
      assert.deepEqual(await ghost.allTextContents(), expected ? [expected] : [], prompt);
      await keys.press('Escape');
      assert.equal(await ghost.count(), 0);
    };
    for (const [shell, prompt, input, suffix] of [
      ['powershell', 'PS C:\\작업 폴더> ', 'ge', 't-ChildItem'],
      ['cmd', 'D:\\work>', 'IP', 'config'],
      ['unix', '[root@server log]# ', 'df', ' -h'],
      ['unix', 'host:/home/me $ ', 'df', ' -h'],
      ['unix', 'user@host ~ % ', 'df', ' -h'],
      ['unix', '\x1b[32muser@server:~$ \x1b[m', 'df', ' -h']
    ]) {
      await f.send({ type: 'reset' });
      await f.send({ type: 'suggestions', id: 3, number: 1, text: shell, action: 'Ctrl+Semicolon' });
      await check(prompt, input, suffix);
    }
    for (const prompt of ['root@server:~# ', 'user@other:~$ ', 'SQL> ', 'postgres=# ', 'Password: ',
      'OTP: ', '127.0.0.1:6379> ', '>>> ', '$ ', 'user@server:~/src (main)$ ']) {
      await check(prompt, 'df', null);
    }
    await check('user@server:/tmp$ ', 'df', ' -h');
    await check('user@server:~$ ', 'df', null, 'df -g\x1b[3D');
    await check('user@server:~$ ', 'df', null, '\x1b[8mdf\x1b[0m');
    await check('user@server:/' + 'x'.repeat(61) + '$ ', 'df', null);
    await f.write('\x1b[?1049h');
    await check('user@server:~$ ', 'df', null);
    await f.write('\x1b[?1049l\x1b[?1000h');
    await check('user@server:~$ ', 'df', null);
    await f.write('\x1b[?1000l');
    await check('user@server:~$ ', 'sudo df', ' -h');
    await f.send({ type: 'suggestions', id: 4, number: 1, text: 'powershell', action: 'Ctrl+Semicolon' });
    await f.write('\r\nPS C:\\work> ');
    await keys.type('d');
    await f.write('dir\x1b[2D');
    assert.equal(await ghost.count(), 0);
    await keys.type('r');
    await f.write('\x1b[?25l');
    await f.write('r\x1b[K');
    assert.equal(await ghost.count(), 0);
    await f.write('\x1b[?25h');
    assert.deepEqual(await ghost.allTextContents(), ['iverquery']);
  } finally { await f.close(); }
});

test('inline suggestions discard stale, hidden, pasted and unfocused input and honor rebinding', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const keys = f.page.keyboard;
    const ghost = f.page.locator('.sutty-ghost');
    const configure = (number = 1, text = 'unix', action = 'Ctrl+Semicolon') =>
      f.send({ type: 'suggestions', id: 8, text, number, action });
    const frames = () => f.page.evaluate(() => new Promise(resolve =>
      requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
    const prompt = '\r\nuser@host:~$ ';
    const candidate = async () => {
      await f.write(prompt);
      await keys.type('df');
      await f.write('df');
      await frames();
      assert.deepEqual(await ghost.allTextContents(), [' -h']);
    };
    const accepts = () => f.page.evaluate(() =>
      window.__suttyTest.messages.filter(m => m.type === 'acceptSuggestion').map(m => m.data));
    // Observe whether the key reaches the existing terminal path, before xterm handles it.
    await f.page.evaluate(() => {
      window.passed = 0;
      window.__suttyTest.terminal.textarea.addEventListener('keydown', e => {
        if (e.code === 'Semicolon' && e.ctrlKey) window.passed++;
      }, true);
    });
    await f.send({ type: 'focus' });
    await configure();
    await keys.press('Control+Semicolon');
    assert.equal(await f.page.evaluate(() => window.passed), 1);
    await candidate();
    await f.page.evaluate(() => { document.querySelector('.sutty-ghost').style.visibility = 'hidden'; });
    await keys.press('Control+Semicolon');
    assert.equal(await f.page.evaluate(() => window.passed), 2);
    await candidate();
    await keys.type('x');
    await keys.press('Control+Semicolon');
    await f.write('x');
    await candidate();
    await f.write('\x1b[D');
    await keys.press('Control+Semicolon');
    await candidate();
    await configure(0);
    await configure();
    await keys.press('Control+Semicolon');
    await candidate();
    await configure(1, null);
    await keys.press('Control+Semicolon');
    await configure();
    await f.write(prompt);
    await f.send({ type: 'paste', text: 'df' });
    await f.write('df');
    assert.equal(await ghost.count(), 0);
    await candidate();
    await f.page.evaluate(() => window.__suttyTest.terminal.blur());
    await f.send({ type: 'focus' });
    await keys.press('Control+Semicolon');
    await candidate();
    await f.page.evaluate(() => window.__suttyTest.terminal.select(0, 0, 2));
    await keys.press('Control+Semicolon');
    await f.page.evaluate(() => window.__suttyTest.terminal.clearSelection());
    await candidate();
    await f.send({ type: 'reset' });
    await keys.press('Control+Semicolon');
    await configure(1, 'unix', 'Ctrl+Shift+Semicolon');
    await candidate();
    await keys.press('Control+Semicolon');
    assert.deepEqual(await accepts(), []);
    await candidate();
    await keys.press('Control+Shift+Semicolon');
    await f.write(' -h');
    await frames();
    assert.deepEqual(await accepts(), [' -h']);
    assert.equal(await ghost.count(), 0);
  } finally { await f.close(); }
});

test('inline suggestions ignore an unpainted frame and preserve keys on dictionary failure', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const keys = f.page.keyboard;
    const configure = text => f.send({ type: 'suggestions', id: 9, text, number: 1, action: 'Ctrl+Semicolon' });
    await f.send({ type: 'focus' });
    await configure('unix');
    await f.write('user@server:~$ ');
    await keys.type('df');
    await f.page.evaluate(() => {
      window.resumePaint = window.requestAnimationFrame;
      window.requestAnimationFrame = () => 0;
    });
    // No waitForFunction here: it also uses animation frames.
    await f.send({ type: 'write', id: 44, data: Buffer.from('df').toString('base64') });
    await f.page.waitForFunction(() => !!document.querySelector('.sutty-ghost'), null,
      { polling: 10, timeout: 2500 });
    await keys.press('Control+Semicolon');
    await f.page.evaluate(() => { window.requestAnimationFrame = window.resumePaint; });
    await f.send({ type: 'reset' });
    await configure('cmd');
    await f.write('C:\\work>');
    await f.page.evaluate(() => { window.SuttyAutosuggestSearch.suggest = () => { throw Error('test'); }; });
    await keys.type('ip');
    await f.write('ip');
    await keys.press('Control+Semicolon');
    await keys.press('Enter');
    const messages = await f.page.evaluate(() => window.__suttyTest.messages);
    assert.ok(!messages.some(m => m.type === 'acceptSuggestion'));
    assert.equal(messages.filter(m => m.type === 'input').at(-1).data, '\r');
  } finally { await f.close(); }
});

test('active IME routes mixed text and Enter together during pane moves', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const cdp = await f.page.context().newCDPSession(f.page);
    const keys = f.page.keyboard;
    const compose = text => cdp.send('Input.imeSetComposition', {
      text, selectionStart: text.length, selectionEnd: text.length
    });
    const events = async () => {
      // Include deferred xterm composition output, including any duplicate.
      await f.page.evaluate(() => new Promise(resolve => setTimeout(resolve, 0)));
      return f.page.evaluate(() => window.__suttyTest.messages.splice(0)
        .filter(m => ['appShortcut', 'moveKey', 'input', 'moveEnd'].includes(m.type))
        .map(m => [m.type, m.id, m.action || m.data]));
    };
    await f.send({ type: 'paneNavigation', paneNavigation: true });
    await f.page.locator('.xterm-helper-textarea').focus();
    for (const direction of ['Right', 'Down', 'Left', 'Up']) {
      await keys.press('Control+Alt+Arrow' + direction);
      const [[, id, action]] = await events();
      assert.equal(action, 'focus' + direction);
      await keys.press('x');
      await compose('ㅎ');
      await compose('한');
      await f.input('report');
      await keys.insertText('한');
      await keys.press('Enter');
      assert.deepEqual(await events(), [
        ['moveKey', id, 'x'], ['input', undefined, 'report'],
        ['moveKey', id, '한'], ['moveKey', id, '\r']
      ]);
      await f.send({ type: 'moveStay', id });
      await events();
    }
    // Composition already owned by A must not follow a later shortcut.
    await compose('전');
    const move = () => f.page.evaluate(() => {
      document.activeElement.dispatchEvent(new KeyboardEvent('keydown', {
        bubbles: true, cancelable: true, ctrlKey: true, altKey: true, key: 'ArrowRight'
      }));
      return window.__suttyTest.messages.filter(m => m.type === 'appShortcut').at(-1).id;
    });
    const first = await move();
    await keys.insertText('전');
    await f.write('ready');
    assert.deepEqual(await events(), [
      ['appShortcut', first, 'focusRight'], ['input', undefined, '전']
    ]);
    await compose('가');
    const second = await move();
    await f.send({ type: 'moveStay', id: first });
    await keys.insertText('가');
    await f.write('next');
    assert.deepEqual(await events(), [
      ['appShortcut', second, 'focusRight'], ['moveKey', first, '가']
    ]);
    await compose('취');
    await compose('');
    assert.deepEqual(await events(), []);
    await keys.insertText('A한🙂');
    await f.write('done');
    assert.deepEqual(await events(), [['moveKey', second, 'A한🙂']]);
    for (const syllable of '한글한글') {
      await compose(syllable);
      await keys.insertText(syllable);
    }
    await keys.press('Space');
    await keys.press('e');
    await f.write('\x1b[5n');
    assert.deepEqual(await events(), [
      ...Array.from('한글한글 e', ch => ['moveKey', second, ch]),
      ['input', undefined, '\x1b[0n']
    ]);
    await compose('끝');
    await f.send({ type: 'moveStay', id: second });
    await keys.insertText('끝');
    await f.write('edge');
    assert.deepEqual(await events(), [
      ['moveEnd', second, undefined], ['input', undefined, '끝']
    ]);
    const last = await move();
    await compose('글');
    await f.page.evaluate(() => window.dispatchEvent(new Event('blur')));
    await keys.insertText('글');
    await f.write('blur');
    assert.deepEqual(await events(), [
      ['appShortcut', last, 'focusRight'], ['moveKey', last, '글'], ['moveEnd', last, undefined]
    ]);
  } finally { await f.close(); }
});

test('active IME text survives a shortcut that takes the focus and is sent once', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const cdp = await f.page.context().newCDPSession(f.page);
    const compose = text => cdp.send('Input.imeSetComposition', {
      text, selectionStart: text.length, selectionEnd: text.length
    });
    const events = async () => {
      await f.page.evaluate(() => new Promise(resolve => setTimeout(resolve, 0)));
      return f.page.evaluate(() => window.__suttyTest.messages.splice(0)
        .filter(m => ['moveKey', 'input'].includes(m.type)).map(m => [m.type, m.data]));
    };
    await f.send({ type: 'paneNavigation', paneNavigation: true });
    // The host takes the focus while the last syllable is still composing.
    for (const [key, code, modifiers] of [
      ['ArrowRight', 'ArrowRight', { ctrlKey: true, altKey: true }],
      ['2', 'Digit2', { ctrlKey: true }],
      ['2', 'Digit2', { altKey: true }]
    ]) {
      await f.page.locator('.xterm-helper-textarea').focus();
      await compose('한');
      await f.page.keyboard.insertText('한');
      await compose('글');
      await f.page.evaluate(({ key, code, modifiers }) => {
        const textarea = document.activeElement;
        textarea.dispatchEvent(new KeyboardEvent('keydown', {
          bubbles: true, cancelable: true, key, code, ...modifiers
        }));
        textarea.blur();
        window.dispatchEvent(new Event('blur'));
      }, { key, code, modifiers });
      assert.deepEqual(await events(), [['input', '한'], ['input', '글']], `${JSON.stringify(modifiers)}+${key}`);
    }

    // Plain typing takes the same path: no duplicate, no loss, original order.
    await f.page.locator('.xterm-helper-textarea').focus();
    await events();
    for (const syllable of '가가나') {
      await compose(syllable);
      await f.page.keyboard.insertText(syllable);
    }
    await f.page.keyboard.press('Space');
    assert.deepEqual(await events(), Array.from('가가나 ', data => ['input', data]));
    await compose('끝');
    await events(); // A person types slower than xterm's own composition timer.
    await f.page.keyboard.insertText('끝');
    await f.page.keyboard.press('Enter');
    assert.deepEqual(await events(), [['input', '끝'], ['input', '\r']]);
    // A cancelled composition sends nothing.
    await compose('취');
    await compose('');
    assert.deepEqual(await events(), []);
    // xterm reads the textarea later. Text added in between must not repeat the syllable.
    await compose('글');
    await f.page.evaluate(() => {
      const textarea = document.activeElement;
      textarea.addEventListener('compositionend', () => { textarea.value += '!'; }, { once: true });
    });
    await f.page.keyboard.insertText('글');
    assert.deepEqual(await events(), [['input', '글'], ['input', '!']]);
  } finally { await f.close(); }
});

test('full-screen programs and shells isolate keys until pane focus settles', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.send({ type: 'paneNavigation', paneNavigation: true });
    const keys = f.page.keyboard;
    const events = () => f.page.evaluate(() => window.__suttyTest.messages.splice(0)
      .filter(m => ['appShortcut', 'moveKey', 'input', 'moveEnd', 'pasteRequest'].includes(m.type))
      .map(m => [m.type, m.id, m.action || m.data]));
    for (const screen of ['\x1b[?1049l', '\x1b[?1049h']) {
      await f.write(screen);
      await f.page.locator('.xterm-helper-textarea').focus();
      for (const direction of ['Right', 'Left']) {
        await keys.press('Control+Alt+Arrow' + direction);
        const [[type, id, action]] = await events();
        assert.deepEqual([type, action], ['appShortcut', 'focus' + direction]);
        await keys.press('Shift+Insert');
        await keys.press('Control+Shift+v');
        assert.deepEqual(await events(), [
          ['pasteRequest', id, undefined], ['pasteRequest', id, undefined]
        ]);
        await keys.type('xabc');
        await f.input('report');
        assert.deepEqual(await events(), [
          ...Array.from('xabc', c => ['moveKey', id, c]), ['input', undefined, 'report']
        ]);
        await keys.press('Control+Alt+Arrow' + direction);
        const [[, latest]] = await events();
        await f.send({ type: 'moveStay', id });
        await keys.press('x');
        await keys.press('Shift+Insert');
        if (direction === 'Right') await f.send({ type: 'moveStay', id: latest });
        else await f.page.evaluate(() => window.dispatchEvent(new Event('blur')));
        await keys.press('z');
        await keys.press('Control+Shift+v');
        assert.deepEqual(await events(), [['moveKey', latest, 'x'], ['pasteRequest', latest, undefined],
          ['moveEnd', latest, undefined], ['input', undefined, 'z'], ['pasteRequest', 0, undefined]]);
      }
    }
  } finally { await f.close(); }
});

test('held app shortcuts act once per press and never reach the shell', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const keys = f.page.keyboard;
    for (const [modifier, key, action, number] of [
      ['Control', '1', 'selectTab', 1], ['Control', '9', 'selectTab', 9],
      ['Control', 't', 'newTab', 0], ['Control', ',', 'settings', 0],
      ['Alt', '9', 'navigate', 9]
    ]) {
      await f.send({ type: 'focus' });
      const start = await f.page.evaluate(() => window.__suttyTest.messages.length);
      await keys.down(modifier);
      for (let press = 0; press < 2; press++) {
        await keys.down(key);
        await keys.down(key);
        await keys.up(key);
      }
      await keys.up(modifier);
      const events = await f.page.evaluate(start => window.__suttyTest.messages.slice(start)
        .filter(m => m.type === 'appShortcut' || m.type === 'input' || m.type === 'binaryInput')
        .map(m => [m.action, m.number]), start);
      assert.deepEqual(events, [[action, number], [action, number]], modifier + '+' + key);
    }
  } finally { await f.close(); }
});

test('full-screen programs keep repeated Alt digits, Ctrl+T and terminal bells', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.write('\x1b[?1049h');
    await f.send({ type: 'focus' });
    await f.page.evaluate(() => {
      const state = window.__suttyTest;
      state.bells = 0;
      state.terminal.onBell(() => state.bells++);
    });
    for (const [modifier, key] of [['Alt', '9'], ['Control', 't']]) {
      await f.page.keyboard.down(modifier);
      await f.page.keyboard.down(key);
      await f.page.keyboard.down(key);
      await f.page.keyboard.up(key);
      await f.page.keyboard.up(modifier);
    }
    await f.write('\x07');
    const result = await f.page.evaluate(() => {
      const { messages, bells } = window.__suttyTest;
      return {
        bells,
        actions: messages.filter(m => m.type === 'appShortcut').length,
        input: messages.filter(m => m.type === 'input').map(m => m.data).join('')
      };
    });
    assert.deepEqual(result, { bells: 1, actions: 0, input: '\x1b9\x1b9\x14\x14' });
  } finally { await f.close(); }
});

test('full-screen programs receive control and meta keys and search remains available', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const events = type => f.page.evaluate(type => window.__suttyTest.messages.filter(
      message => message.type === type), type);
    await f.write('\x1b[?1049h');
    await f.page.locator('.xterm-helper-textarea').focus();
    for (const key of ['Control+f', 'Control+b', '%', 'Control+t', 'Alt+1']) {
      await f.page.keyboard.press(key);
    }
    assert.equal((await events('input')).map(message => message.data).join(''), '\x06\x02%\x14\x1b1');
    assert.equal((await events('appShortcut')).length, 0);
    assert.equal(await f.page.locator('#search').isVisible(), false);
    // Ctrl+^ goes to the shell, while Ctrl+6 without Shift selects a tab.
    await f.page.keyboard.press('Control+Shift+Digit6');
    assert.equal((await events('input')).at(-1).data, '\x1e');
    await f.page.keyboard.press('Control+9');
    assert.deepEqual((await events('appShortcut')).map(m => [m.action, m.number]), [['selectTab', 9]]);
    await f.page.keyboard.press('Control+Shift+f');
    assert.equal(await f.page.locator('#search-input').evaluate(el => el === document.activeElement), true);
    await f.page.keyboard.press('Escape');
    await f.write('\x1b[?1049l');
    await f.page.keyboard.press('Control+t');
    assert.equal((await events('appShortcut')).at(-1).action, 'newTab');
    await f.page.keyboard.press('Control+f');
    assert.equal(await f.page.locator('#search').isVisible(), true);
  } finally { await f.close(); }
});

test('Ctrl+Shift+N, W and R reach the app once from a shell and stay with full-screen programs', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const events = type => f.page.evaluate(type => window.__suttyTest.messages.filter(
      message => message.type === type), type);
    const textarea = f.page.locator('.xterm-helper-textarea');
    await textarea.focus();
    // The shell keeps the keys without Shift.
    for (const key of ['Control+n', 'Control+w', 'Control+r']) await f.page.keyboard.press(key);
    assert.equal((await events('input')).map(message => message.data).join(''), '\x0e\x17\x12');
    assert.equal((await events('appShortcut')).length, 0);

    for (const code of ['KeyW', 'KeyR']) {
      const init = { code, key: code[3], ctrlKey: true, shiftKey: true };
      await textarea.dispatchEvent('keydown', init);
      await textarea.dispatchEvent('keydown', { ...init, repeat: true });
    }
    assert.deepEqual((await events('appShortcut')).map(m => m.action), ['closeTab', 'reconnect']);
    assert.equal((await events('input')).length, 3);

    await f.write('\x1b[?1049h');
    for (const code of ['KeyN', 'KeyW', 'KeyR']) {
      await textarea.dispatchEvent('keydown', { code, key: code[3], ctrlKey: true, shiftKey: true });
    }
    assert.equal((await events('appShortcut')).length, 2);
    await f.write('\x1b[?1049l');

    // Last, because the terminal gives up the keyboard for Quick Connect.
    await textarea.dispatchEvent('keydown', { code: 'KeyN', key: 'N', ctrlKey: true, shiftKey: true });
    assert.equal((await events('appShortcut')).at(-1).action, 'newSsh');
    assert.equal(await textarea.evaluate(el => el === document.activeElement), false);
  } finally { await f.close(); }
});

test('full-screen programs and shells give the split keys to the app once and get them back when off', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const count = () => f.page.evaluate(() => window.__suttyTest.messages.length);
    const since = start => f.page.evaluate(start => window.__suttyTest.messages.slice(start)
      .filter(message => message.type === 'appShortcut' || message.type === 'input')
      .map(message => message.action || message.data), start);
    const keyboard = f.page.keyboard;
    const defaults = { splitPaneShortcut: 'Alt+Backslash', splitPaneDownShortcut: 'Alt+Shift+Backslash',
      mergePaneShortcut: 'Ctrl+Shift+Backslash' };
    await f.send({ type: 'options', ...defaults });
    for (const screen of ['\x1b[?1049l', '\x1b[?1049h']) {
      await f.write(screen);
      await f.page.locator('.xterm-helper-textarea').focus();
      let start = await count();
      await keyboard.press('Control+Backslash');
      await keyboard.press('Alt+Backslash');
      await keyboard.press('Alt+Shift+Backslash');
      await keyboard.press('Control+Shift+Backslash');
      assert.deepEqual(await since(start), ['\x1c', 'splitPane', 'splitPaneDown', 'mergePane']);

      const arrows = async modifiers => {
        const offset = await count();
        for (const direction of ['Left', 'Right', 'Up', 'Down'])
          await keyboard.press(modifiers + '+Arrow' + direction);
        return since(offset);
      };
      const single = await arrows('Control+Alt');
      assert.equal(single.length, 4);
      assert.ok(single.every(data => data.startsWith('\x1b')));
      await f.send({ type: 'paneNavigation', paneNavigation: true });
      assert.deepEqual(await arrows('Control+Alt'), ['focusLeft', 'focusRight', 'focusUp', 'focusDown']);
      for (const keys of ['Control+Shift', 'Control', 'Alt'])
        assert.ok((await arrows(keys)).every(data => !data.startsWith('focus')));
      start = await count();
      await f.page.evaluate(() => document.activeElement.dispatchEvent(new KeyboardEvent('keydown', {
        key: 'ArrowLeft', ctrlKey: true, altKey: true, bubbles: true, cancelable: true
      })));
      assert.deepEqual(await since(start), ['focusLeft']);
      start = await count();
      await f.page.evaluate(() => document.activeElement.dispatchEvent(new KeyboardEvent('keydown', {
        key: 'ArrowRight', ctrlKey: true, altKey: true, isComposing: true, bubbles: true
      })));
      assert.ok((await since(start)).every(data => !data.startsWith('focus')));
      await f.send({ type: 'paneNavigation', paneNavigation: false });
      assert.deepEqual(await arrows('Control+Alt'), single);

      for (const [modifier, shift, action] of [
        ['Alt', false, 'splitPane'], ['Alt', true, 'splitPaneDown'], ['Control', true, 'mergePane']
      ]) {
        start = await count();
        await keyboard.down(modifier);
        if (shift) await keyboard.down('Shift');
        await keyboard.down('Backslash');
        await keyboard.down('Backslash');
        await keyboard.up('Backslash');
        if (shift) await keyboard.up('Shift');
        await keyboard.up(modifier);
        assert.deepEqual(await since(start), [action], 'a held key acts once');
      }
    }
    await f.write('\x1b[?1049l');

    // A Korean keyboard reports the won sign, and ISO or Japanese ones an extra key.
    const start = await count();
    for (const [key, code] of [['₩', 'Backslash'], ['\\', 'IntlBackslash'], ['\\', 'IntlYen']]) {
      await f.page.evaluate(([key, code]) => document.activeElement.dispatchEvent(new KeyboardEvent('keydown',
        { key, code, altKey: true, bubbles: true, cancelable: true })), [key, code]);
    }
    assert.deepEqual(await since(start), ['splitPane', 'splitPane', 'splitPane']);

    for (const extra of [{ ctrlKey: true }, { metaKey: true }, { isComposing: true }]) {
      const actions = await f.page.evaluate(extra => {
        const messages = window.__suttyTest.messages;
        const offset = messages.length;
        document.activeElement.dispatchEvent(new KeyboardEvent('keydown',
          { code: 'Backslash', altKey: true, bubbles: true, cancelable: true, ...extra }));
        return messages.slice(offset).filter(m => m.type === 'appShortcut');
      }, extra);
      assert.deepEqual(actions, []);
    }

    const navigationStart = await count();
    const expected = [];
    for (let number = 1; number <= 9; number++) {
      await keyboard.press('Alt+' + number);
      await keyboard.press('Control+' + number);
      expected.push(['navigate', number], ['selectTab', number]);
    }
    assert.deepEqual(await f.page.evaluate(offset => window.__suttyTest.messages.slice(offset)
      .filter(m => m.type === 'appShortcut' || m.type === 'input')
      .map(m => [m.action, m.number]), navigationStart), expected);

    await f.send({ type: 'focus' }); // Return from Hosts.
    await f.send({ type: 'options', ...defaults, paneNavigation: true });
    // Plain typing, copy, and the search box are untouched.
    let next = await count();
    await keyboard.press('Backslash');
    await keyboard.press('Control+c');
    assert.deepEqual(await since(next), ['\\', '\x03']);
    await keyboard.press('Control+f');
    next = await count();
    await keyboard.press('Alt+Backslash');
    await keyboard.press('Alt+Shift+Backslash');
    await keyboard.press('Control+Alt+ArrowRight');
    assert.equal(await f.page.locator('#search-input').evaluate(el => el === document.activeElement), true);
    assert.deepEqual(await since(next), []);
    await keyboard.press('Escape');

    await f.send({ type: 'options', splitPaneShortcut: 'Ctrl+Backslash', splitPaneDownShortcut: 'Alt+KeyD' });
    next = await count();
    await keyboard.press('Control+Backslash');
    await keyboard.press('Alt+d');
    assert.deepEqual(await since(next), ['splitPane', 'splitPaneDown']);

    await f.send({ type: 'options', splitPaneShortcut: '', splitPaneDownShortcut: '', mergePaneShortcut: 'Alt+KeyD' });
    next = await count();
    await keyboard.press('Control+Backslash');
    await keyboard.press('Alt+d');
    await keyboard.press('Alt+Backslash');
    assert.deepEqual(await since(next), ['\x1c', 'mergePane', '\x1b\\'], 'an unassigned key reaches the shell again');
  } finally { await f.close(); }
});

test('full-screen programs preserve TUI mouse bytes, application cursor, F keys, paste and shell restoration', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const events = type => f.page.evaluate(type => window.__suttyTest.messages
      .filter(m => m.type === type).map(m => m.data), type);
    await f.write('shell>\x1b[?1049h\x1b[?1h\x1b[?2004h\x1b[?1000h');
    await f.page.locator('.xterm-helper-textarea').focus();
    await f.page.keyboard.press('ArrowUp');
    await f.page.keyboard.press('F1');
    await f.send({ type: 'paste', text: 'one\ntwo' });
    assert.equal((await events('input')).join(''), '\x1bOA\x1bOP\x1b[200~one\rtwo\x1b[201~');
    await f.page.setViewportSize({ width: 1500, height: 600 });
    await f.page.waitForFunction(() => window.__suttyTest.terminal.cols > 100);
    const box = await f.page.locator('.xterm-screen').boundingBox();
    const cols = await f.page.evaluate(() => window.__suttyTest.terminal.cols);
    await f.page.mouse.click(box.x + box.width * 99.5 / cols, box.y + 6);
    const mouse = await events('binaryInput');
    assert.equal(mouse.length, 2);
    assert.equal(mouse[0].charCodeAt(4), 132);
    await f.write('\x1b[?1000l\x1b[?2004l\x1b[?1l\x1b[?1049l');
    await f.page.keyboard.press('ArrowUp');
    assert.equal((await events('input')).at(-1), '\x1b[A');
    assert.match(await f.page.evaluate(() => window.__suttyTest.terminal.buffer.active
      .getLine(0).translateToString(true)), /shell>/);
  } finally { await f.close(); }
});

test('syllables committed while the page is busy are sent once, and new input that looks the same is kept', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const cdp = await f.page.context().newCDPSession(f.page);
    const commit = text => [
      cdp.send('Input.imeSetComposition', { text, selectionStart: 1, selectionEnd: 1 }),
      cdp.send('Input.insertText', { text })
    ];
    const press = (key, code, windowsVirtualKeyCode, text) => ['keyDown', 'keyUp'].map(type =>
      cdp.send('Input.dispatchKeyEvent', { type, key, code, windowsVirtualKeyCode, text: type === 'keyDown' ? text : undefined }));
    const a = () => press('a', 'KeyA', 65, 'a');
    const enter = () => press('Enter', 'Enter', 13, '\r');
    const paste = text => [f.send({ type: 'paste', text })];
    const blur = () => [f.page.evaluate(() => document.activeElement.blur())];
    for (const [name, steps, expected] of [
      ['one burst', () => [...'안녕하세요'].flatMap(commit), '안녕하세요'],
      ['the same syllable twice', () => [...commit('가'), ...commit('가')], '가가'],
      ['a key between two commits', () => [...commit('가'), ...a(), ...commit('가')], '가a가'],
      ['Enter forces an early read', () => [...commit('가'), ...commit('나'), ...enter()], '가나\r'],
      ['a paste that ends like the commit', () => [...commit('나'), ...paste('가나')], '나가나'],
      ['a paste of the committed text', () => [...commit('나'), ...paste('나')], '나나'],
      ['the focus leaves for another tab', () => [...commit('가'), ...commit('나'), ...blur()], '가나']
    ]) {
      await f.send({ type: 'focus' });
      await f.page.evaluate(() => { window.__suttyTest.messages.length = 0; });
      await Promise.all(steps());
      await f.page.waitForTimeout(200);
      assert.equal(await f.page.evaluate(() => window.__suttyTest.messages
        .filter(m => m.type === 'input').map(m => m.data).join('')), expected, name);
    }
  } finally { await f.close(); }
});

test('what the user types or pastes is told apart from the replies of the terminal', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const inputs = () => f.page.evaluate(() => window.__suttyTest.messages
      .filter(m => m.type === 'input').map(m => ({ data: m.data, user: m.user === true })));
    const reset = () => f.page.evaluate(() => { window.__suttyTest.messages.length = 0; });
    await f.send({ type: 'focus' });
    // Keys whose data starts with Esc, as the replies below do.
    for (const [key, expected] of [
      ['ArrowUp', '\x1b[A'], ['Home', '\x1b[H'], ['End', '\x1b[F'], ['Delete', '\x1b[3~'],
      ['F5', '\x1b[15~'], ['Alt+x', '\x1bx'], ['Escape', '\x1b'], ['a', 'a'], ['Enter', '\r']
    ]) {
      await reset();
      await f.page.keyboard.press(key);
      assert.deepEqual(await inputs(), [{ data: expected, user: true }], key);
    }
    await f.send({ type: 'options', homeEndTilde: true });
    await reset();
    await f.page.keyboard.press('Home');
    assert.deepEqual(await inputs(), [{ data: '\x1b[1~', user: true }], 'Home in tilde mode');

    await f.write('\x1b[?2004h');
    await reset();
    await f.send({ type: 'paste', text: 'ls' });
    assert.deepEqual(await inputs(), [{ data: '\x1b[200~ls\x1b[201~', user: true }], 'a bracketed paste');

    // A program asks for the device, the cursor position and focus reports.
    await reset();
    await f.write('\x1b[c\x1b[6n\x1b[?1004h');
    await f.page.evaluate(() => document.activeElement.blur());
    await f.send({ type: 'focus' });
    const replies = await inputs();
    assert.ok(replies.length >= 4, `replies: ${JSON.stringify(replies)}`);
    assert.ok(replies.every(m => m.data.startsWith('\x1b') && !m.user), `replies: ${JSON.stringify(replies)}`);

    // The same data right after a reply is still a key.
    await reset();
    await f.page.keyboard.press('ArrowUp');
    assert.deepEqual(await inputs(), [{ data: '\x1b[A', user: true }], 'a key after replies');
  } finally { await f.close(); }
});

test('a keydown from an active IME composition does not trigger an app shortcut', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const textarea = f.page.locator('.xterm-helper-textarea');
    await textarea.focus();
    for (const code of ['KeyT', 'KeyF']) {
      await textarea.dispatchEvent('keydown', { code, key: code[3].toLowerCase(), ctrlKey: true, isComposing: true });
    }
    assert.equal(await f.page.locator('#search').isVisible(), false);
    assert.equal(await f.page.evaluate(() => window.__suttyTest.messages.some(m => m.type === 'appShortcut')), false);
  } finally { await f.close(); }
});

test('active IME keeps Enter and Escape inside search until composition ends', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.send({ type: 'findNext' });
    const input = f.page.locator('#search-input');
    await input.focus();
    for (const key of ['Enter', 'Escape']) {
      const handled = await input.evaluate((el, key) => !el.dispatchEvent(new KeyboardEvent('keydown', {
        key, isComposing: true, bubbles: true, cancelable: true
      })), key);
      assert.equal(handled, false);
      assert.equal(await input.isVisible(), true);
    }
    await f.page.keyboard.press('Escape');
    assert.equal(await input.isVisible(), false);
  } finally { await f.close(); }
});

test('Hosts and AI Chat shortcuts release input before the host responds and leave terminal reports intact', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    for (const number of [2, 5]) {
      await f.send({ type: 'focus' });
      await f.page.evaluate(() => { window.__suttyTest.messages.length = 0; });
      await f.page.keyboard.press('Alt+' + number);
      await f.page.keyboard.press('x');
      await f.page.keyboard.press('Enter');
      await f.write('\x1b[5n');
      assert.deepEqual(await f.page.evaluate(() => window.__suttyTest.messages
        .filter(m => m.type === 'input' || m.type === 'appShortcut')
        .map(m => m.data || [m.action, m.number])), [['navigate', number], '\x1b[0n']);
      await f.send({ type: 'focus' });
      await f.page.keyboard.press('y');
      assert.equal(await f.page.evaluate(() => window.__suttyTest.messages.at(-1).data), 'y');
    }
  } finally { await f.close(); }
});

test('shortcuts to pages that cover the terminal release input until the host returns the focus', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    for (const [keys, request] of [
      ['Alt+6', ['navigate', 6]], ['Alt+7', ['navigate', 7]], ['Control+,', ['settings', 0]]
    ]) {
      await f.send({ type: 'focus' });
      await f.page.evaluate(() => { window.__suttyTest.messages.length = 0; });
      await f.page.keyboard.press(keys);
      await f.page.keyboard.press('x');
      await f.page.keyboard.press('Enter');
      await f.write('\x1b[5n');
      // The same shortcut still works before the page has lost the keyboard.
      await f.page.keyboard.press(keys);
      assert.deepEqual(await f.page.evaluate(() => window.__suttyTest.messages
        .filter(m => m.type === 'input' || m.type === 'appShortcut')
        .map(m => m.data || [m.action, m.number])), [request, '\x1b[0n', request], keys);
      await f.send({ type: 'focus' });
      await f.page.keyboard.press('y');
      assert.equal(await f.page.evaluate(() => window.__suttyTest.messages.at(-1).data), 'y');
    }
  } finally { await f.close(); }
});

test('paste limits preserve one complete input across bracketed mode and buffer changes', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    for (const alternate of [false, true]) {
      await f.write(alternate ? '\x1b[?1049h' : '\x1b[?1049l');
      for (const bracketed of [true, false]) {
        await f.write(bracketed ? '\x1b[?2004h' : '\x1b[?2004l');
        for (const size of [4194292, 4194293, 4194304, 4194305]) {
          const actual = await f.page.evaluate(({ size, alternate, bracketed }) => {
            const state = window.__suttyTest;
            const tail = alternate ? '한글😀\r\n' : '';
            const text = 'x'.repeat(size - tail.length) + tail;
            const offset = state.messages.length;
            state.hostMessage({ data: { type: 'paste', version: 1, text } });
            const normalized = text.replaceAll('\r\n', '\r');
            const expected = bracketed ? '\x1b[200~' + normalized + '\x1b[201~' : normalized;
            return state.messages.splice(offset).map(m =>
              m.type === 'input' && m.data !== expected ? 'incomplete' : m.type);
          }, { size, alternate, bracketed });
          assert.deepEqual(actual, [size > 4194304 ? 'pasteTooLarge' : 'input']);
        }
      }
    }
  } finally { await f.close(); }
});

test('the paste limit bubble points at the cursor and follows the theme and text size', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const toast = f.page.locator('#copy-toast');
    const theme = { background: '#ffffff', foreground: '#000000', cursor: '#0451a5' };
    const cases = [
      { language: 'ko', fontSize: 13, expectedSize: '9px', text: /붙여넣기 한도.*전송하지 않았습니다/,
        gradientStart: 'rgb(30, 60, 120)', gradientEnd: 'rgb(10, 90, 80)', accentForeground: 'rgb(255, 255, 255)' },
      { language: 'en', fontSize: 20, expectedSize: '16px', text: /Nothing was sent/,
        gradientStart: 'rgb(180, 220, 255)', gradientEnd: 'rgb(150, 240, 220)', accentForeground: 'rgb(20, 30, 40)' }
    ];
    const inputs = () => f.page.evaluate(() =>
      window.__suttyTest.messages.filter(m => ['input', 'copy'].includes(m.type)).length);
    for (const { expectedSize, text, ...options } of cases) {
      await f.send({ type: 'options', theme, ...options });
      await f.write('\x1bc' + '\r\n'.repeat(8) + 'x'.repeat(30));
      const before = await inputs();
      await f.send({ type: 'pasteTooLarge' });
      assert.match(await toast.innerText(), text);
      await f.page.waitForFunction(() =>
        getComputedStyle(document.getElementById('copy-toast')).opacity === '1', null, { timeout: 2500 });
      const state = await f.page.evaluate(() => {
        const { terminal } = window.__suttyTest;
        const element = document.getElementById('copy-toast');
        const style = getComputedStyle(element);
        const box = element.getBoundingClientRect();
        const screen = document.querySelector('.xterm-screen').getBoundingClientRect();
        const cell = { width: screen.width / terminal.cols, height: screen.height / terminal.rows };
        return { fontSize: style.fontSize, background: style.backgroundImage, color: style.color, bottom: box.bottom,
          tail: box.left + parseFloat(style.getPropertyValue('--tail-x')),
          cursorX: screen.left + (terminal.buffer.active.cursorX + 0.5) * cell.width,
          cursorTop: screen.top + terminal.buffer.active.cursorY * cell.height };
      });
      assert.equal(state.fontSize, expectedSize);
      assert.equal(state.background, `linear-gradient(to right, ${options.gradientStart}, ${options.gradientEnd})`);
      assert.equal(state.color, options.accentForeground);
      assert.ok(Math.abs(state.tail - state.cursorX) <= 2, JSON.stringify(state));
      assert.ok(state.bottom < state.cursorTop, 'the cursor row stays visible');
      assert.equal(await inputs(), before, 'nothing is sent');
    }
    await f.send({ type: 'reset' });
    assert.equal(await toast.isVisible(), false);
  } finally { await f.close(); }
});

test('active IME bridge preserves split UTF-8, mixed-width search and a single bracketed paste', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const value = '한글 漢字 🧪 e\u0301';
    const bytes = Buffer.from(value);
    for (let i = 0; i < bytes.length; i += 2) await f.write(bytes.subarray(i, i + 2));
    const line = () => f.page.evaluate(() =>
      window.__suttyTest.terminal.buffer.active.getLine(0).translateToString(true));
    assert.equal(await line(), value);
    await f.write('\x1b[?1049h\x1b[?2004h');
    await f.send({ type: 'paste', text: value });
    await f.page.locator('.xterm-helper-textarea').focus();
    for (const key of ['ArrowUp', 'F1', 'Escape']) await f.page.keyboard.press(key);
    assert.equal(await f.page.evaluate(() => window.__suttyTest.messages.filter(m => m.type === 'input')
      .map(m => m.data).join('')), '\x1b[200~' + value + '\x1b[201~\x1b[A\x1bOP\x1b');
    await f.write('\x1b[?2004l\x1b[?1049l');
    assert.equal(await line(), value);
    await f.page.keyboard.press('Control+f');
    await f.page.locator('#search-input').fill('한글');
    await f.page.waitForFunction(() => window.__suttyTest.terminal.getSelection() === '한글');
  } finally { await f.close(); }
});

test('Vim pages and tmux splits, detaches and reattaches through the packaged renderer', {
  skip: process.env.SUTTY_TEST_TUI_PTY !== '1', timeout: 60_000
}, async () => {
  const { spawn, spawnSync } = require('node:child_process');
  const { once } = require('node:events');
  const { tmpdir } = require('node:os');
  const { setTimeout: delay } = require('node:timers/promises');
  const f = await fixture();
  const dir = fs.mkdtempSync(path.join(tmpdir(), 'sutty-tui-'));
  const socket = path.join(dir, 'tmux.sock');
  const env = { ...process.env, TERM: 'xterm-256color', SUTTY_TEST_SOCKET: socket };
  delete env.TMUX;
  const tmux = args => spawnSync('tmux', ['-S', socket, ...args], { cwd: dir, env, encoding: 'utf8' });
  async function until(predicate) {
    const end = Date.now() + 10000;
    while (!predicate()) {
      if (Date.now() > end) throw new Error('Timed out waiting for the TUI to update');
      await delay(40);
    }
  }
  let client, closed;
  let rendered = Promise.resolve();
  function attach() {
    client = spawn('script', ['-qefc',
      'stty rows 24 cols 80; exec tmux -S "$SUTTY_TEST_SOCKET" attach-session -t sutty', '/dev/null'
    ], { cwd: dir, env, stdio: ['pipe', 'pipe', 'inherit'] });
    closed = once(client, 'close');
    client.stdout.on('data', chunk => {
      rendered = rendered.then(() => f.write(chunk));
      rendered.catch(() => {}); // The awaited queue reports bridge failures during teardown.
    });
  }
  try {
    fs.writeFileSync(path.join(dir, 'rows.txt'), Array.from({ length: 200 }, (_, i) => 'line-' + (i + 1)).join('\n'));
    const started = tmux(['-f', '/dev/null', 'new-session', '-d', '-s', 'sutty', 'vim -Nu NONE -i NONE -n rows.txt']);
    assert.equal(started.status, 0, started.stderr);
    await f.page.exposeFunction('suttyPtyInput', data => { if (client?.stdin.writable) client.stdin.write(data); });
    await f.page.evaluate(() => {
      const post = window.chrome.webview.postMessage;
      window.chrome.webview.postMessage = message => {
        post(message);
        if (message.type === 'input') window.suttyPtyInput(message.data);
      };
    });
    attach();
    await f.page.waitForFunction(() => {
      const buffer = window.__suttyTest.terminal.buffer.active;
      return buffer.type === 'alternate' && buffer.getLine(0)?.translateToString(true).includes('line-1');
    });
    await f.page.locator('.xterm-helper-textarea').focus();
    await f.page.keyboard.press('Control+f');
    // Compare the displayed page while Vim is still in Normal mode.
    try {
      await f.page.waitForFunction(() => {
        const first = window.__suttyTest.terminal.buffer.active.getLine(0)?.translateToString(true);
        return Number(/^line-(\d+)/.exec(first || '')?.[1]) > 1;
      }, null, { timeout: 10000 });
    } catch (error) {
      const keys = await f.page.evaluate(() => window.__suttyTest.messages.filter(m => m.type === 'input').map(m => m.data));
      const screen = tmux(['capture-pane', '-p', '-t', 'sutty']).stdout;
      throw new Error('Vim page did not advance. Keys ' + JSON.stringify(keys) + '\n' + screen, { cause: error });
    }
    // Edit and save from the actual browser keyboard before splitting the pane.
    await f.page.keyboard.type('gg0i');
    await f.page.keyboard.type('saved-');
    await f.page.keyboard.press('Escape');
    await f.page.keyboard.type(':w');
    await f.page.keyboard.press('Enter');
    await until(() => fs.existsSync(path.join(dir, 'rows.txt')) &&
      fs.readFileSync(path.join(dir, 'rows.txt'), 'utf8').startsWith('saved-line-1'));
    await f.page.keyboard.press('Control+b');
    await f.page.keyboard.press('%');
    const panes = () => tmux(['list-panes', '-t', 'sutty', '-F', '#{pane_id}']).stdout.trim().split('\n').length;
    await until(() => panes() === 2);
    await f.page.keyboard.press('Control+b');
    await f.page.keyboard.press('d');
    assert.equal((await closed)[0], 0);
    await rendered;
    attach();
    await until(() => tmux(['display-message', '-p', '-t', 'sutty', '#{session_attached}']).stdout.trim() === '1');
    assert.equal(panes(), 2);

    const screenIncludes = text => f.page.waitForFunction(text => {
      const term = window.__suttyTest.terminal;
      return Array.from({ length: term.rows }, (_, row) =>
        term.buffer.active.getLine(row)?.translateToString(true)).join('\n').includes(text);
    }, text, { timeout: 10000 });
    // The command is fixed, and both programs run in the fixture's private tmux server.
    const opened = tmux(['new-window', '-t', 'sutty', '-n', 'tools',
      'export LC_ALL=C; htop; nano -I rows.txt; echo tools-finished; sleep 10']);
    assert.equal(opened.status, 0, opened.stderr);
    await screenIncludes('F10');
    await f.page.keyboard.press('ArrowDown');
    await f.page.keyboard.press('F10');
    await screenIncludes('GNU nano');
    await f.page.keyboard.press('Control+x');
    await screenIncludes('tools-finished');
  } finally {
    tmux(['kill-server']);
    if (closed) await closed;
    try { await rendered; } finally {
      fs.rmSync(dir, { recursive: true, force: true });
      await f.close();
    }
  }
});

test('the copy button sends only the rows on show and reports a blank screen as unavailable', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const request = async id => {
      await f.send({ type: 'copyScreen', id });
      return f.page.evaluate(id => window.__suttyTest.messages.filter(message => message.id === id &&
        message.type.startsWith('outputCopy')).map(message => message.type), id);
    };
    assert.deepEqual(await request(9001), ['outputCopyUnavailable']);
    await f.write('prod ❯ ');
    assert.equal(await f.copy(), 'prod ❯');
    await f.write('\r\n' + Array.from({ length: 60 }, (_, index) => `row ${index}`).join('\r\n'));
    const bottom = await f.copy();
    assert.equal(bottom.split('\r\n').length, 24);
    assert.ok(bottom.startsWith('row 36') && bottom.endsWith('row 59'));
    await f.page.evaluate(() => { window.__suttyTest.terminal.scrollToLine(5); window.__suttyTest.terminal.selectAll(); });
    const scrolled = await f.copy();
    assert.ok(scrolled.startsWith('row 4\r\n') && scrolled.endsWith('row 27'), 'a selection changes nothing');
    assert.equal(await f.page.evaluate(() => window.__suttyTest.terminal.buffer.active.viewportY), 5);
    await f.write('\x1b[?1049h\x1b[Htmux');
    assert.equal(await f.copy(), 'tmux');
    await f.write('\x1b[2J');
    assert.deepEqual(await request(9002), ['outputCopyUnavailable']);
    let hiddenId = 9003;
    for (const buffer of ['\x1b[?1049l', '\x1b[?1049h']) {
      await f.write(buffer + '\x1b[H\x1b[2J\x1b[8mDEMO\x1b[28m');
      await f.page.evaluate(() => window.__suttyTest.terminal.scrollToBottom());
      assert.deepEqual(await request(hiddenId++), ['outputCopyUnavailable']);
      await f.write('\rleft\x1b[8m한글\x1b[28mright');
      assert.equal(await f.copy(), 'left    right');
      assert.equal(await f.page.evaluate(() => {
        const t = window.__suttyTest.terminal;
        t.select(4, t.buffer.active.viewportY, 4);
        return t.getSelection();
      }), '한글');
    }
  } finally { await f.close(); }
});

for (const [scenario, hideOld, firstOutput, enabled = true] of [
  ['ordinary shells', false, ''],
  ['hidden cursor followed by plain output', true, ''],
  ['explicit show in the new shell', true, '\x1b[?25h'],
  ['explicit hide in the new shell', false, '\x1b[?25l'],
  ['suggestions off, light theme and repeated reset', true, '', false],
  ['output loss notice and new shell colors', true, '\x1b[?25l\x1b]10;#abcdef\x07\x1b]11;#123456\x07\x1b]4;1;#456789\x07']
]) {
  test('shell reset restores local display: ' + scenario, { skip: !chromium }, async () => {
    const f = await fixture();
    const keys = f.page.keyboard;
    const frames = () => f.page.evaluate(() => new Promise(resolve =>
      requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
    const colors = () => f.page.evaluate(() => {
      const c = window.__suttyTest.terminal._core._themeService.colors;
      return [c.foreground, c.background, c.ansi[1]].map(color => color.rgba >>> 8);
    });
    const configure = text => f.send({ type: 'suggestions', id: 9, text, number: 1, action: 'Ctrl+Semicolon' });
    const ghost = f.page.locator('.sutty-ghost');
    const cursor = f.page.locator('.xterm-rows .xterm-cursor');
    const changed = firstOutput.includes(']10;');
    const hidden = firstOutput.startsWith('\x1b[?25l');
    const notice = changed || !enabled ? 'output lost\r\n' : '';
    try {
      await f.send({ type: 'options', cursorBlink: enabled, cursorStyle: 'underline', contrastCorrection: enabled,
        theme: enabled ? { foreground: '#ccddee', background: '#101820', red: '#ff7777' }
          : { foreground: '#224466', background: '#f0f8ff', red: '#bb2222' } });
      await f.send({ type: 'focus' });
      await configure(enabled ? 'unix' : null);
      await f.write('user@host:~$ ');
      await keys.type('df');
      await f.write('df');
      await frames();
      assert.equal(await cursor.count(), 1);
      assert.deepEqual(await ghost.allTextContents(), enabled ? [' -h'] : []);
      const baseline = await colors();
      await f.write((hideOld ? '\x1b[?25l' : '') +
        '\x1b]10;#aa1122\x07\x1b]11;#112233\x07\x1b]4;1;#334455\x07');
      await configure(null);
      await frames();
      assert.deepEqual(await colors(), [0xaa1122, 0x112233, 0x334455]);
      assert.equal(await cursor.count(), hideOld ? 0 : 1);
      assert.equal((await f.copy()).trim(), 'user@host:~$ df', 'disconnected screen is still readable');
      await f.page.evaluate(() => {
        const state = window.__suttyTest;
        state.messages.length = 0;
        state.passed = 0;
        state.terminal.textarea.addEventListener('keydown', e => {
          if (e.code === 'Semicolon' && e.ctrlKey) state.passed++;
        }, true);
      });
      if (!enabled) await f.send({ type: 'reset' });
      await f.send({ type: 'reset', text: notice });
      await configure(enabled ? 'unix' : null);
      await f.send({ type: 'focus' });
      const firstId = await f.write(firstOutput + 'user@host:/tmp$ ');
      await frames();
      const events = await f.page.evaluate(() => window.__suttyTest.messages
        .filter(m => ['input', 'binaryInput', 'moveKey', 'acceptSuggestion', 'writeComplete'].includes(m.type))
        .map(m => [m.type, m.id]));
      assert.deepEqual(events, [['writeComplete', firstId]], 'only the first output is acknowledged, no input');
      assert.deepEqual(await f.page.evaluate(() => {
        const options = window.__suttyTest.terminal.options;
        return [options.cursorStyle, options.cursorBlink, options.minimumContrastRatio];
      }), ['underline', enabled, enabled ? 3 : 1]);
      await keys.type('df');
      await f.write('df');
      await frames();
      assert.equal((await f.copy()).trim(), notice + 'user@host:/tmp$ df');
      const visible = enabled && !hidden;
      const screen = { cursor: await cursor.count(), suffix: await ghost.allTextContents(), colors: await colors() };
      await keys.press('Control+Semicolon');
      const result = await f.page.evaluate(() => {
        const { messages, passed } = window.__suttyTest;
        return { passed, accepted: messages.filter(m => m.type === 'acceptSuggestion').map(m => m.data) };
      });
      assert.deepEqual({ ...screen, ...result }, {
        cursor: hidden ? 0 : 1, suffix: visible ? [' -h'] : [],
        colors: changed ? [0xabcdef, 0x123456, 0x456789] : baseline,
        passed: visible ? 0 : 1, accepted: visible ? [' -h'] : []
      });
    } finally { await f.close(); }
  });
}

test('selected cursor shape survives shell DECSCUSR and terminal reset', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const effectiveStyle = () => f.page.evaluate(() => {
      const terminal = window.__suttyTest.terminal;
      return terminal._core.coreService.decPrivateModes.cursorStyle ?? terminal.options.cursorStyle;
    });
    assert.equal(await effectiveStyle(), 'bar');
    await f.write('\x1b[2 q');
    assert.equal(await effectiveStyle(), 'bar');
    await f.send({ type: 'options', cursorStyle: 'underline' });
    await f.write('\x1b[6 q');
    assert.equal(await effectiveStyle(), 'underline');
    await f.send({ type: 'reset' });
    await f.write('\x1b[2 q');
    assert.equal(await effectiveStyle(), 'underline');
  } finally { await f.close(); }
});

test('terminal and host sizes agree at split-pane and oversized viewport limits', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    for (const viewport of [{ width: 150, height: 55 }, { width: 5000, height: 4000 }]) {
      await f.page.evaluate(() => { window.__suttyTest.messages.length = 0; });
      await f.page.setViewportSize(viewport);
      await f.page.waitForFunction(() => window.__suttyTest.messages.some(message => message.type === 'resize'));
      const size = await f.page.evaluate(() => {
        const state = window.__suttyTest;
        const message = state.messages.filter(message => message.type === 'resize').at(-1);
        return { columns: state.terminal.cols, rows: state.terminal.rows, message };
      });
      assert.ok(size.columns >= 20 && size.columns <= 500);
      assert.ok(size.rows >= 5 && size.rows <= 200);
      assert.equal(size.message.columns, size.columns);
      assert.equal(size.message.rows, size.rows);
      const count = await f.page.evaluate(() => window.__suttyTest.messages.length);
      await f.page.waitForTimeout(200);
      assert.equal(await f.page.evaluate(() => window.__suttyTest.messages.length), count,
        'clamped fitting must settle without recurring bridge messages');
    }
  } finally { await f.close(); }
});

test('terminal search fits narrow panes and retains focus when the window regains focus', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.page.setViewportSize({ width: 190, height: 210 });
    await f.send({ type: 'findNext', text: 'result' });
    const bounds = await f.page.evaluate(() => {
      const search = document.getElementById('search').getBoundingClientRect();
      const input = document.getElementById('search-input').getBoundingClientRect();
      return { left: search.left, right: search.right, width: innerWidth, inputWidth: input.width };
    });
    assert.ok(bounds.left >= 0 && bounds.right <= bounds.width);
    assert.ok(bounds.inputWidth > 0, 'search input stays usable beside all three actions');
    await f.page.evaluate(() => window.dispatchEvent(new Event('focus')));
    assert.equal(await f.page.evaluate(() => document.activeElement.id), 'search-input');
    await f.page.locator('#search-close').click();
    await f.page.evaluate(() => window.dispatchEvent(new Event('focus')));
    assert.ok(await f.page.evaluate(() => document.activeElement.classList.contains('xterm-helper-textarea')));
  } finally { await f.close(); }
});

test('terminal search follows named themes without changing output, selection, or scrollback', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.write(Array.from({ length: 45 }, (_, index) => `result ${index}\r\n`).join(''));
    await f.send({ type: 'findNext', text: 'result' });
    await f.send({ type: 'findNext', text: 'result' });
    await f.page.evaluate(() => window.__suttyTest.terminal.scrollToLine(10));
    const capture = () => f.page.evaluate(() => {
      const terminal = window.__suttyTest.terminal;
      return {
        selection: terminal.getSelectionPosition(),
        viewport: terminal.buffer.active.viewportY,
        lines: Array.from({ length: terminal.buffer.active.length }, (_, index) =>
          terminal.buffer.active.getLine(index).translateToString(true))
      };
    });
    const before = await capture();
    const themes = [
      { id: 'violet-dusk', background: '#282a36', foreground: '#f8f8f2', cursor: '#bd93f9', scheme: 'dark' },
      { id: 'github-light', background: '#ffffff', foreground: '#24292f', cursor: '#0969da', scheme: 'light' },
      { id: 'glacier-blue', background: '#2e3440', foreground: '#d8dee9', cursor: '#88c0d0', scheme: 'dark' }
    ];
    for (const theme of themes) {
      const { id, scheme, ...palette } = theme;
      await f.send({ type: 'options', theme: palette });
      await f.page.waitForTimeout(100);
      assert.deepEqual(await capture(), before, id + ' preserves terminal state');
      const colors = await f.page.evaluate(() => {
        const style = getComputedStyle(document.documentElement);
        const searchStyle = getComputedStyle(document.getElementById('search'));
        const inputStyle = getComputedStyle(document.getElementById('search-input'));
        return {
          background: style.getPropertyValue('--terminal-background').trim(),
          foreground: style.getPropertyValue('--foreground').trim(),
          accent: style.getPropertyValue('--accent').trim(),
          surface: style.getPropertyValue('--surface').trim(),
          muted: style.getPropertyValue('--muted').trim(),
          scheme: style.colorScheme,
          searchBackground: searchStyle.backgroundColor,
          inputForeground: inputStyle.color,
          placeholderForeground: getComputedStyle(document.getElementById('search-input'), '::placeholder').color,
          matchBorders: Array.from(document.querySelectorAll('.xterm-find-result-decoration'), element =>
            getComputedStyle(element).outlineColor),
          messages: window.__suttyTest.messages.filter(message => message.type === 'input')
        };
      });
      assert.equal(colors.background, theme.background);
      assert.equal(colors.foreground, theme.foreground);
      assert.equal(colors.accent, theme.cursor);
      assert.equal(colors.scheme, scheme);
      assert.notEqual(colors.surface, '#101b2d', 'search no longer keeps the startup dark-blue surface');
      const rgb = hex => `rgb(${[1, 3, 5].map(offset => parseInt(hex.slice(offset, offset + 2), 16)).join(', ')})`;
      assert.equal(colors.searchBackground, rgb(colors.surface));
      assert.equal(colors.inputForeground, rgb(theme.foreground));
      assert.equal(colors.placeholderForeground, rgb(colors.muted));
      assert.ok(colors.matchBorders.length > 0, 'real matching output receives search decorations');
      assert.ok(colors.matchBorders.every(color =>
        color === rgb(theme.cursor) || color === rgb(theme.foreground)), 'all match borders use the active theme');
      assert.deepEqual(colors.messages, [], 'changing theme never generates PTY input');
      if (process.env.SUTTY_THEME_SCREENSHOT_DIRECTORY) {
        fs.mkdirSync(process.env.SUTTY_THEME_SCREENSHOT_DIRECTORY, { recursive: true });
        await f.page.screenshot({ path: path.join(process.env.SUTTY_THEME_SCREENSHOT_DIRECTORY, id + '.png') });
      }
    }
    await f.send({ type: 'options', cursorStyle: 'block' });
    assert.equal(await f.page.evaluate(() =>
      getComputedStyle(document.documentElement).getPropertyValue('--terminal-background').trim()), '#2e3440',
    'a partial options update does not revert the selected palette');
  } finally { await f.close(); }
});

test('terminal search in light palettes remains readable and fits compact viewports', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.page.setViewportSize({ width: 270, height: 210 });
    await f.send({ type: 'options', theme: {
      background: '#ffffff', foreground: '#24292f', cursor: '#ffff00'
    } });
    await f.write('result\r\n');
    await f.send({ type: 'findNext', text: 'result' });
    const styles = await f.page.evaluate(() => {
      const rootStyle = getComputedStyle(document.documentElement);
      const search = document.getElementById('search').getBoundingClientRect();
      const input = getComputedStyle(document.getElementById('search-input'));
      const button = getComputedStyle(document.getElementById('search-next'));
      return {
        accent: rootStyle.getPropertyValue('--accent').trim(),
        scheme: rootStyle.colorScheme,
        search: { left: search.left, right: search.right },
        width: innerWidth,
        inputBackground: input.backgroundColor,
        inputForeground: input.color,
        buttonForeground: button.color
      };
    });
    assert.equal(styles.scheme, 'light');
    assert.notEqual(styles.accent, '#ffff00', 'low-contrast cursor colors cannot hide search focus outlines');
    assert.ok(contrastRatio(styles.accent, '#ffffff') >= 3);
    assert.equal(styles.inputBackground, 'rgb(255, 255, 255)');
    assert.equal(styles.inputForeground, 'rgb(36, 41, 47)');
    assert.notEqual(styles.buttonForeground, 'rgb(133, 148, 168)', 'actions use the active light palette');
    assert.ok(styles.search.left >= 0 && styles.search.right <= styles.width);
    if (process.env.SUTTY_THEME_SCREENSHOT_DIRECTORY) {
      fs.mkdirSync(process.env.SUTTY_THEME_SCREENSHOT_DIRECTORY, { recursive: true });
      await f.page.screenshot({ path: path.join(process.env.SUTTY_THEME_SCREENSHOT_DIRECTORY, 'light-compact-low-contrast-cursor.png') });
    }
  } finally { await f.close(); }
});

test('search UI contrast is readable for Plain Graphite and Tidepool Light without altering terminal palettes', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.write('result\r\n');
    await f.send({ type: 'findNext', text: 'result' });
    for (const palette of [
      { background: '#1f1f1f', foreground: '#888888', cursor: '#79b8ff', red: '#cd3131' },
      { background: '#fdf6e3', foreground: '#657b83', cursor: '#268bd2', red: '#dc322f' }
    ]) {
      await f.send({ type: 'options', theme: palette });
      const styles = await f.page.evaluate(() => {
        const input = document.getElementById('search-input');
        const inputStyle = getComputedStyle(input);
        const rootStyle = getComputedStyle(document.documentElement);
        return {
          foreground: inputStyle.color,
          muted: getComputedStyle(input, '::placeholder').color,
          buttonForeground: getComputedStyle(document.getElementById('search-next')).color,
          background: inputStyle.backgroundColor,
          surface: getComputedStyle(document.getElementById('search')).backgroundColor,
          accent: rootStyle.getPropertyValue('--accent').trim(),
          terminal: window.__suttyTest.terminal.options.theme
        };
      });
      for (const background of [styles.background, styles.surface]) {
        assert.ok(contrastRatio(styles.foreground, background) >= 4.5, 'search text is readable on both surfaces');
        assert.ok(contrastRatio(styles.muted, background) >= 4.5, 'placeholder is readable on both surfaces');
        assert.ok(contrastRatio(styles.buttonForeground, background) >= 4.5, 'search actions are readable on both surfaces');
        assert.ok(contrastRatio(styles.accent, background) >= 3, 'focus border is visible on both surfaces');
      }
      assert.equal(styles.terminal.foreground, palette.foreground);
      assert.equal(styles.terminal.red, palette.red);
      assert.equal(styles.terminal.cursor, palette.cursor);
    }
  } finally { await f.close(); }
});

test('SGR colors that match their palette background stay readable without changing the palette or copied text', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    for (const [name, background, foreground, slot, code, color] of [
      ['Tidepool Dark', '#002b36', '#93a1a1', 'brightBlack', 90, '#002b36'],
      ['Harvest Light', '#fbf1c7', '#3c3836', 'black', 30, '#fbf1c7'],
      ['Rose Morning', '#faf4ed', '#575279', 'black', 30, '#f2e9e1'],
      ['Tomorrow Night Blue', '#002451', '#ffffff', 'brightBlack', 90, '#333333'],
      ['Plain Paper', '#ffffff', '#212121', 'blue', 34, '#e0e0e0'],
      ['Coral Day', '#fdf0ed', '#06060c', 'brightCyan', 96, '#6be4e6'],
      ['Abyss', '#000c18', '#6688cc', 'brightBlack', 90, '#333333']
    ]) {
      await f.send({ type: 'options', theme: { background, foreground, cursor: foreground, [slot]: color } });
      await f.write(`\x1bc\x1b[${code}mfaint\x1b[0m plain`);
      await f.page.waitForFunction(() => document.querySelector('.xterm-rows')?.textContent.includes('faint plain'));
      const painted = await f.page.evaluate(slot => {
        const terminal = window.__suttyTest.terminal;
        const run = [...document.querySelectorAll('.xterm-rows span')].find(span => span.textContent.includes('faint'));
        terminal.selectAll();
        const copied = terminal.getSelection().trim();
        terminal.clearSelection();
        return { color: getComputedStyle(run).color, palette: terminal.options.theme[slot], copied };
      }, slot);
      assert.ok(contrastRatio(painted.color, background) >= 2.95, `${name} ${slot} is readable: ${painted.color}`);
      assert.equal(painted.palette, color, `${name} keeps its upstream palette value`);
      assert.equal(painted.copied, 'faint plain', `${name} copies the original text`);
    }
  } finally { await f.close(); }
});

test('the original color setting paints Plain Paper, 256-color and RGB text exactly in an open session and keeps copy and concealment', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const theme = { background: '#ffffff', foreground: '#212121', cursor: '#212121', white: '#c7c7c7', brightBlack: '#a1a1a1' };
    const runs = [['ansi7', theme.white], ['ansi8', theme.brightBlack], ['index229', '#ffffaf'], ['rgb', '#f0f1f2']];
    await f.send({ type: 'options', theme });
    await f.write('\x1b[37mansi7\x1b[0m \x1b[90mansi8\x1b[0m \x1b[38;5;229mindex229\x1b[0m ' +
      '\x1b[38;2;240;241;242mrgb\x1b[0m \x1b[8mconcealed\x1b[0m end');
    await f.page.waitForFunction(() => document.querySelector('.xterm-rows')?.textContent.includes('end'));
    const read = () => f.page.evaluate(() => {
      const terminal = window.__suttyTest.terminal;
      terminal.selectAll();
      const copied = terminal.getSelection().trim();
      terminal.clearSelection();
      const colors = {};
      for (const run of document.querySelectorAll('.xterm-rows span')) {
        colors[run.textContent.trim()] = '#' + getComputedStyle(run).color.match(/\d+/g).slice(0, 3)
          .map(part => Number(part).toString(16).padStart(2, '0')).join('');
      }
      return { colors, copied, painted: document.querySelector('.xterm-rows').textContent };
    });
    // Settings changes reach a live terminal as another options message, without new output.
    const states = [];
    for (const contrastCorrection of [true, false, true]) {
      await f.send({ type: 'options', theme, contrastCorrection });
      await f.page.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))));
      const state = await read();
      states.push(state);
      for (const [text, color] of runs) {
        if (contrastCorrection) {
          assert.ok(contrastRatio(state.colors[text], theme.background) >= 2.95, `${text} is lifted: ${state.colors[text]}`);
        } else {
          assert.equal(state.colors[text], color, `${text} keeps its original color`);
        }
      }
      assert.ok(!state.painted.includes('concealed'), 'SGR 8 text stays hidden');
    }
    assert.equal(states[1].copied, states[0].copied, 'copied text does not depend on the setting');
    assert.deepEqual(states[2], states[0], 'turning correction back on restores the same colors');
  } finally { await f.close(); }
});

test('distinct RGB output keeps the contrast cache bounded and its colors correct', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.send({ type: 'options', theme: { background: '#ffffff', foreground: '#212121', cursor: '#212121' } });
    const entries = () => f.page.evaluate(() => {
      const colors = window.__suttyTest.terminal._core._themeService.colors;
      return [colors.contrastCache, colors.halfContrastCache].map(cache =>
        Object.values(cache._color._data).reduce((total, row) => total + Object.keys(row).length, 0));
    });
    let peak = 0;
    for (const [attributes, cacheIndex] of [['38', 0], ['48', 0], ['2;38', 1]]) {
      for (let chunk = 0; chunk < 8; chunk += 1) {
        let output = '';
        for (let index = 0; index < 1000; index += 1) {
          const value = chunk * 1000 + index;
          output += `\x1b[${attributes};2;${value >> 8};${value & 255};${cacheIndex * 90}mx`;
        }
        await f.write(output + '\x1b[0m');
        await f.page.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))));
        const counts = await entries();
        assert.ok(counts.every(count => count <= 4096), `cache entries stay bounded: ${counts}`);
        peak = Math.max(peak, counts[cacheIndex]);
      }
    }
    assert.ok(peak > 2000, `the output exercised the cache: ${peak}`);
    await f.write('\x1bc\x1b[38;2;250;250;250mfaint\x1b[0m');
    await f.page.waitForFunction(() => document.querySelector('.xterm-rows')?.textContent.includes('faint'));
    const color = await f.page.evaluate(() => getComputedStyle([...document.querySelectorAll('.xterm-rows span')]
      .find(span => span.textContent.includes('faint'))).color);
    assert.ok(contrastRatio(color, '#ffffff') >= 2.95, `text after eviction is still lifted: ${color}`);
  } finally { await f.close(); }
});

test('SGR colors render with the selected palette, 256-color and RGB values, lift only unreadable text, then return to the default', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const names = ['black', 'red', 'green', 'yellow', 'blue', 'magenta', 'cyan', 'white'];
    const ansi = ('#111827 #ff6b7a #66d9a6 #f6c76a #72a7ff #c792ea #6ee7d8 #d7e2f0 ' +
      '#637083 #ff8793 #83e6bb #ffdc8a #93bdff #ddb3f4 #99f6e4 #ffffff').split(' ');
    const theme = { background: '#0a0d10', foreground: '#9fb0c0', cursor: '#2bc7b5' };
    names.forEach((name, index) => {
      theme[name] = ansi[index];
      theme['bright' + name[0].toUpperCase() + name.slice(1)] = ansi[index + 8];
    });
    await f.send({ type: 'options', theme });

    // Distinct letters keep every cell in its own rendered run.
    const letters = 'abcdefghijklmnop';
    const codes = base => Array.from({ length: 16 }, (_, index) =>
      `\x1b[${(index < 8 ? base : base + 60) + index % 8}m${letters[index]}`).join('') + '\x1b[0m\r\n';
    const stream = Buffer.from(codes(30) + codes(40) +
      '\x1b[92;44m16 colors\x1b[0m plain\r\n' +
      '\x1b[38;5;208;48;5;17m256 colors\x1b[0m plain\r\n' +
      '\x1b[38;2;12;200;156;48;2;42;32;66mRGB\x1b[39m fg reset\x1b[49m plain\r\n' +
      'no color codes\r\nuser@host:~$ ');
    // The host forwards whatever one SSH or Telnet read returned, including a
    // read that ends inside an escape sequence.
    for (let offset = 0; offset < stream.length; offset += 5) {
      await f.write(stream.subarray(offset, offset + 5));
    }
    await f.page.waitForFunction(() =>
      document.querySelector('.xterm-rows')?.textContent.includes('user@host:~$'));

    const rows = await f.page.evaluate(() => {
      const hex = value => {
        const parts = value.match(/[\d.]+/g).map(Number);
        return parts.length > 3 && parts[3] === 0 ? 'none'
          : '#' + parts.slice(0, 3).map(part => part.toString(16).padStart(2, '0')).join('');
      };
      return [...document.querySelectorAll('.xterm-rows > div')].slice(0, 7).map(row =>
        [...row.children].filter(run => run.textContent.trim()).map(run => {
          const style = getComputedStyle(run);
          return `${run.textContent.trim()} ${hex(style.color)} ${hex(style.backgroundColor)}`;
        }));
    });
    // A readable color is painted exactly. Only text below 3:1 on its own cell is lifted.
    const assertPainted = (run, text, foreground, background) => {
      const [, paintedText, paintedForeground, paintedBackground] = run.match(/^(.*) (#\w{6}) (#\w{6}|none)$/);
      assert.equal(paintedText, text);
      assert.equal(paintedBackground, background);
      const cell = background === 'none' ? theme.background : background;
      if (contrastRatio(foreground, cell) >= 3) {
        assert.equal(paintedForeground, foreground, `${text} keeps its original color`);
      } else {
        assert.ok(contrastRatio(paintedForeground, cell) >= 2.95, `${text} is lifted to a readable color`);
      }
    };
    assert.equal(rows[0].length, 16);
    assert.equal(rows[1].length, 16);
    ansi.forEach((color, index) => {
      assertPainted(rows[0][index], letters[index], color, 'none');
      assertPainted(rows[1][index], letters[index], theme.foreground, color);
    });
    assert.equal(rows[2].length, 2);
    assertPainted(rows[2][0], '16 colors', theme.brightGreen, theme.blue);
    assertPainted(rows[2][1], 'plain', theme.foreground, 'none');
    assert.deepEqual(rows.slice(3), [
      ['256 colors #ff8700 #00005f', `plain ${theme.foreground} none`],
      ['RGB #0cc89c #2a2042', `fg reset ${theme.foreground} #2a2042`, `plain ${theme.foreground} none`],
      [`no color codes ${theme.foreground} none`],
      [`user@host:~$ ${theme.foreground} none`]
    ]);
  } finally { await f.close(); }
});

for (const shell of ['PowerShell', 'CommandPrompt']) {
  test(`production browser bridge replays actual ${shell} ConPTY traffic`,
    { skip: !chromium || !process.env.SUTTY_COPY_REPLAY_DIRECTORY }, async () => {
      const f = await fixture();
      try {
        await f.send({ type: 'options' });
        const records = JSON.parse(fs.readFileSync(path.join(
          process.env.SUTTY_COPY_REPLAY_DIRECTORY, shell + '.json'), 'utf8'));
        for (const record of records) {
          if (record.Type === 'input') await f.input(record.Data);
          else if (record.Type === 'visible') assert.ok((await f.copy()).includes(record.Data), record.Data);
          else await f.write(Buffer.from(record.Data, 'base64'));
        }
      } finally { await f.close(); }
    });
}

test('selection gestures, Insert and copy acknowledgements use the clipboard bridge once', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.write('abcdef');
    const gestures = async mode => f.page.evaluate(mode => {
      const { terminal, messages } = window.__suttyTest;
      const screen = document.querySelector('.xterm-screen');
      const rect = screen.getBoundingClientRect();
      const mouse = (type, button, column = 0) => screen.dispatchEvent(new MouseEvent(type, {
        bubbles: true, cancelable: true, button, detail: 1,
        buttons: type === 'mouseup' ? 0 : button === 2 ? 2 : 1,
        clientX: rect.left + (column + 0.1) * rect.width / terminal.cols,
        clientY: rect.top + 5
      }));
      const start = messages.length;
      if (mode === 'drag') {
        mouse('mousedown', 0);
        mouse('mousemove', 0, 3);
        mouse('mouseup', 0, 3);
      } else if (mode === 'right') {
        mouse('mousedown', 2);
        mouse('mouseup', 2);
        mouse('contextmenu', 2);
      } else if (mode === 'menu') {
        mouse('contextmenu', 0);
        mouse('contextmenu', 2);
        mouse('mousedown', 2);
        terminal.textarea.dispatchEvent(new KeyboardEvent('keydown', { bubbles: true, key: 'ContextMenu' }));
        mouse('contextmenu', 2);
      } else {
        for (const repeat of [false, true]) {
          terminal.textarea.dispatchEvent(new KeyboardEvent('keydown', {
            bubbles: true, cancelable: true, key: 'Insert', repeat,
            ctrlKey: mode === 'copy', shiftKey: mode === 'paste'
          }));
        }
      }
      return messages.slice(start).filter(m => ['copy', 'pasteRequest'].includes(m.type));
    }, mode);
    assert.deepEqual(await gestures('copy'), []);
    for (const mode of ['drag', 'drag', 'copy']) {
      const copies = await gestures(mode);
      assert.deepEqual(copies.map(m => m.text), ['abc']);
    }
    const toast = f.page.locator('#copy-toast');
    const id = await f.page.evaluate(() => window.__suttyTest.messages.filter(m => m.type === 'copy').at(-1).id);
    await f.send({ type: 'copied', id: id - 1 });
    assert.equal(await toast.isVisible(), false);
    await f.send({ type: 'copied', id });
    assert.equal(await toast.isVisible(), true);
    await f.page.waitForFunction(() =>
      getComputedStyle(document.getElementById('copy-toast')).opacity === '1', null, { timeout: 2500 });
    await f.page.waitForFunction(() => {
      const element = document.getElementById('copy-toast');
      const value = Number(getComputedStyle(element).opacity);
      return !element.hidden && value > 0 && value < 1;
    }, null, { timeout: 2500 });
    await toast.waitFor({ state: 'hidden', timeout: 2500 });
    for (const [fontSize, expected] of [[8, '6px'], [10, '6px'], [13, '9px'], [32, '28px']]) {
      await f.send({ type: 'options', fontSize });
      assert.equal(await toast.evaluate(element => getComputedStyle(element).fontSize), expected);
    }
    await f.send({ type: 'options', fontSize: 13 });
    await f.send({ type: 'copied', id });
    assert.equal(await toast.isVisible(), false, 'duplicate acknowledgement stays hidden');
    await gestures('copy');
    await f.send({ type: 'copied', id: id + 1 });
    assert.equal(await toast.isVisible(), true);
    for (const mode of ['right', 'paste']) {
      const requests = await gestures(mode);
      assert.deepEqual(requests.map(m => m.type), ['pasteRequest']);
      assert.equal(requests[0].action, mode === 'right' ? 'pointer' : undefined);
    }
    assert.deepEqual(await gestures('menu'), []);
    await f.write('\x1b[?1000h');
    assert.deepEqual(await gestures('right'), []);
    assert.deepEqual(await gestures('drag'), []);
    await f.send({ type: 'reset' });
    assert.equal(await toast.isVisible(), false);
  } finally { await f.close(); }
});

test('navigation and title events survive clipboard handling', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.write('\x1b]2;user@host:/work/project\x07');
    const result = await f.page.evaluate(() => {
      const { terminal, messages } = window.__suttyTest;
      for (let digit = 1; digit <= 9; digit++) {
        for (const repeat of [false, true]) {
          terminal.textarea.dispatchEvent(new KeyboardEvent('keydown', {
            bubbles: true, cancelable: true, key: String(digit), code: 'Digit' + digit,
            altKey: true, repeat
          }));
        }
      }
      return {
        title: messages.findLast(m => m.type === 'title'),
        navigation: messages.filter(m => m.type === 'appShortcut' && m.action === 'navigate').map(m => m.number),
        clipboard: messages.filter(m => ['copy', 'pasteRequest'].includes(m.type))
      };
    });
    assert.equal(result.title.text, 'user@host:/work/project');
    assert.equal(result.title.directory, '/work/project');
    assert.deepEqual(result.navigation, [1, 2, 3, 4, 5, 6, 7, 8, 9]);
    assert.deepEqual(result.clipboard, []);
  } finally { await f.close(); }
});

test('oversize selections never send a prefix or show stale success', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    await f.write('abc');
    const result = await f.page.evaluate(() => {
      const { terminal, messages } = window.__suttyTest;
      terminal.select(0, 0, 3);
      const limit = 4 * 1024 * 1024;
      for (const last of ['b', '😀']) {
        terminal.getSelection = () => 'a'.repeat(limit - 1) + last;
        terminal.textarea.dispatchEvent(new KeyboardEvent('keydown', {
          bubbles: true, cancelable: true, key: 'Insert', ctrlKey: true
        }));
      }
      return messages.filter(m => m.type === 'copy').map(m => [m.id, m.text.length, m.text.at(-1)]);
    });
    assert.deepEqual(result, [[1, 4 * 1024 * 1024, 'b']]);
    await f.send({ type: 'copied', id: 1 });
    assert.match(await f.page.locator('#copy-toast').innerText(), /too large to copy/);
  } finally { await f.close(); }
});

function takeClipboardEvents(page) {
  return page.evaluate(() => {
    const state = window.__suttyTest;
    const events = state.messages.slice(state.clipboardCursor ?? 0);
    state.clipboardCursor = state.messages.length;
    return events.filter(m => ['copy', 'pasteRequest', 'input', 'binaryInput'].includes(m.type));
  });
}

test('Insert and Ctrl+Shift shortcuts preserve multiline text and keep search isolated', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const { page } = f;
    const press = key => page.keyboard.press(key);
    const take = () => takeClipboardEvents(page);
    const sample = '한글\r\n두 줄';
    await f.write(sample);
    await page.locator('.xterm-helper-textarea').focus();
    await press('Control+Insert');
    assert.equal((await take()).length, 0);
    const toast = page.locator('#copy-toast');
    assert.equal(await toast.isVisible(), false);
    for (const key of ['Control+Insert', 'Control+Shift+c']) {
      await page.evaluate(() => {
        const { terminal } = window.__suttyTest;
        terminal.select(0, 0, terminal.cols + 5);
      });
      await press(key);
      const events = await take();
      assert.deepEqual(events.map(m => m.type), ['copy']);
      assert.ok(events[0].text.replaceAll('\r\n', '\n') === sample.replaceAll('\r\n', '\n'));
      // A failed clipboard write receives no acknowledgement.
      assert.equal(await toast.isVisible(), false);
    }
    await page.evaluate(() => window.__suttyTest.terminal.clearSelection());
    await press('Control+c');
    const interrupt = await take();
    assert.ok(interrupt.length === 1 && interrupt[0].data === '\x03');
    for (const key of ['Shift+Insert', 'Control+Shift+v']) {
      const bracketed = key === 'Control+Shift+v';
      if (bracketed) await f.write('\x1b[?2004h');
      await press(key);
      assert.deepEqual((await take()).map(m => m.type), ['pasteRequest']);
      await f.send({ type: 'paste', text: sample });
      const input = await take();
      const plain = sample.replace('\r\n', '\r');
      assert.deepEqual(input.map(m => m.type), ['input']);
      assert.ok(input[0].data === (bracketed ? '\x1b[200~' + plain + '\x1b[201~' : plain));
    }
    await press('Control+Shift+f');
    await page.locator('#search-input').evaluate(el => {
      // Synthetic events avoid touching the machine clipboard in the native input.
      for (const ctrlKey of [false, true]) {
        el.dispatchEvent(new KeyboardEvent('keydown', {
          key: 'Insert', bubbles: true, cancelable: true, ctrlKey, shiftKey: !ctrlKey
        }));
      }
    });
    assert.equal((await take()).length, 0);
  } finally { await f.close(); }
});

test('mouse reporting forwards plain gestures and allows Shift selection', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const { page } = f;
    await f.write('abcdef\x1b[?1002h\x1b[?1006h');
    const box = await page.locator('.xterm-screen').boundingBox();
    const move = column => page.mouse.move(box.x + box.width * (column + 0.1) / 80, box.y + 5);
    const drag = async () => {
      await move(0);
      await page.mouse.down();
      await move(3);
      await page.mouse.up();
    };
    const take = () => takeClipboardEvents(page);
    await drag();
    const plain = await take();
    assert.ok(plain.length >= 2 && plain.every(m => m.type === 'input'));
    await page.mouse.click(box.x + 5, box.y + 5, { button: 'right' });
    const right = await take();
    assert.ok(right.length >= 2 && right.every(m => m.type === 'input'));
    await page.keyboard.down('Shift');
    await drag();
    await page.keyboard.up('Shift');
    const forced = await take();
    assert.deepEqual(forced.map(m => m.type), ['copy']);
    assert.ok(forced[0].text === 'abc');
  } finally { await f.close(); }
});

// Real pointer input in cell units. The column is a cell boundary, the row a cell index.
async function pointer(page) {
  const box = await page.locator('.xterm-screen').boundingBox();
  const move = ([column, row], options) => page.mouse.move(
    box.x + box.width * column / 80, box.y + box.height * (row + 0.5) / 24, options);
  return async (from, to, modifiers = []) => {
    for (const key of modifiers) await page.keyboard.down(key);
    await move(from);
    await page.mouse.down();
    if (to) await move(to, { steps: 5 });
    await page.mouse.up();
    for (const key of modifiers) await page.keyboard.up(key);
  };
}

test('pointer drags copy linear and Alt rectangular selections, then again with Ctrl+Insert', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const { page } = f;
    await f.write('web  123  OK\r\ndb   456  OK\r\napp  789  OK\r\n');
    await page.locator('.xterm-helper-textarea').focus();
    const drag = await pointer(page);
    const linear = '123  OK\ndb   456  OK\napp  789';
    const block = '123\n456\n789';
    // xterm joins rows with CRLF on Windows. Only the comparison ignores that difference.
    const summary = messages => messages.map(m => [m.type, m.text?.replaceAll('\r\n', '\n')]);
    const cases = [
      ['linear', [5, 0], [8, 2], [], linear],
      ['linear reversed', [8, 2], [5, 0], [], linear],
      ['Alt', [5, 0], [8, 2], ['Alt'], block],
      ['Alt reversed', [8, 2], [5, 0], ['Alt'], block],
      ['Alt from top right', [8, 0], [5, 2], ['Alt'], block],
      ['Alt from bottom left', [5, 2], [8, 0], ['Alt'], block],
      ['Alt single column', [5, 0], [6, 2], ['Alt'], '1\n4\n7']
    ];
    await takeClipboardEvents(page);
    for (const [name, from, to, modifiers, text] of cases) {
      await drag(from, to, modifiers);
      const dragged = await takeClipboardEvents(page);
      assert.deepEqual(summary(dragged), [['copy', text]], name + ' automatic copy');
      // A new request id proves this message is not the automatic copy again.
      await page.keyboard.press('Control+Insert');
      const copied = await takeClipboardEvents(page);
      assert.deepEqual(summary(copied), [['copy', text]], name + ' Ctrl+Insert');
      assert.ok(copied[0].id > dragged[0].id, name + ' sends a separate request');
      // Keep consecutive presses from counting as a double click.
      await page.waitForTimeout(550);
    }
  } finally { await f.close(); }
});

test('Alt pointer gestures never type cursor keys into the shell', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const { page } = f;
    await f.write('web  123  OK\r\ndb   456  OK\r\nprompt$ ');
    const drag = await pointer(page);
    await takeClipboardEvents(page);
    await drag([5, 1], [6, 1], ['Alt']);
    assert.deepEqual((await takeClipboardEvents(page)).map(m => [m.type, m.text ?? m.data]),
      [['copy', '4']], 'one-cell Alt drag');
    await page.waitForTimeout(550);
    await drag([5.5, 0], null, ['Alt']);
    assert.deepEqual(await takeClipboardEvents(page), [], 'Alt click');
  } finally { await f.close(); }
});

// Presses count times in place, optionally dragging to another cell during the last press.
async function clicker(page) {
  const box = await page.locator('.xterm-screen').boundingBox();
  const move = ([column, row], options) => page.mouse.move(
    box.x + box.width * (column + 0.5) / 80, box.y + box.height * (row + 0.5) / 24, options);
  return async (at, count, { to, modifiers = [] } = {}) => {
    // Keep separate gestures from counting as one multiple click.
    await page.waitForTimeout(550);
    for (const key of modifiers) await page.keyboard.down(key);
    await move(at);
    for (let clickCount = 1; clickCount <= count; clickCount += 1) {
      await page.mouse.down({ clickCount });
      if (to && clickCount === count) await move(to, { steps: 5 });
      await page.mouse.up({ clickCount });
    }
    for (const key of modifiers) await page.keyboard.up(key);
  };
}

const copiedText = messages => messages.map(m => [m.type, m.text?.replaceAll('\r\n', '\n')]);

test('multi-click copies the selected word or line on release without movement', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const { page } = f;
    await f.write('alpha beta gamma\r\n한글 단어 192.168.0.10 /var/log/app.log\r\nlast line\r\n');
    const click = await clicker(page);
    const selection = () => page.evaluate(() => window.__suttyTest.terminal.getSelection());
    await takeClipboardEvents(page);
    const words = [
      ['word', [7, 0], 'beta'],
      ['same word again', [7, 0], 'beta'],
      ['Korean', [6, 1], '단어'],
      ['IP address', [14, 1], '192.168.0.10'],
      ['path', [28, 1], '/var/log/app.log']
    ];
    for (const [name, at, text] of words) {
      await click(at, 2);
      const events = await takeClipboardEvents(page);
      assert.deepEqual(copiedText(events), [['copy', text]], name);
      assert.equal(await selection(), text, name + ' stays selected');
      await f.send({ type: 'copied', id: events[0].id });
      assert.equal(await page.locator('#copy-toast').isVisible(), true, name + ' bubble');
    }
    // Every completed press copies once: the second takes the word, the third the line.
    await click([7, 0], 3);
    assert.deepEqual(copiedText(await takeClipboardEvents(page)).map(([type, text]) => [type, text.trimEnd()]),
      [['copy', 'beta'], ['copy', 'alpha beta gamma']], 'triple click');
  } finally { await f.close(); }
});

test('multi-click followed by a drag copies only the final range once', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const { page } = f;
    await f.write('alpha beta gamma\r\nsecond row here\r\n');
    const click = await clicker(page);
    await takeClipboardEvents(page);
    for (const [name, to, text] of [
      ['forward', [13, 0], 'beta gamma'],
      ['backward', [1, 0], 'alpha beta'],
      ['next row', [8, 1], 'beta gamma\nsecond row']
    ]) {
      await click([7, 0], 2, { to });
      assert.deepEqual(copiedText(await takeClipboardEvents(page)), [['copy', text]], name);
    }
  } finally { await f.close(); }
});

test('multi-click never copies an older selection, a single click, or a program-owned click', { skip: !chromium }, async () => {
  const f = await fixture();
  try {
    const { page } = f;
    await f.write('alpha beta gamma');
    const click = await clicker(page);
    const select = () => page.evaluate(() => window.__suttyTest.terminal.select(0, 0, 5));
    await takeClipboardEvents(page);
    await select();
    await click([7, 0], 1);
    assert.deepEqual(await takeClipboardEvents(page), [], 'single click');
    await select();
    await click([40, 10], 2);
    assert.deepEqual(await takeClipboardEvents(page), [], 'empty row');
    await select();
    await click([12, 0], 2, { modifiers: ['Shift'] });
    assert.deepEqual(await takeClipboardEvents(page), [], 'Shift click extends without copying');
    // A mouse-reading program keeps plain clicks. Shift hands them to the terminal.
    await f.write('\x1b[?1002h\x1b[?1006h');
    await select();
    await takeClipboardEvents(page);
    await click([7, 0], 2);
    const plain = await takeClipboardEvents(page);
    assert.ok(plain.length >= 4 && plain.every(m => m.type === 'input'), 'program input');
    await click([7, 0], 2, { modifiers: ['Shift'] });
    assert.deepEqual(copiedText(await takeClipboardEvents(page)), [['copy', 'beta']], 'Shift double click');
  } finally { await f.close(); }
});
