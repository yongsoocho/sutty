<p align="center">
  <img src="src/sutty.UI/Assets/sutty.svg" alt="Sutty logo" width="112" />
</p>

<h1 align="center">Sutty</h1>

Sutty is a free, open-source SSH and SFTP client for Windows and macOS. Manage remote servers, transfer files, and run local shells in one window.

**[Product specification](docs/PRODUCT_SPEC.md)** · [Documentation index](docs/README.md)

**[Website](https://yongsoocho.github.io/sutty/)** · **[Download for Windows x64](https://github.com/yongsoocho/sutty/releases/latest)** · **[Download for macOS (Apple silicon)](https://github.com/yongsoocho/sutty/releases/tag/macos-v0.8.2)** · [User guide](https://yongsoocho.github.io/sutty/guide.html)

Optimized for an effective workspace of around 1920 × 1080 or larger (after display scaling). Smaller windows may offer limited workspace.

## Key features

- **Tabbed terminals** — Switch between SSH sessions, local PowerShell, and unencrypted Telnet connections for legacy devices.
- **Saved hosts** — Bookmark servers and connect with passwords, private keys, or Windows SSH Agent.
- **SFTP transfers** — Browse local and remote folders side by side, queue transfers, and track progress.
- **Multi Command** — Save frequently used commands and run them across selected sessions.
- **SSH tunnels** — Set up local, remote, and dynamic port forwarding.
- **AI Chat** — Ask questions without leaving your terminal workspace.

## First launch on macOS

The macOS 0.8.2 stable release is for Apple silicon (M1 or later) and macOS 14 or later. This release is ad hoc signed, not Developer ID signed or notarized; Gatekeeper may block the first launch. Existing Keychain credentials may need to be entered again after an update.

1. Download the ZIP and `SHA256SUMS.txt` from the [macOS release](https://github.com/yongsoocho/sutty/releases/tag/macos-v0.8.2), then run `shasum -a 256 -c SHA256SUMS.txt` in that folder. Continue only if it prints `OK`.
2. Extract the ZIP, move `Sutty.app` to Applications and open it. Close the warning without moving the app to the Trash.
3. Open **System Settings → Privacy & Security**, scroll down and choose **Open Anyway** next to the message about Sutty.

## Keyboard shortcuts

On macOS, `Ctrl` becomes `⌘` and `Alt` becomes `⌥⌘`. `⌃` combinations go to the shell, so `⌃C` still interrupts a command.

| Action | Windows | macOS |
| --- | --- | --- |
| Switch to tab 1–8 | `Ctrl+1` … `Ctrl+8` | `⌘1` … `⌘8` |
| Switch to the last tab | `Ctrl+9` | `⌘9` |
| Split right | `Alt+\` | `⌘D` |
| Split down | `Alt+Shift+\` | `⇧⌘D` |
| Join the last split | `Ctrl+Shift+\` | `⇧⌘J` |
| Move between panes | `Ctrl+Alt+Arrow` | `⌥⌘Arrow` |
| Home, Hosts, Transfers, Commands | `Alt+1` … `Alt+4` | `⌥⌘1` … `⌥⌘4` |
| AI Chat, Multi Command, Settings | `Alt+5` … `Alt+7` | `⌥⌘5` … `⌥⌘7` |
| Back to the terminal | `Alt+8` | `⌥⌘8` |
| Files for the selected shell | `Alt+9` | `⌥⌘9` |
| New tab menu | `Ctrl+T` | `⌘T` |
| New SSH connection | `Ctrl+Shift+N` | `⌘N` |
| Close tab | `Ctrl+Shift+W` | `⌘W` |
| Reconnect | `Ctrl+Shift+R` | `⌘R` |
| Search terminal output | `Ctrl+Shift+F` | `⌘F` |
| Open Settings | `Ctrl+,` | `⌘,` |
| Copy / Paste | `Ctrl+Insert` / `Shift+Insert` | `⌘C` / `⌘V` |

On Korean keyboards, `\` is the `₩` key. You can change or turn off the split and join shortcuts in **Settings → Terminal**. If macOS Accessibility zoom shortcuts are on, `⌥⌘8` toggles zoom instead.

See the [full Windows shortcut reference](docs/KEYBOARD_SHORTCUTS.md) for details.

[Contributing](CONTRIBUTING.md) · [Report an issue](https://github.com/yongsoocho/sutty/issues) · [MIT License](LICENSE)
