# Frameinator

A photo frame for [Immich](https://immich.app) that runs on old tablets. The frame page needs nothing newer
than Safari 12 (an iPad Air 1 from 2013 works), and everything else happens on your server: the browser never
sees your Immich address or API key.

- Photos from the Immich albums you pick (or your whole library), shuffled, every photo once before repeats
- Slow zoom and pan, crossfades, and a blurred background behind photos that don't fill the screen
- Optional date taken, location, description and a clock, each placed in the corner you choose
- Tap the left, middle or right of the screen for previous, pause and next
- Set up from any phone or computer, with a live preview

## Run it with Docker

All you need is [`docker-compose.yml`](docker-compose.yml) from this repository:

```bash
git clone https://github.com/chrisbtech-dev/SSR-Frameinator.git
cd SSR-Frameinator
docker compose up -d
```

Then:

1. On a phone or computer, open `http://<your-server>:8080/setup`.
2. Enter your Immich address and an API key, test, and save.
   - Use the address your server reaches Immich on, e.g. `http://192.168.1.50:2283`. **Not `localhost`**:
     inside a container, `localhost` is the container itself.
   - Create the key in Immich under **Account Settings → API Keys** with `album.read`, `asset.read` and
     `asset.view`.
3. Write down the **setup PIN** shown after saving. You'll need it to change settings later.
4. Pick albums and adjust the display, then open `http://<your-server>:8080/` on the tablet.

> The images are currently private: `docker login ghcr.io` with a GitHub token that has `read:packages`
> before pulling, or build them yourself with `docker compose up -d --build` from a clone of this repository.

### Setup PIN

Once Frameinator is set up, changing anything on `/setup` needs the PIN, so other people on your network
can't change your frame. It's shown once at the end of setup and printed in the API's log at every start:

```bash
docker compose logs api | grep "Setup PIN"
```

To choose your own, set `Setup__Pin` on the `api` service. Five wrong guesses block setup for a minute.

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

Only the `web` service needs to be behind the proxy (the API has no published port). The proxy must allow
**WebSockets** (the setup page uses them; in Nginx Proxy Manager, turn on "Websockets Support"). If the proxy
runs in Docker too, either put it on the same Docker network and point it at `web:8080`, or point it at the
host's address. Set `FRAMEINATOR_BIND=127.0.0.1` when the proxy runs directly on the same host.

### Settings and data

Everything the setup page saves (the Immich address, the API key encrypted, albums, display options and the
PIN) lives in the `api-data` volume. Keep that volume and you keep your settings; delete it to start over.

| Variable (on `api`) | Purpose |
|---|---|
| `Setup__Pin` | Your own setup PIN instead of the generated one |
| `Immich__ServerUrl`, `Immich__ApiKey` | Connect without the setup page (anything saved on the setup page wins) |
| `TZ` | Time zone for log timestamps only; the frame's clock uses the tablet's own time zone |

| Variable (on `web`) | Purpose |
|---|---|
| `FRAMEINATOR_PORT` (in `.env` or your shell) | Port on the server, default `8080` |
| `FRAMEINATOR_BIND` (in `.env` or your shell) | Address to listen on, default all; `127.0.0.1` when a reverse proxy on the same host fronts it |
| `FRAMEINATOR_ACCESS_KEY` (in `.env` or your shell) | Access key required for everything; empty = none (home network) |

Bind mounts instead of the named volumes need to be writable by the containers' non-root user:
`sudo chown -R 1654 ./data`.

### Tablet tips

- Immich's preview images must be **JPEG** (Administration → Settings → Image Settings → Preview).
  Old Safari can't show WebP.
- Use the tablet's kiosk/guided-access mode and turn off auto-lock.

## Development

The solution is a .NET 10 Aspire app: `SSR_Frameinator.AppHost` runs the `Web` and `Api` projects together.
Run the AppHost from Rider/Visual Studio or `dotnet run --project SSR_Frameinator.AppHost`. Settings are saved
in `SSR_Frameinator.Api/data/` (git-ignored). Tests: `dotnet test SSR_Frameinator.Api.Tests`.

Releases: pushing a `v*.*.*` tag builds `linux/amd64` and `linux/arm64` images and publishes them to GHCR
(`.github/workflows/docker.yml`).
