(function () {
  'use strict';

  // Only the current screen row is read. The first empty prompt establishes the shell's
  // fixed part for this connection. A different user/host, a continuation or a bare sigil
  // is not a new prompt to learn. Paths, including wide characters, may change.
  function prompt(shell, text) {
    let m;
    if (shell === 'unix') {
      m = /^(\[[\w.-]+@[\w.-]+ )([^\]\r\n]+)(\][#$] )/.exec(text) ||
          /^([\w.-]+@[\w.-]+:)([~/][^#$]*?)([#$] )/.exec(text) ||
          /^([\w.-]+:)([~/][^#$]*?)( [#$] )/.exec(text) ||
          /^([\w.-]+@[\w.-]+ )([^%]+?)( % )/.exec(text);
      if (m && / \([^()]+\)$/.test(m[2])) return null;
    } else if (shell === 'powershell') {
      m = /^(PS )([A-Za-z]:\\[^>]*)(> )/.exec(text);
    } else if (shell === 'cmd') {
      m = /^()([A-Za-z]:\\[^>]*)(>)/.exec(text);
    }
    return m && { fixed: m[1] + m[3], prefix: m[0], input: text.slice(m[0].length) };
  }

  window.SuttyInlineSuggestions = function (term, host) {
    const search = window.SuttyAutosuggestSearch;
    const screen = term.element.querySelector('.xterm-screen');
    const indexes = new Map();
    let shell, index, fixed, shortcut, revision, active, held;
    let pending, shown;
    // A redraw of the same empty row can precede a delayed paste or shell completion.
    // After Enter or Ctrl+C even the same row may hold a fresh prompt.
    let pausedRow = null;

    function hide() {
      const old = shown;
      shown = null;
      old?.element.remove();
    }

    function cancel() {
      // After an interrupted edit, an old echo can reach the exact column expected
      // by the next keys. Only output can establish an empty prompt again.
      if (pending) pausedRow = pending.row;
      pending = null;
      hide();
    }

    function pause() {
      cancel();
      const buffer = term.buffer.active;
      pausedRow = buffer.baseY + buffer.cursorY;
    }

    function reset() {
      cancel();
      pausedRow = null;
      fixed = null;
    }

    // Optional UI failures must never interrupt xterm, including its write acknowledgement.
    function safe(action) {
      return (...args) => {
        try { return action(...args); }
        catch {
          active = false;
          cancel();
        }
      };
    }

    function configure(message) {
      cancel();
      // A settings toggle is not a new connection. Input sent while disabled can still be in flight.
      if (shell !== message.text) fixed = null;
      shell = message.text;
      revision = message.id;
      shortcut = host.parseShortcut('accept', message.action);
      active = !!shell && !!shortcut && message.number === 1 && !term.options.screenReaderMode;
      if (!active) return;
      if (!indexes.has(shell)) indexes.set(shell, search.createIndex(window.SuttyAutosuggestData, shell));
      index = indexes.get(shell);
    }

    function current() {
      const buffer = term.buffer.active;
      if (!active || !host.ready() || !document.hasFocus() || document.hidden ||
          document.activeElement !== term.textarea || term.hasSelection() ||
          buffer.type !== 'normal' || buffer.baseY !== buffer.viewportY ||
          term.modes.mouseTrackingMode !== 'none' || term.options.screenReaderMode) return null;
      const x = buffer.cursorX;
      const y = buffer.cursorY;
      const row = buffer.baseY + y;
      const line = buffer.getLine(row);
      if (!line || line.isWrapped || x >= term.cols) return null;
      const occupied = !!line.translateToString(true, x).trim();
      const parsed = prompt(shell, line.translateToString(false, 0, x));
      if (!parsed || (fixed && parsed.fixed !== fixed)) return null;
      if (!fixed) {
        if (parsed.input || occupied) return null;
        fixed = parsed.fixed;
      }
      return { ...parsed, row, x, y, occupied };
    }

    function samePrompt(a, b) {
      return a && b && a.row === b.row && a.y === b.y && a.prefix === b.prefix;
    }

    // Count outstanding one-cell edits, never their text. A partial SSH write must not
    // offer the shorter prefix while the cursor is still behind the user's last key.
    function typed(delta) {
      if (!active || pausedRow !== null) return;
      const line = current();
      const previous = shown?.match || pending?.previous;
      hide();
      if (!line) return cancel();
      const outstanding = samePrompt(line, pending);
      if (outstanding && pending.delta !== delta) return cancel();
      const x = (outstanding ? pending.x : line.x) + delta;
      pending = { ...line, x, delta, previous };
    }

    function visible(item) {
      const line = current();
      if (!samePrompt(item, line) || line.occupied || line.x !== item.x || line.input !== item.input ||
          item.x + item.match.suffix.length > term.cols || term._core?.coreService?.isCursorHidden ||
          !item.element.isConnected || item.element.textContent !== item.match.suffix ||
          !item.element.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true })) return false;
      const rect = item.element.getBoundingClientRect();
      const area = screen.getBoundingClientRect();
      const cell = area.width / term.cols;
      const height = area.height / term.rows;
      return rect.width > 0 && rect.height > 0 &&
        rect.left >= 0 && rect.top >= 0 && rect.right <= innerWidth && rect.bottom <= innerHeight &&
        Math.abs(rect.left - area.left - item.x * cell) < 1 &&
        Math.abs(rect.top - area.top - item.y * height) < 1 &&
        Math.abs(rect.width - item.match.suffix.length * cell) < 1 &&
        Math.abs(rect.height - height) < 1;
    }

    function written() {
      if (!active || (!pending && fixed && pausedRow === null)) return;
      const line = current();
      if (pending && !samePrompt(line, pending)) cancel();
      if (pausedRow !== null && line && line.row !== pausedRow && !line.input &&
          !line.occupied && !term._core?.coreService?.isCursorHidden) pausedRow = null;
      if (!pending) return;
      // Local shells may hide the cursor, erase their own prediction and redraw in
      // separate writes. Only the final, visible row can have space for our suffix.
      if (term._core?.coreService?.isCursorHidden) return;
      if (pending.delta > 0 ? line.x < pending.x : line.x > pending.x) return;
      const edit = pending;
      pending = null;
      if (edit.accepted || line.occupied || line.x !== edit.x || line.input === edit.input) return;
      const match = search.suggest(index, line.input, edit.previous);
      if (!match || line.x + match.suffix.length > term.cols) return;
      const row = term.buffer.active.getLine(line.row);
      for (let x = line.x - line.input.length; x < line.x; x++) {
        if (row.getCell(x)?.isInvisible()) return;
      }

      // The overlay lives beside the renderer's rows, never in a terminal cell. Each
      // printable ASCII character occupies one grid column even at fractional DPI.
      const element = document.createElement('div');
      element.className = 'sutty-ghost';
      element.setAttribute('aria-hidden', 'true');
      Object.assign(element.style, {
        left: 100 * line.x / term.cols + '%', top: 100 * line.y / term.rows + '%',
        width: 100 * match.suffix.length / term.cols + '%', height: 100 / term.rows + '%',
        fontFamily: term.options.fontFamily, fontSize: term.options.fontSize + 'px'
      });
      for (const character of match.suffix) {
        const span = document.createElement('span');
        span.textContent = character;
        element.appendChild(span);
      }
      const item = shown = { ...line, match, element, painted: false };
      screen.appendChild(element);
      // The first animation callback precedes paint. Only the next frame may accept.
      requestAnimationFrame(() => {
        if (shown !== item) return;
        requestAnimationFrame(safe(() => {
          if (shown !== item) return;
          if (visible(item)) item.painted = true;
          else hide();
        }));
      });
    }

    function key(event) {
      const code = host.physicalKey(event);
      if (event.repeat && code === held && held) return true;
      if (!active) return false;
      if (host.composing(event)) return cancel();
      if (['Control', 'Shift', 'Alt', 'Meta'].includes(event.key)) return false;
      if (code === shortcut.code && !event.metaKey && event.ctrlKey === shortcut.ctrl &&
          event.altKey === shortcut.alt && event.shiftKey === shortcut.shift) {
        const item = shown;
        if (!event.isTrusted || event.repeat || !item?.painted || !visible(item)) return cancel();
        hide();
        // Count the accepted ASCII cells. Only a subsequent direct edit may request another match.
        pending = {
          row: item.row, y: item.y, prefix: item.prefix,
          x: item.x + item.match.suffix.length, delta: 1, accepted: true
        };
        held = code;
        host.accept(item.match.suffix, revision);
        return true;
      }
      if (!event.ctrlKey && !event.altKey && !event.metaKey && event.isTrusted &&
          (/^[ -~]$/.test(event.key) || (event.key === 'Backspace' && !event.shiftKey))) {
        typed(event.key === 'Backspace' ? -1 : 1);
      } else cancel();
      return false;
    }

    document.addEventListener('keyup', event => {
      if (host.physicalKey(event) === held) held = null;
    }, true);
    window.addEventListener('blur', () => { held = null; cancel(); });
    document.addEventListener('visibilitychange', cancel);
    // Observe keys actually sent by the terminal, not app shortcuts or search-box input.
    term.onKey(safe(({ key }) => {
      if (key === '\r' || key === '\x03') {
        cancel();
        pausedRow = -1;
      } else if (!active || !/^[ -~\x7f]$/.test(key)) pause();
    }));
    for (const name of ['paste', 'compositionstart']) term.element.addEventListener(name, safe(pause), true);
    for (const name of ['blur', 'pointerdown', 'wheel']) {
      term.element.addEventListener(name, cancel, true);
    }
    term.onSelectionChange(cancel);
    term.onScroll(cancel);
    term.onResize(cancel);
    return { configure: safe(configure), reset, cancel, pause: safe(pause), key: safe(key), writing: hide, written: safe(written) };
  };
}());
