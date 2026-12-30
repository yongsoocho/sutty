(function () {
  'use strict';

  function titleMessage(title) {
    const clean = String(title || '').replace(/[\p{Cc}\p{Cf}\p{Zl}\p{Zp}\p{Cs}]/gu, '').trim();
    const text = clean.slice(0, 256).replace(/[\uD800-\uDBFF]$/, '');
    // Accept a bare directory or user@host (including bracketed IPv6).
    // A name alone before ':' could be an application such as vim.
    const prefix = /^[\w.-]+@([\w.-]+|\[[\da-f:]+\]):\s*/i.exec(clean);
    const candidate = prefix ? clean.slice(prefix[0].length) : clean;
    let directory = /^(?:\/(?!\/)|~(?:\/|$))/.test(candidate) ? candidate : '';
    if (directory.length > 4096) {
      directory = '…' + directory.slice(-4095).replace(/^[\uDC00-\uDFFF]/, '');
    }
    // Only a shell prompt title (user@host: directory) names a host.
    const host = directory && prefix ? prefix[1] : '';
    return { type: 'title', text, directory, host };
  }

  if (typeof module !== 'undefined' && module.exports) {
    module.exports = titleMessage;
    return;
  }

  const protocolVersion = 1;
  const maxPasteLength = 4 * 1024 * 1024;
  const maxInputLength = maxPasteLength + 12; // Both bracketed paste markers (TerminalPaste).
  const bridge = window.chrome && window.chrome.webview;
  const terminalRoot = document.getElementById('terminal-root');
  const terminalElement = document.getElementById('terminal');
  const searchElement = document.getElementById('search');
  const searchInput = document.getElementById('search-input');
  const searchPrevious = document.getElementById('search-previous');
  const searchNext = document.getElementById('search-next');
  const searchClose = document.getElementById('search-close');
  const copyToast = document.getElementById('copy-toast');

  if (!bridge || !terminalElement || !window.Terminal || !window.FitAddon || !window.SearchAddon) {
    return;
  }

  const readableContrastRatio = 3;
  const terminal = new window.Terminal({
    // The pinned SearchAddon uses xterm's decoration API for matching results.
    allowProposedApi: true,
    // Alt starts a rectangular selection. xterm otherwise also treats a quick Alt click or
    // one-cell Alt drag as a request to move the cursor and types arrow keys into the shell.
    altClickMovesCursor: false,
    allowTransparency: false,
    convertEol: false,
    cursorBlink: true,
    cursorStyle: 'bar',
    drawBoldTextInBrightColors: true,
    fontFamily: 'Cascadia Mono, Consolas, monospace',
    fontSize: 13,
    // Several upstream palettes contain colors that vanish on their own background, such as
    // Tidepool Dark bright black. xterm lifts only text below this ratio while painting;
    // the palette, the buffer, and copied output keep the original color.
    // Settings can turn this off, which paints every color exactly as sent.
    minimumContrastRatio: readableContrastRatio,
    // A right click pastes without replacing the current selection.
    rightClickSelectsWord: false,
    screenReaderMode: false,
    scrollback: 5000,
    smoothScrollDuration: 0,
    tabStopWidth: 8
  });
  const fitAddon = new window.FitAddon.FitAddon();
  const searchAddon = new window.SearchAddon.SearchAddon();
  terminal.loadAddon(fitAddon);
  terminal.loadAddon(searchAddon);
  terminal.open(terminalElement);
  // xterm keeps one corrected color per foreground and background pair and never evicts, so
  // distinct RGB output would grow it for the whole session. Any entry can be recomputed.
  function limitContrastCache(cache) {
    if (!cache) return;
    const maximumEntries = 4096;
    const setColor = cache.setColor;
    const clear = cache.clear;
    let entries = 0;
    cache.clear = () => { entries = 0; clear.call(cache); };
    cache.setColor = (background, foreground, color) => {
      if (entries >= maximumEntries) cache.clear();
      entries += 1;
      setColor.call(cache, background, foreground, color);
    };
  }
  const themeColors = terminal._core?._themeService?.colors;
  limitContrastCache(themeColors?.contrastCache);
  limitContrastCache(themeColors?.halfContrastCache);
  const outputCapture = new window.SuttyOutputCapture(terminal);
  outputCapture.onRecordingFull = () => post({ type: 'recordingStopped' });
  window.suttyTranscript = Object.freeze({
    start: () => outputCapture.startRecording(),
    stop: () => { outputCapture.stopRecording(); return true; },
    clear: () => { outputCapture.discardRecording(); return true; },
    saved: () => outputCapture.recordedText || '',
    selection: () => {
      const text = terminal.getSelection();
      return text.length <= 1024 * 1024 ? text : null;
    }
  });

  // Inline command suggestions (#300, draft). The suggestion is a decoration over empty cells:
  // it is never in the buffer, so copying, searching and recording do not see it.
  let ghostDecoration = null;
  let ghostMarker = null;
  let ghostElement = null;
  // What the decoration was made for, and how many of its leading cells are typed over by now.
  let ghostBase = null;
  let ghostSkip = 0;
  function paintGhost() {
    const element = ghostElement;
    if (!element || !ghostBase) return;
    if (element.dataset.ghost !== ghostBase.text) {
      element.dataset.ghost = ghostBase.text;
      element.classList.add('sutty-ghost');
      element.setAttribute('aria-hidden', 'true');
      element.style.fontFamily = terminal.options.fontFamily;
      element.style.fontSize = terminal.options.fontSize + 'px';
      element.style.lineHeight = element.style.height;
      // One box per cell, so the text lines up with the cells whatever the font's own width is.
      element.replaceChildren(...Array.from(ghostBase.text, character => {
        const cell = document.createElement('span');
        cell.textContent = character;
        return cell;
      }));
    }
    for (let index = 0; index < element.children.length; index++) {
      element.children[index].style.visibility = index < ghostSkip ? 'hidden' : '';
    }
  }
  function renderGhost(ghost) {
    // Typing along a suggestion: same row, same end, fewer cells. The boxes already there are
    // kept and the ones typed over are hidden, so a key creates no element.
    if (ghost && ghostBase && ghostDecoration && !ghostDecoration.isDisposed &&
        ghost.line === ghostBase.line && ghost.x >= ghostBase.x &&
        ghost.x + ghost.text.length === ghostBase.x + ghostBase.text.length &&
        ghostBase.text.endsWith(ghost.text)) {
      ghostSkip = ghost.x - ghostBase.x;
      paintGhost();
      return;
    }
    ghostDecoration?.dispose();
    ghostMarker?.dispose();
    ghostDecoration = ghostMarker = ghostElement = ghostBase = null;
    ghostSkip = 0;
    if (!ghost) return;
    const buffer = terminal.buffer.active;
    ghostMarker = terminal.registerMarker(ghost.line - buffer.baseY - buffer.cursorY);
    ghostDecoration = ghostMarker && terminal.registerDecoration({
      marker: ghostMarker, x: ghost.x, width: ghost.text.length, layer: 'top'
    });
    if (!ghostDecoration) return;
    ghostBase = ghost;
    ghostDecoration.onRender(element => {
      ghostElement = element;
      paintGhost();
    });
  }
  // Suggestions are optional. Without the script, or when it cannot start, the terminal runs as
  // it does with the feature off.
  let autosuggest = {
    configure() {}, reset() {}, input() {}, pause() {}, resume() {}, key() { return false; }
  };
  try {
    if (window.SuttyAutosuggest) {
      autosuggest = new window.SuttyAutosuggest(terminal, {
        send: text => post({ type: 'input', data: text, user: true }),
        learn: text => post({ type: 'commandSucceeded', text: text }),
        render: renderGhost
      });
    }
  } catch { /* The stand-in above stays. */ }
  let autosuggestConfig = null;
  function applyAutosuggest() {
    // A screen reader would not announce the suggestion, and Shift+Tab must not type unseen text.
    autosuggest.configure(terminal.options.screenReaderMode ? null : autosuggestConfig);
  }
  window.addEventListener('blur', () => autosuggest.pause());
  window.addEventListener('focus', () => autosuggest.resume());

  // The cursor selected in Settings is authoritative. DECSCUSR otherwise leaves
  // a shell-owned shape override in xterm even after its options are updated.
  terminal.parser.registerCsiHandler({ intermediates: ' ', final: 'q' }, () => true);

  // Blinking follows Settings as well. Full-screen programs send DECRST 12 when they
  // exit, which otherwise leaves the cursor steady for the rest of the session.
  let cursorBlink = true;
  let backspaceControlH = false;
  let homeEndTilde = false;
  let paneShortcuts = [];
  let paneNavigation = false;
  let nextMove = 0;
  let move = 0;
  let moveKey = null;
  let composition = null;
  // Committed text that xterm has not read from its textarea yet, oldest first.
  let imeEcho = '';
  let imeTimer = 0;
  let typedKey = null;
  let pasting = false;

  function endMove() {
    if (move) post({ type: 'moveEnd', id: move });
    move = 0;
    moveKey = null;
  }
  window.addEventListener('blur', () => {
    // The IME can commit after blur. Keep its route alive until that commit.
    if (move && composition?.id === move) {
      composition.blurred = true;
      move = 0;
      moveKey = null;
    } else endMove();
  });
  function keepCursorBlink(params) {
    if (!params.some(value => value === 12)) {
      return false;
    }
    if (params.length === 1) {
      return true;
    }
    // Other modes share the sequence: let xterm apply them, then restore the setting.
    queueMicrotask(() => { terminal.options.cursorBlink = cursorBlink; });
    return false;
  }
  terminal.parser.registerCsiHandler({ prefix: '?', final: 'h' }, keepCursorBlink);
  terminal.parser.registerCsiHandler({ prefix: '?', final: 'l' }, keepCursorBlink);

  let fitTimer = 0;
  let settleTimer = 0;
  let lastColumns = 0;
  let lastRows = 0;
  let lastPixelWidth = 0;
  let lastPixelHeight = 0;
  let searchPalette = {
    matchBackground: '#192127',
    matchBorder: '#2bc7b5',
    matchOverviewRuler: '#2bc7b5',
    activeMatchBackground: '#102f2e',
    activeMatchBorder: '#9fb0c0',
    activeMatchColorOverviewRuler: '#9fb0c0'
  };

  function post(message) {
    bridge.postMessage(Object.assign({ version: protocolVersion }, message));
  }

  // ── Selection copy, paste, and the "copied" bubble ──
  let korean = false;
  let copyRequestId = 0;
  let copyAnchor = null;
  let copyToastTimer = 0;
  let drag = null;
  let rightButtonDown = false;

  function hideCopyToast() {
    window.clearTimeout(copyToastTimer);
    copyToastTimer = 0;
    copyAnchor = null;
    if (copyToast) {
      copyToast.classList.remove('visible');
      copyToast.hidden = true;
    }
  }

  // Matches the fade-out transition in sutty-terminal.css.
  const copyToastFadeOut = 220;

  function fadeCopyToast() {
    copyToast.classList.remove('visible');
    copyToastTimer = window.setTimeout(hideCopyToast, copyToastFadeOut);
  }

  // Never include clipboard content in feedback.
  function showCopyToast(anchor, message, duration = 1000) {
    if (!copyToast) return;
    window.clearTimeout(copyToastTimer);
    copyToast.textContent = message;
    copyToast.hidden = false;
    const width = copyToast.offsetWidth;
    const height = copyToast.offsetHeight;
    const maxLeft = Math.max(4, terminalRoot.clientWidth - width - 4);
    const maxTop = Math.max(4, terminalRoot.clientHeight - height - 4);
    let top = anchor.y - height - 14;
    const below = top < 4;
    if (below) top = anchor.y + (anchor.height || 0) + 14;
    copyToast.classList.toggle('below', below);
    const left = Math.round(Math.max(4, Math.min(maxLeft, anchor.x - width / 2)));
    copyToast.style.left = left + 'px';
    // Near an edge the bubble shifts while its tail keeps pointing at the selection.
    const tail = Math.max(Math.min(24, width / 2), Math.min(width - Math.min(24, width / 2), anchor.x - left));
    copyToast.style.setProperty('--tail-x', Math.round(tail) + 'px');
    copyToast.style.top = Math.round(Math.max(4, Math.min(maxTop, top))) + 'px';
    // Commit the transparent state first, so the fade-in runs.
    void window.getComputedStyle(copyToast).opacity;
    copyToast.classList.add('visible');
    copyToastTimer = window.setTimeout(fadeCopyToast, duration);
  }

  // The top of the selection, in #terminal-root coordinates, for keyboard copies.
  function selectionAnchor() {
    const root = terminalRoot.getBoundingClientRect();
    const screenElement = terminalElement.querySelector('.xterm-screen');
    const position = terminal.getSelectionPosition();
    if (!screenElement || !position) {
      return { x: root.width / 2, y: root.height / 2 };
    }
    const screen = screenElement.getBoundingClientRect();
    const row = Math.max(0, Math.min(terminal.rows - 1,
      position.start.y - terminal.buffer.active.viewportY));
    const column = Math.max(0, Math.min(terminal.cols,
      position.start.y === position.end.y ? (position.start.x + position.end.x) / 2 : position.start.x));
    return {
      x: screen.left - root.left + column * screen.width / terminal.cols,
      y: screen.top - root.top + row * screen.height / terminal.rows,
      height: screen.height / terminal.rows
    };
  }

  // The cursor cell, where a paste would have gone. A scrolled-back cursor stays at the edge.
  function cursorAnchor() {
    const root = terminalRoot.getBoundingClientRect();
    const screenElement = terminalElement.querySelector('.xterm-screen');
    if (!screenElement) return { x: root.width / 2, y: root.height / 2 };
    const screen = screenElement.getBoundingClientRect();
    const buffer = terminal.buffer.active;
    const row = Math.max(0, Math.min(terminal.rows - 1,
      buffer.baseY + buffer.cursorY - buffer.viewportY));
    return {
      x: screen.left - root.left + (buffer.cursorX + 0.5) * screen.width / terminal.cols,
      y: screen.top - root.top + row * screen.height / terminal.rows,
      height: screen.height / terminal.rows
    };
  }

  function showPasteLimit() {
    hideCopyToast();
    showCopyToast(cursorAnchor(), korean
      ? '붙여넣기 한도(UTF-16 4,194,304자)를 초과했습니다. 전송하지 않았습니다.'
      : 'Paste exceeds 4,194,304 UTF-16 code units. Nothing was sent.', 4000);
  }

  // Copies the current selection once. An empty selection leaves the clipboard alone.
  function copySelection(anchor) {
    const text = terminal.hasSelection() ? terminal.getSelection() : '';
    if (!text) return;
    hideCopyToast();
    copyRequestId += 1;
    // Keep the host's selection limit. Never acknowledge a truncated copy.
    if (text.length > 4 * 1024 * 1024) {
      showCopyToast(anchor, korean
        ? '복사할 수 있는 크기를 초과했습니다. 선택 범위를 줄여 주세요.'
        : 'Selection too large to copy. Select less text.', 3000);
      return;
    }
    copyAnchor = anchor;
    post({ type: 'copy', id: copyRequestId, text });
  }

  function mouseOwnedByProgram() {
    return terminal.modes.mouseTrackingMode !== 'none';
  }

  // Releasing a left-button drag copies the selection that drag made, also when it
  // covers the same cells as before. xterm starts every selecting drag by dropping the
  // old selection, so a drag made its selection only if the selection was seen empty
  // while the button was down. xterm's own selection event is not used: it stays silent
  // when the new range equals the old one. A plain click ends with no selection; a
  // selection restored by search or a theme change happens outside a drag; and for a
  // program that reads the mouse itself (Vim, tmux) xterm neither drops nor makes one.
  //
  // A double or triple click selects a word or line on the press itself, so its release
  // copies without any movement, or copies the final range if the press was dragged. The
  // old selection is dropped before xterm sees the press: whatever is selected at release
  // was made by it. Shift extends the current selection instead, unless a program owns
  // the mouse and Shift only hands the press to xterm.
  terminalElement.addEventListener('mousedown', function (event) {
    rightButtonDown = event.button === 2 && !mouseOwnedByProgram();
    drag = null;
    if (event.button !== 0 || (mouseOwnedByProgram() && !event.shiftKey)) return;
    const multiClick = (event.detail === 2 || event.detail === 3) &&
      (!event.shiftKey || mouseOwnedByProgram());
    if (multiClick) terminal.clearSelection();
    drag = { x: event.clientX, y: event.clientY, forced: event.shiftKey,
      multiClick, startedEmpty: multiClick };
  }, true);
  document.addEventListener('mousemove', function () {
    if (drag && !drag.startedEmpty && !terminal.hasSelection()) drag.startedEmpty = true;
  }, true);
  document.addEventListener('mouseup', function (event) {
    if (event.button === 2) {
      // Windows dispatches contextmenu just after mouseup.
      window.setTimeout(function () { rightButtonDown = false; }, 0);
    }
    if (event.button !== 0 || !drag || (!drag.forced && mouseOwnedByProgram())) {
      drag = null;
      return;
    }
    const started = drag;
    drag = null;
    if (!started.multiClick &&
        Math.abs(event.clientX - started.x) + Math.abs(event.clientY - started.y) < 4) return;
    const root = terminalRoot.getBoundingClientRect();
    const anchor = { x: event.clientX - root.left, y: event.clientY - root.top };
    // xterm updates the range on mousemove. Read it before another event can replace it.
    if (started.startedEmpty) copySelection(anchor);
  }, true);

  // A right click pastes once through the same host path as Shift+Insert. Only a real
  // right mouse button does: the menu key and Shift+F10 raise the same event and must
  // not type the clipboard into the terminal. The default menu is off, and a program
  // that reads the mouse keeps its own right click.
  terminalElement.addEventListener('contextmenu', function (event) {
    event.preventDefault();
    const rightClick = rightButtonDown && event.button === 2;
    rightButtonDown = false;
    if (rightClick && !mouseOwnedByProgram()) post({ type: 'pasteRequest', action: 'pointer' });
  });
  function clearClipboardState() {
    drag = null;
    rightButtonDown = false;
    hideCopyToast();
  }
  document.addEventListener('keydown', function () { rightButtonDown = false; }, true);
  document.addEventListener('visibilitychange', clearClipboardState);
  window.addEventListener('blur', clearClipboardState);

  function reportError(error) {
    const message = error instanceof Error ? error.message : String(error);
    post({ type: 'error', text: message.slice(0, 2048) });
  }

  function decodeBase64(value) {
    const binary = atob(value);
    const bytes = new Uint8Array(binary.length);
    for (let index = 0; index < binary.length; index += 1) {
      bytes[index] = binary.charCodeAt(index);
    }
    return bytes;
  }

  function fitAndReport() {
    window.clearTimeout(fitTimer);
    fitTimer = 0;
    if (!terminalRoot.isConnected || terminalRoot.clientWidth < 40 || terminalRoot.clientHeight < 30) {
      return;
    }

    try {
      const proposed = fitAddon.proposeDimensions();
      if (!proposed || !Number.isFinite(proposed.cols) || !Number.isFinite(proposed.rows)) {
        return;
      }
      // Match the PTY contract even when a split pane is very small or very large.
      const columns = Math.max(20, Math.min(500, proposed.cols));
      const rows = Math.max(5, Math.min(200, proposed.rows));
      if (columns !== terminal.cols || rows !== terminal.rows) {
        terminal.resize(columns, rows);
      }
      const pixelWidth = Math.max(0, Math.floor(terminalRoot.clientWidth));
      const pixelHeight = Math.max(0, Math.floor(terminalRoot.clientHeight));
      if (terminal.cols === lastColumns && terminal.rows === lastRows &&
          pixelWidth === lastPixelWidth && pixelHeight === lastPixelHeight) {
        return;
      }

      lastColumns = terminal.cols;
      lastRows = terminal.rows;
      lastPixelWidth = pixelWidth;
      lastPixelHeight = pixelHeight;
      post({
        type: 'resize',
        columns: terminal.cols,
        rows: terminal.rows,
        pixelWidth: pixelWidth,
        pixelHeight: pixelHeight
      });
      // A side panel can finish its layout after the last observed size. Measure once
      // more so the remote side always ends at the final size. Unchanged sizes post nothing.
      window.clearTimeout(settleTimer);
      settleTimer = window.setTimeout(fitAndReport, 250);
    } catch (error) {
      reportError(error);
    }
  }

  function scheduleFit() {
    if (fitTimer !== 0) {
      window.clearTimeout(fitTimer);
    }
    fitTimer = window.setTimeout(fitAndReport, 60);
  }

  function searchOptions() {
    return {
      caseSensitive: false,
      incremental: true,
      decorations: searchPalette
    };
  }

  function validColor(value, fallback) {
    return typeof value === 'string' && /^#[0-9a-f]{6}$/i.test(value) ? value : fallback;
  }

  function mixColor(first, second, amount) {
    let result = '#';
    for (let offset = 1; offset < 7; offset += 2) {
      const a = parseInt(first.slice(offset, offset + 2), 16);
      const b = parseInt(second.slice(offset, offset + 2), 16);
      result += Math.round(a + (b - a) * amount).toString(16).padStart(2, '0');
    }
    return result;
  }

  function luminance(color) {
    const channels = [1, 3, 5].map(offset => {
      const channel = parseInt(color.slice(offset, offset + 2), 16) / 255;
      return channel <= 0.04045 ? channel / 12.92 : Math.pow((channel + 0.055) / 1.055, 2.4);
    });
    return channels[0] * 0.2126 + channels[1] * 0.7152 + channels[2] * 0.0722;
  }

  function contrast(first, second) {
    const a = luminance(first);
    const b = luminance(second);
    return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
  }

  function readableColor(color, backgrounds, minimum) {
    const minimumContrast = candidate => Math.min(...backgrounds.map(background => contrast(candidate, background)));
    if (minimumContrast(color) >= minimum) {
      return color;
    }
    const target = minimumContrast('#ffffff') >= minimumContrast('#000000') ? '#ffffff' : '#000000';
    for (let step = 1; step <= 100; step += 1) {
      const candidate = mixColor(color, target, step / 100);
      if (minimumContrast(candidate) >= minimum) {
        return candidate;
      }
    }
    return target;
  }

  function applyTheme(theme) {
    const background = validColor(theme.background, '#0a0d10');
    const terminalForeground = validColor(theme.foreground, '#9fb0c0');
    const surface = mixColor(background, terminalForeground, 0.055);
    const surfaces = [background, surface];
    const foreground = readableColor(terminalForeground, surfaces, 4.5);
    const cursor = validColor(theme.cursor, terminalForeground);
    const selection = validColor(theme.selectionBackground, mixColor(background, cursor, 0.30));
    const backgroundLuminance = luminance(background);
    const accent = readableColor(cursor, surfaces, 3);
    const rootStyle = document.documentElement.style;
    rootStyle.colorScheme = backgroundLuminance > 0.5 ? 'light' : 'dark';
    rootStyle.setProperty('--terminal-background', background);
    rootStyle.setProperty('--foreground', foreground);
    rootStyle.setProperty('--selection', selection);
    rootStyle.setProperty('--surface', surface);
    rootStyle.setProperty('--border', mixColor(background, terminalForeground, 0.24));
    rootStyle.setProperty('--muted', readableColor(mixColor(background, terminalForeground, 0.80), surfaces, 4.5));
    rootStyle.setProperty('--accent', accent);
    // Fainter than typed text, yet readable on every packaged theme.
    rootStyle.setProperty('--ghost', readableColor(mixColor(background, terminalForeground, 0.55), [background], 3));
    rootStyle.setProperty('--on-accent',
      contrast('#000000', accent) >= contrast('#ffffff', accent) ? '#000000' : '#ffffff');
    searchPalette = {
      matchBackground: mixColor(background, terminalForeground, 0.10),
      matchBorder: accent,
      matchOverviewRuler: accent,
      activeMatchBackground: mixColor(background, accent, 0.18),
      activeMatchBorder: foreground,
      activeMatchColorOverviewRuler: foreground
    };

    if (!searchElement.hidden && searchInput.value) {
      // Rebuild decoration colors without advancing the selected result or scrolling.
      const selected = terminal.getSelectionPosition();
      const viewport = terminal.buffer.active.viewportY;
      const restoreSelection = () => {
        if (selected) {
          terminal.select(selected.start.x, selected.start.y,
            (selected.end.y - selected.start.y) * terminal.cols + selected.end.x - selected.start.x);
        }
      };
      searchAddon.clearDecorations();
      restoreSelection();
      searchAddon.findNext(searchInput.value, searchOptions());
      restoreSelection();
      terminal.scrollToLine(viewport);
    }
  }

  function findNext() {
    const value = searchInput.value;
    if (value) {
      searchAddon.findNext(value, searchOptions());
    }
  }

  function findPrevious() {
    const value = searchInput.value;
    if (value) {
      searchAddon.findPrevious(value, searchOptions());
    }
  }

  function showSearch() {
    searchElement.hidden = false;
    searchInput.focus();
    searchInput.select();
  }

  function hideSearch() {
    searchAddon.clearDecorations();
    searchElement.hidden = true;
    terminal.focus();
  }

  searchInput.addEventListener('input', findNext);
  searchInput.addEventListener('keydown', function (event) {
    if (composing(event)) return;
    if (event.key === 'Escape') {
      event.preventDefault();
      hideSearch();
    } else if (event.key === 'Enter') {
      event.preventDefault();
      if (event.shiftKey) {
        findPrevious();
      } else {
        findNext();
      }
    }
  });
  searchPrevious.addEventListener('click', findPrevious);
  searchNext.addEventListener('click', findNext);
  searchClose.addEventListener('click', hideSearch);

  function composing(event) {
    return event.isComposing || event.keyCode === 229 || event.getModifierState?.('AltGraph');
  }

  // Text such as "Ctrl+Shift+Backslash". Every modifier must match, so the combination with
  // Shift is never taken for the one without it. An empty text turns the shortcut off.
  function parsePaneShortcut(action, text) {
    const parts = typeof text === 'string' ? text.slice(0, 64).split('+') : [''];
    const code = parts.pop();
    if (!code) return null;
    return { action, code, ctrl: parts.includes('Ctrl'), alt: parts.includes('Alt'), shift: parts.includes('Shift') };
  }

  // The Korean won key and the English backslash key are both "Backslash". Keyboards with an
  // extra backslash or yen key report their own code for the same character.
  function physicalKey(event) {
    return event.code === 'IntlBackslash' || event.code === 'IntlYen' ? 'Backslash' : event.code;
  }

  function handlePaneShortcut(event) {
    if (event.metaKey || event.target === searchInput) return false;
    // Some Windows input sources provide the arrow name without a physical scan code.
    const code = /^Arrow(Left|Right|Up|Down)$/.test(event.key) ? event.key : physicalKey(event);
    if (!paneNavigation && code?.startsWith('Arrow')) return false;
    const shortcut = paneShortcuts.find(item => item.code === code &&
      item.ctrl === event.ctrlKey && item.alt === event.altKey && item.shift === event.shiftKey);
    if (!shortcut) return false;
    // Taken by the app, also in full-screen programs, so the remote side never sees the key.
    event.preventDefault();
    event.stopPropagation();
    if (!event.repeat) {
      if (shortcut.action.startsWith('focus')) {
        autosuggest.pause();
        move = ++nextMove;
        post({ type: 'appShortcut', action: shortcut.action, id: move });
      } else post({ type: 'appShortcut', action: shortcut.action });
    }
    return true;
  }

  // Settings and Multi Command cover the terminal, but take a moment to appear. Keys typed until
  // then must not reach the hidden shell. The host focuses the terminal again when they close.
  function releaseInput(event) {
    if (terminalElement.contains(event.target)) terminal.blur();
  }

  function handleAppShortcut(event) {
    if (composing(event)) {
      return false;
    }
    if (handlePaneShortcut(event)) {
      return true;
    }
    // Full-screen programs keep their own keys, except tab selection: Ctrl+1..9
    // switches tabs in every screen mode, as it does in a browser.
    const fullScreenProgram = terminal.buffer.active.type === 'alternate' &&
      terminalElement.contains(event.target);
    if (!fullScreenProgram && event.altKey && !event.ctrlKey && !event.shiftKey) {
      const navigationMatch = /^Digit([1-9])$/.exec(event.code);
      if (navigationMatch) {
        event.preventDefault();
        event.stopPropagation();
        // The same key opens and closes a panel, so a held key must act only once.
        if (event.repeat) {
          return true;
        }
        // The host handles Alt+2 and Alt+5 asynchronously. Do not type into the old shell between
        // this shortcut and WinUI taking focus for the Hosts search box or the chat question.
        if ((navigationMatch[1] === '2' || navigationMatch[1] === '5') && terminalElement.contains(event.target)) terminal.blur();
        post({ type: 'appShortcut', action: 'navigate', number: Number(navigationMatch[1]) });
        if (navigationMatch[1] === '6' || navigationMatch[1] === '7') releaseInput(event);
        return true;
      }
    }

    if (event.ctrlKey && !event.altKey && !event.shiftKey && !event.metaKey) {
      const tabMatch = /^Digit([1-9])$/.exec(event.code);
      let action = null;
      let number = 0;
      if (tabMatch) {
        action = 'selectTab';
        number = Number(tabMatch[1]);
      } else if (fullScreenProgram) {
        return false;
      } else if (event.code === 'KeyT') {
        action = 'newTab';
      } else if (event.code === 'Comma') {
        action = 'settings';
      }

      if (action) {
        event.preventDefault();
        event.stopPropagation();
        if (!event.repeat) {
          post({ type: 'appShortcut', action: action, number: number });
          if (action === 'settings') releaseInput(event);
        }
        return true;
      }
    }

    // Ctrl+N, Ctrl+W and Ctrl+R belong to the shell, so the tab actions also need Shift.
    // Full-screen programs keep these keys, as they keep Ctrl+T.
    if (!fullScreenProgram && event.ctrlKey && event.shiftKey && !event.altKey && !event.metaKey) {
      let action = null;
      if (event.code === 'KeyN') {
        action = 'newSsh';
      } else if (event.code === 'KeyW') {
        action = 'closeTab';
      } else if (event.code === 'KeyR') {
        action = 'reconnect';
      }

      if (action) {
        event.preventDefault();
        event.stopPropagation();
        if (!event.repeat) {
          // The host moves focus to Quick Connect asynchronously. Do not type into the old
          // shell until then.
          if (action === 'newSsh' && terminalElement.contains(event.target)) terminal.blur();
          post({ type: 'appShortcut', action: action });
        }
        return true;
      }
    }

    return false;
  }

  // Capture before xterm's hidden textarea or the search input sees the key so the
  // application shortcut has identical behaviour for every focus target in WebView2.
  document.addEventListener('keydown', handleAppShortcut, true);

  terminal.attachCustomKeyEventHandler(function (event) {
    if (event.type !== 'keydown' || composing(event)) {
      return true;
    }

    // Shift+Tab accepts a visible suggestion. Tab itself always goes to the shell.
    if (!move && !composition && autosuggest.key(event)) {
      event.preventDefault();
      return false;
    }

    // Optional key codes for remote systems that expect them. Off by default.
    if (!event.ctrlKey && !event.altKey && !event.shiftKey && !event.metaKey) {
      let sequence = null;
      if (backspaceControlH && event.key === 'Backspace') {
        sequence = '\x08';
      } else if (homeEndTilde && event.key === 'Home') {
        sequence = '\x1b[1~';
      } else if (homeEndTilde && event.key === 'End') {
        sequence = '\x1b[4~';
      }
      if (sequence) {
        event.preventDefault();
        sendKey(sequence);
        return false;
      }
    }

    // Ctrl+^ (0x1E), which xterm does not send for this key. Ctrl+6 without Shift selects a tab.
    if (event.ctrlKey && event.shiftKey && !event.altKey && !event.metaKey && event.code === 'Digit6') {
      event.preventDefault();
      sendKey('\x1e');
      return false;
    }

    const key = event.key.toLowerCase();
    if (event.ctrlKey && !event.altKey && key === 'f' &&
        (event.shiftKey || terminal.buffer.active.type !== 'alternate')) {
      event.preventDefault();
      showSearch();
      return false;
    }

    // A held key is consumed but acts once: no repeated copies and no repeated pastes.
    // Ctrl+Insert without a selection does nothing.
    const insert = event.key === 'Insert' && !event.altKey && !event.metaKey;
    if ((insert && event.ctrlKey && !event.shiftKey) ||
        (event.ctrlKey && event.shiftKey && key === 'c' && terminal.hasSelection())) {
      event.preventDefault();
      if (!event.repeat) copySelection(selectionAnchor());
      return false;
    }

    if ((insert && event.shiftKey && !event.ctrlKey) ||
        (event.ctrlKey && event.shiftKey && key === 'v')) {
      event.preventDefault();
      if (!event.repeat) post({ type: 'pasteRequest', id: move });
      return false;
    }

    return true;
  });

  // user: the person typed or pasted this. A terminal also answers its program by itself, for
  // example with its cursor position, and those answers start with Esc like an arrow key does.
  function sendKey(data, id = move) {
    post(id ? { type: 'moveKey', id, data } : { type: 'input', data, user: true });
    if (!id) autosuggest.input(data, 'typed');
  }

  // Bind a composition to its starting pane, even if another move starts before commit.
  // Without a move (id 0) that pane is this one.
  const textarea = terminal.textarea;
  textarea.addEventListener('compositionstart', () => {
    autosuggest.pause();
    composition = { id: move, blurred: false };
  });
  textarea.addEventListener('compositionend', event => {
    const route = composition;
    composition = null;
    if (!route) return;
    // xterm 6 defers its textarea read by one timer. Enter can force an early read of an
    // empty or partial value, and a blur clears it first: a shortcut that takes the focus
    // would lose the last syllable. Use the browser's final text once.
    const data = event.data;
    if (data && data.length <= maxInputLength) sendKey(data, route.id);
    if (route.blurred) post({ type: 'moveEnd', id: route.id });
    // A busy page can commit several syllables before that timer, which then reads all of them.
    // xterm set its timer for this commit first, so nothing is left to read when this one runs.
    imeEcho += data;
    clearTimeout(imeTimer);
    imeTimer = setTimeout(() => { imeEcho = ''; }, 0);
  });

  // Direct insertText (e.g. the Windows emoji picker) has no paired onKey.
  terminalElement.addEventListener('input', event => {
    if (move && event.target === textarea && !event.isComposing && event.inputType === 'insertText' && event.data) {
      moveKey = event.data;
    }
  }, true);

  textarea.addEventListener('input', () => { moveKey = null; });
  terminal.onKey(function ({ key, domEvent }) {
    if (composing(domEvent)) return;
    typedKey = key;
    if (move) moveKey = key;
  });
  terminal.onData(function (data) {
    if (moveKey !== null) {
      const matches = moveKey === data;
      moveKey = null;
      if (matches && data.length <= maxInputLength) return sendKey(data);
    }
    // xterm reads committed text in order, in one or more pieces, and an early read can be empty.
    // Take exactly that much off. A key or a paste is new input, also when it looks the same.
    const typed = typedKey === data;
    typedKey = null;
    if (imeEcho && !typed && !pasting) {
      if (imeEcho.startsWith(data)) {
        imeEcho = imeEcho.slice(data.length);
        return;
      }
      // The deferred read can include text inserted right after the commit.
      if (data.startsWith(imeEcho)) {
        data = data.slice(imeEcho.length);
        imeEcho = '';
      }
    }
    if (typeof data === 'string' && data.length <= maxInputLength) {
      const user = typed || pasting || !data.startsWith('\x1b');
      post({ type: 'input', data: data, user: user });
      // The terminal's own replies to a program are not typing.
      if (user) autosuggest.input(data, pasting ? 'paste' : 'typed');
    }
  });

  // Classic mouse reporting uses raw bytes. Passing these through onData's
  // UTF-8 path would change high column numbers into multi-byte sequences.
  terminal.onBinary(function (data) {
    if (data.length <= 64) post({ type: 'binaryInput', data: data });
  });

  terminal.onResize(scheduleFit);
  terminal.onTitleChange(function (title) {
    post(titleMessage(title));
  });

  function applyOptions(message) {
    // A taller ConPTY screen adds empty rows below instead of taking lines back from the scrollback.
    // xterm has to do the same, or both write to different rows and lines get lost.
    if (message.windowsPtyBuild > 0 && !terminal.options.windowsPty.backend) {
      terminal.options.windowsPty = { backend: 'conpty', buildNumber: message.windowsPtyBuild };
    }
    const theme = message.theme || terminal.options.theme || {};
    terminal.options.fontFamily = typeof message.fontFamily === 'string'
      ? message.fontFamily.slice(0, 256)
      : terminal.options.fontFamily;
    terminal.options.fontSize = Number.isInteger(message.fontSize)
      ? Math.max(8, Math.min(32, message.fontSize))
      : terminal.options.fontSize;
    // The copy bubble always stays two sizes below the terminal text.
    if (copyToast) copyToast.style.fontSize = (terminal.options.fontSize - 2) + 'px';
    terminal.options.cursorStyle = ['block', 'bar', 'underline'].includes(message.cursorStyle)
      ? message.cursorStyle
      : 'bar';
    cursorBlink = message.cursorBlink !== false;
    terminal.options.cursorBlink = cursorBlink;
    backspaceControlH = message.backspaceControlH === true;
    homeEndTilde = message.homeEndTilde === true;
    paneNavigation = message.paneNavigation === true;
    paneShortcuts = [
      parsePaneShortcut('splitPane', message.splitPaneShortcut),
      parsePaneShortcut('splitPaneDown', message.splitPaneDownShortcut),
      parsePaneShortcut('mergePane', message.mergePaneShortcut),
      ...['Left', 'Right', 'Up', 'Down'].map(direction =>
        parsePaneShortcut('focus' + direction, 'Ctrl+Alt+Arrow' + direction))
    ].filter(Boolean);
    terminal.options.scrollback = Number.isInteger(message.scrollback)
      ? Math.max(100, Math.min(50000, message.scrollback))
      : 5000;
    terminal.options.screenReaderMode = message.screenReaderMode === true;
    terminal.options.minimumContrastRatio = message.contrastCorrection === false ? 1 : readableContrastRatio;
    terminal.options.theme = theme;

    applyTheme(theme);

    korean = message.language === 'ko';
    searchInput.placeholder = korean ? '터미널 출력 검색' : 'Search terminal output';
    searchElement.setAttribute('aria-label', korean ? '터미널 출력 검색' : 'Search terminal output');
    searchPrevious.setAttribute('aria-label', korean ? '이전 일치 항목' : 'Previous match');
    searchNext.setAttribute('aria-label', korean ? '다음 일치 항목' : 'Next match');
    searchClose.setAttribute('aria-label', korean ? '검색 닫기' : 'Close search');
    scheduleFit();
  }

  bridge.addEventListener('message', function (event) {
    const message = event.data;
    if (!message || message.version !== protocolVersion || typeof message.type !== 'string') {
      return;
    }

    try {
      switch (message.type) {
        case 'write': {
          if (typeof message.data !== 'string' || !Number.isSafeInteger(message.id)) {
            return;
          }
          const bytes = decodeBase64(message.data);
          terminal.write(bytes, function () {
            post({ type: 'writeComplete', id: message.id });
          });
          break;
        }
        case 'copied':
          // The host wrote this request to the clipboard. An older request is stale.
          if (message.id === copyRequestId && copyAnchor) {
            showCopyToast(copyAnchor, korean ? '복사되었습니다.' : 'Copied.');
            copyAnchor = null;
          }
          break;
        case 'reset':
          clearClipboardState();
          if (outputCapture.recording) {
            outputCapture.stopRecording();
            post({ type: 'recordingStopped' });
          }
          terminal.reset();
          autosuggest.reset();
          post(titleMessage(''));
          terminal.clear();
          if (typeof message.text === 'string' && message.text.length > 0) {
            terminal.write(message.text.slice(0, 4096));
          }
          break;
        case 'copyScreen': {
          const text = outputCapture.visibleText();
          if (!text) {
            post({ type: 'outputCopyUnavailable', id: message.id });
            break;
          }
          // Split bridge messages instead of silently truncating a very large screen.
          post({ type: 'outputCopyStart', id: message.id });
          for (const chunk of window.SuttyOutputCapture.copyChunks(text)) {
            post({ type: 'outputCopyChunk', id: message.id,
              text: chunk });
          }
          post({ type: 'outputCopyEnd', id: message.id });
          break;
        }
        case 'pasteTooLarge':
          // The host rejected a paste, or confirms the rejection reported below.
          showPasteLimit();
          break;
        case 'moveStay':
          if (composition?.id === message.id && message.id === move) composition.id = 0;
          if (message.id === move) endMove();
          break;
        case 'paneNavigation':
          paneNavigation = message.paneNavigation === true;
          if (!paneNavigation) endMove();
          break;
        case 'autosuggest':
          autosuggestConfig = {
            level: message.level, shell: message.shell, echo: message.echo === true,
            nonce: message.nonce, items: message.items
          };
          applyAutosuggest();
          break;
        case 'options':
          applyOptions(message);
          applyAutosuggest();
          // Lets the host remove its loading logo once the selected theme is painted.
          post({ type: 'optionsApplied' });
          break;
        case 'paste':
          if (typeof message.text !== 'string') break;
          if (message.text.length > maxPasteLength) post({ type: 'pasteTooLarge' });
          else {
            pasting = true;
            try { terminal.paste(message.text); } finally { pasting = false; }
          }
          break;
        case 'focus':
          terminal.focus();
          break;
        case 'findNext':
          showSearch();
          if (typeof message.text === 'string') {
            searchInput.value = message.text.slice(0, 1024);
          }
          findNext();
          break;
        case 'findPrevious':
          showSearch();
          if (typeof message.text === 'string') {
            searchInput.value = message.text.slice(0, 1024);
          }
          findPrevious();
          break;
        default:
          break;
      }
    } catch (error) {
      reportError(error);
    }
  });

  const resizeObserver = new ResizeObserver(scheduleFit);
  resizeObserver.observe(terminalRoot);
  window.addEventListener('focus', function () {
    if (searchElement.hidden) terminal.focus();
    else searchInput.focus();
  });
  try {
    applyOptions({});
  } catch (error) {
    // Without a first theme the host must not keep waiting for this page.
    reportError(error);
    return;
  }
  scheduleFit();
  post({ type: 'ready', text: 'xterm.js 6.0.0' });
}());
