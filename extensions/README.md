# Sutty command pack SDK v1 (MIT)

Copy clock-info.json or disk-info.json and edit it against schema.json. Distribute the UTF-8 JSON directly. No build, archive, executable entry point or account is required. Use a unique lowercase ID and increment Version on every release. API 1 supports only preview. Unknown fields, duplicate keys, other API versions and files over 64 KiB are rejected. Each pack contains up to 32 single-line printable ASCII commands of at most 256 characters.

Open Packs in the target session's command runner. Import JSON for an unverified local file or browse GitHub to search the public catalog. Review the source, ID and all commands before installing. Only update an ID from the same trusted publisher. A digest checks bytes and cannot authenticate an author. Commands may be destructive when run. Selecting one requires confirmation to replace the current draft. Check the host and command before using the existing Run control. Packs cannot initiate connections, access secrets or invoke code.

Updates retain one prior version and preserve disabled state. Restore consumes that snapshot. Remove deletes both versions. Disabled packs cannot insert drafts. Existing drafts are independent. Storage is per user under LocalAppData/Sutty/Extensions, separate from saved commands.

## Catalog contributions

Submit a PR with ID.json and a matching catalog.json entry. Compute uppercase SHA-256 over the exact LF bytes with Get-FileHash. The app fetches only these fixed repository paths via HTTPS, without redirects. Keep the index within 64 KiB and 100 entries. Reviewers must verify ownership continuity, license, version, digest and every command for unsafe effects, secrets and misleading labels. Reject obfuscated commands and unapproved changes of ownership.

Report harmful entries privately via SECURITY.md. Maintainers should remove the listing and package by reviewed PR and publish affected IDs and versions. Delisting does not change local installations. Disable or remove affected copies manually.
