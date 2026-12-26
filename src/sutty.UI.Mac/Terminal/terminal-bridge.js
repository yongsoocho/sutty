// Runs before every script of the shared terminal page. The page talks to its host through
// window.chrome.webview, as WebView2 provides it. This gives WKWebView the same two members,
// so the page is used unchanged on both platforms.
(function () {
  'use strict';

  const listeners = [];
  const host = window.webkit.messageHandlers.sutty;
  const post = message => host.postMessage(JSON.stringify(message));
  window.chrome = Object.freeze({
    webview: Object.freeze({
      postMessage: post,
      addEventListener: (type, listener) => { if (type === 'message') listeners.push(listener); }
    })
  });
  Object.defineProperty(window, 'suttyReceive', {
    value: data => { for (const listener of listeners) listener({ data }); }
  });

  // The menu's Copy and Paste act on what is being edited: the terminal or the search box. The
  // host asks for the target before it reads the clipboard. If the focus has moved since then,
  // nothing is pasted, so text meant for a search never runs in a shell.
  const searchInput = () => document.getElementById('search-input');
  const target = () => document.activeElement === searchInput() ? 'search' : 'terminal';
  Object.defineProperty(window, 'suttyEdit', { value: Object.freeze({
    target,
    selection: () => {
      if (target() === 'terminal') return window.suttyTranscript.selection();
      const input = searchInput();
      return input.value.slice(input.selectionStart, input.selectionEnd);
    },
    paste: (text, requested) => {
      if (requested !== target()) return 'moved';
      if (requested === 'terminal') {
        window.suttyReceive({ version: 1, type: 'paste', text });
      } else {
        const input = searchInput();
        input.setRangeText(text.slice(0, 1024).replace(/[\r\n]+/g, ' ').trimEnd(),
          input.selectionStart, input.selectionEnd, 'end');
        input.dispatchEvent(new Event('input', { bubbles: true }));
      }
      return requested;
    }
  }) });

  // The page takes Ctrl+T, Ctrl+F, Ctrl+digit and Alt+digit for the Windows app. On a Mac the
  // app shortcuts use Command, Control belongs to the shell and Option types a character.
  // Window capture comes before the page's own document listener.
  const controlKeys = {
    KeyT: '\x14', KeyF: '\x06', Digit2: '\x00', Digit3: '\x1b', Digit4: '\x1c',
    Digit5: '\x1d', Digit6: '\x1e', Digit7: '\x1f', Digit8: '\x7f'
  };
  window.addEventListener('keydown', event => {
    if (event.isComposing || event.keyCode === 229 || event.metaKey || event.shiftKey ||
        event.target?.id === 'search-input') return;
    let data;
    if (event.ctrlKey && !event.altKey) data = controlKeys[event.code];
    else if (event.altKey && !event.ctrlKey && /^Digit[1-9]$/.test(event.code) && event.key.length === 1) data = event.key;
    if (data === undefined) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    post({ version: 1, type: 'input', data });
  }, true);
}());
