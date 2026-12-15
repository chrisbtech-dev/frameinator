# Security

## Reporting a problem

Please don't open a public issue for a security problem. Report it privately through GitHub instead:
**Security → Report a vulnerability** on this repository. Include what you found, how to reproduce it, and which
version you're running (shown at the bottom of the setup page).

This is a hobby project maintained in spare time, so there's no guaranteed response time, but reports are taken
seriously and fixed as a priority. Only the latest release gets fixes.

## What Frameinator protects

The README's [Security](README.md#security) section describes the protections: the setup page only works from the
local network, the setup PIN, the optional access key, encrypted secrets in `/data`, and why the Immich API key
should belong to a separate Immich user.

## Known trade-offs

These are deliberate, so they aren't vulnerabilities, but they're worth knowing:

- **Before the first save, anyone on your local network can do the setup.** A fresh install has no PIN until
  setup is finished. Finish setup right after starting Frameinator.
- **Without an access key, anyone who can reach the frame sees its photos and calendar.** That's the intended
  setup for a frame on a home network. If it's reachable from outside, set an access key.
- **The access key is part of the frame's link** (`?key=...`), so it can end up in reverse proxy logs and browser
  history. That's what lets home-screen icons on iPads keep working. Treat those logs as private.
- **Wrong-key and wrong-PIN counters are kept in memory,** so restarting Frameinator resets them.
- **The keys that decrypt saved secrets live in the same `/data` volume.** A copied `settings.json` on its own is
  unreadable, but anyone who can read the whole volume can read the secrets.
