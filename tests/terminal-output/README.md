# Terminal output clipboard tests

Run the packaged xterm.js capture tests with Node.js:

```powershell
node --test tests/terminal-output/terminal-output.test.cjs
```

On Windows, capture real PowerShell and CMD ConPTY traffic and replay it through
the same renderer used in the app:

```powershell
$replayDirectory = Join-Path $env:TEMP 'sutty-copy-replay'
dotnet run --project tests/sutty.Terminal.SelfTest -- --capture-copy-replay $replayDirectory
$env:SUTTY_COPY_REPLAY_DIRECTORY = $replayDirectory
node --test tests/terminal-output/*.test.cjs
```

The fixtures are generated locally and contain the shell's displayed working
directory. PowerShell history saving is disabled only inside the test child.
Native replay checks that the visible screen holds the combined stdout/stderr, blank
rows, indentation, and output without a final newline.
The renderer tests also cover split UTF-8 reads, automatic cursor reports, scrolling,
full-screen programs, blank screens, soft wrapping, and clipboard message Unicode boundaries.
They also check SGR colors: the 16 palette codes, 256-color indexes, 24-bit RGB,
the `39`/`49`/`0` resets, and reads that end inside an escape sequence. The
browser bridge case checks the colors the packaged page actually paints. Colors at
3:1 or better against their cell must be exact; only fainter text may be lifted.

For the browser bridge tests, make the Playwright package available to Node.js and
install its Chromium runtime (or Microsoft Edge on Windows). Then run:

```powershell
node --test tests/terminal-output/browser-bridge.test.cjs
```

This opens a headless browser, loads the packaged `index.html`, xterm and
`sutty-terminal.js`, and substitutes only the native WebView message transport.
It checks the actual copy-message flow, scrolled and full-screen views, blank screens
reported as unavailable, and cursor preferences against
shell DECSCUSR commands. When `SUTTY_COPY_REPLAY_DIRECTORY` points to the native
capture directory above, it also replays both shells through that full browser
bridge. Browser cases are explicitly **skipped** if Playwright is unavailable;
the two native replay cases are also skipped if no capture directory is supplied.
Count only executed cases as validation. This does not exercise the Windows
clipboard API or click the button in a running Sutty window.

Clipboard text reflects the terminal's rendered output. ConPTY can encode blank
cells as erase operations, and trailing blanks are dropped;
the original stdout byte stream is not available from the rendered PTY screen.

## Windows regression checks for #135

Use an isolated test window and synthetic sessions. Follow the PID and focus checks
in AGENTS.md. Use a fake clipboard for contention and large inputs.

- Open Hosts with Alt+2 just after a split or tab change. Complete a delayed
  shell startup while the search box has focus. Type one character and Enter.
  Expect only the search box to receive them. Switch tabs explicitly with Ctrl+9
  and verify that the new terminal takes focus. Repeat with rapid panel toggles.
  Send Alt+2, a character and Enter in one input batch before the next render.
  Check both the search text and Enter target on first open and reopen.
- Fail the first screen write. Before retry, select text by drag, double-click or
  Ctrl+Insert, or switch A → B → A. Expect no stale write or completion bubble.
- In the top-right pane at 240, 242 and 310 DIP, check a single tab and overflow.
  Select, scroll, add, close, split and join. Check the native caption buttons
  and drag area after maximizing and restoring at each display scale.
- Capture two different terminals, then select an empty pane. Verify that the
  draft and both images remain, and only capture is disabled. Repeat during
  startup, failure, close and a target change during capture.
- While confirming a paste of 4,194,304 ASCII characters, change bracketed mode.
  Expect one input of 4,194,304 or 4,194,316 units according to the final mode.
  One extra source character must produce a localized warning and no input.

## Built-in autosuggestion dictionary (R17, TERM-011)

```powershell
node --test tests/terminal-output/autosuggest-dictionary.test.cjs
```

Checks the dictionary source rules, the build order, that the committed
`sutty-autosuggest-data.js` is exactly what `autosuggest/commands.json` generates
(`node autosuggest/build.cjs --check` does the same on its own), and the candidate search. It opens
no terminal, browser or shell: prompt recognition, drawing and the accept key are not
covered here.

With the browser fixture installed, run the production terminal page with synthetic
shell prompts and real keyboard events. These tests check that only a painted
suffix can be accepted, that Enter stays separate, and that interrupted input,
partial output and switching targets discard stale suggestions.

```powershell
node --test --test-name-pattern="inline suggestions" tests/terminal-output/browser-bridge.test.cjs
```
