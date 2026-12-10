# Security policy

## Supported versions

Only the latest release receives security fixes. Dockhaven checks for updates from **Settings → About Dockhaven → Check for updates**.

## Reporting a vulnerability

Please do **not** open a public issue for a security problem.

Report it privately through GitHub: **Security → Report a vulnerability** on this repository
(<https://github.com/tigrisloop/dockhaven/security/advisories/new>). Include the version, what you did, and what happened. You will get a reply within a few days, and a fix or a mitigation as soon as it is ready.

## What Dockhaven does and does not do

- No telemetry, no account, no background uploads.
- Network use: Open-Meteo, MET Norway and Aladhan (weather and prayer times), place-name lookup, and GitHub (update checks and downloads, verified with SHA-256).
- It installs a low-level keyboard hook only for Alt+Tab (when the 3D switcher is on) and the volume keys; keystrokes are never stored or sent anywhere.
- Settings are stored in `%LOCALAPPDATA%\Dockhaven`.
- Phone Link uses HTTP on the local network while a share is open. Use it on a trusted network and close the share afterward. Anyone who can read its network traffic can read the link and the files in transit.
- Builds are not code-signed yet. Verify a download against the checksum GitHub shows for the release asset, or build from source.
