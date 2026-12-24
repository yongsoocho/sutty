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
