# Security policy

Please report security problems privately, using **Report a vulnerability** on this repository's Security tab. Don't open a public issue.

Only the latest release gets fixes.

## What the tool is designed to do

- It treats scanned code as untrusted. It reads files but never builds, restores or runs them.
- It stays inside the folder you choose, apart from shared settings in its parent folders, unless you use `--include-outside`.
- It stays offline unless you use a NuGet check, and then contacts only `api.nuget.org`.
- It limits file sizes and blocks external XML content.

A way around any of these is a security problem worth reporting. A missed or wrong finding in a report is a normal bug, so please open an issue for that.

Reports describe weak points in a codebase. Don't attach a real one to a public issue.
