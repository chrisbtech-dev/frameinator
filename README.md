# Frameinator

A photo frame for [Immich](https://immich.app) that runs on old tablets. The frame page needs nothing newer
than Safari 12 (an iPad Air 1 from 2013 works), and everything else happens on your server: the browser never
sees your Immich address or API key.

- Photos from the Immich albums you pick (or your whole library), shuffled, every photo once before repeats
- Slow zoom and pan, crossfades, and a blurred background behind photos that don't fill the screen
- Optional date taken, location, description and a clock, each placed in the corner you choose
- Optional upcoming events from your calendars (Google, iCloud, Outlook or any iCal link), styled your way
- Tap the left, middle or right of the screen for previous, pause and next
- Set up from any phone or computer, with a live preview

## Run it with Docker

It's a single container. With Docker Compose, all you need is [`docker-compose.yml`](docker-compose.yml):

```bash
git clone https://github.com/chrisbtech-dev/SSR-Frameinator.git
cd SSR-Frameinator
docker compose up -d
```

Or with plain Docker:

```bash
docker run -d --name frameinator --restart unless-stopped -p 8777:8080 -v frameinator-data:/data ghcr.io/chrisbtech-dev/ssr-frameinator:latest
```

Then:

1. On a phone or computer, open `http://<your-server>:8777/setup`.
2. Enter your Immich address and an API key, test, and save.
   - Use the address your server reaches Immich on, e.g. `192.168.1.50` with port `2283` (Immich's default).
     HTTPS is assumed; tick **Use HTTP** for a plain-HTTP Immich on your home network. **Not `localhost`**:
     inside a container, `localhost` is the container itself.
   - Create the key in Immich under **Account Settings → API Keys** with `album.read`, `asset.read` and
     `asset.view`.
3. Write down the **setup PIN** shown after saving. You'll need it to change settings later.
4. Pick albums and adjust the display, then open `http://<your-server>:8777/` on the tablet.

> The image is currently private: `docker login ghcr.io` with a GitHub token that has `read:packages`
> before pulling, or build it yourself with `docker compose up -d --build` from a clone of this repository.

### Setup PIN

Once Frameinator is set up, changing anything on `/setup` needs the PIN, so other people on your network
can't change your frame. It's shown once at the end of setup and printed in the log at every start:

```bash
docker compose logs | grep "Setup PIN"
```

To choose your own, set `Setup__Pin`. Five wrong guesses block setup for a minute.

### Reaching it from outside your network

By default Frameinator trusts your home network: anyone on it can see the frame. Before putting it behind a
reverse proxy on a public hostname, set an **access key**, so nothing (the frame, your photos, or `/setup`)
is visible without it:

```bash
# .env next to docker-compose.yml
FRAMEINATOR_ACCESS_KEY=<a long random value, e.g. from: openssl rand -hex 16>
```

Then open the frame once as `https://frame.example.com/?key=<your key>`. The key is remembered in a cookie, but
keep it in the tablet's bookmark or home-screen link: on iOS, a home-screen app has its own cookies. The setup
page shows the full link after you unlock it. Health checks and static CSS/JS stay reachable without the key;
the setup PIN still protects changing settings.

The reverse proxy must allow **WebSockets** (the setup page uses them; in Nginx Proxy Manager, turn on
"Websockets Support"). If the proxy runs in Docker too, either put it on the same Docker network and point it
at `frameinator:8080` (the port inside the container), or point it at the host's address and port 8777. Set `FRAMEINATOR_BIND=127.0.0.1` when the proxy runs
directly on the same host.

### Settings and data

Everything the setup page saves (the Immich address, the API key encrypted, albums, display options and the
PIN) lives in the `frameinator-data` volume, mounted at `/data`. Keep that volume and you keep your settings;
delete it to start over.

| Environment variable | Purpose |
|---|---|
| `Setup__Pin` | Your own setup PIN instead of the generated one |
| `Immich__ServerUrl`, `Immich__ApiKey` | Connect without the setup page (anything saved on the setup page wins) |
| `Access__Key` | Access key required for everything; empty = none (home network). In compose: `FRAMEINATOR_ACCESS_KEY` |
| `TZ` | Time zone for log timestamps only; the frame's clock uses the tablet's own time zone |

| Compose setting (in `.env` or your shell) | Purpose |
|---|---|
| `FRAMEINATOR_PORT` | Port on the server, default `8777` |
| `FRAMEINATOR_BIND` | Address to listen on, default all; `127.0.0.1` when a reverse proxy on the same host fronts it |
| `FRAMEINATOR_ACCESS_KEY` | Sets `Access__Key` |

A bind mount instead of the named volume needs to be writable by the container's non-root user:
`sudo chown -R 1654 ./data`.

### Calendars

Switch on **Calendar** in the setup page's Display step and add calendar links in iCal (ICS) format; the page
explains where to find them for Google Calendar (the calendar's **Secret address in iCal format**), iCloud (a public
calendar's `webcal://` link) and Outlook (a published calendar's ICS link). The same panel sets its corner, size, how
many days and events to show, and which details each event shows. The links are stored encrypted with the other settings and
never reach the tablet; Frameinator's server needs internet access to download them (every 15 minutes).

### Tablet tips

- **Full screen on an iPad:** open the frame in Safari, tap Share → **Add to Home Screen**, and start it from that
  icon. If you added it before Frameinator v0.3.0, remove the icon and add it again.

- Immich's preview images must be **JPEG** (Administration → Settings → Image Settings → Preview).
  Old Safari can't show WebP.
- Use the tablet's kiosk/guided-access mode and turn off auto-lock.

## Development

A .NET 10 solution: `SSR_Frameinator.Web` is the app (pages, the frame's endpoints) and hosts
`SSR_Frameinator.Core` (Immich client, photo pool, settings, setup PIN) in-process. `SSR_Frameinator.AppHost`
runs it under Aspire: run the AppHost from Rider/Visual Studio or `dotnet run --project SSR_Frameinator.AppHost`.
Settings are saved in `SSR_Frameinator.Web/data/` (git-ignored). In Development, `/dev/immich/*` and `/dev/pool`
help poke at Immich and the pool. Tests: `dotnet test SSR_Frameinator.Core.Tests`.

Releases: pushing a `v*.*.*` tag builds `linux/amd64` and `linux/arm64` images and publishes them to GHCR
(`.github/workflows/docker.yml`).
