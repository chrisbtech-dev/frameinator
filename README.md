# Frameinator

A photo frame for [Immich](https://immich.app) that runs on old tablets. The frame page needs nothing newer
than Safari 12 (an iPad Air 1 from 2013 works), and everything else happens on your server: the browser never
sees your Immich address or API key.

- Photos from the Immich albums you pick (or your whole library), shuffled, every photo once before repeats
- New photos added to those albums show up next (checked every 15 minutes by default, or on demand)
- Slow zoom and pan, crossfades, and a blurred background behind photos that don't fill the screen
- Optional date taken, location, description and a clock, each placed in the corner you choose
- Optional upcoming events from your calendars (Google, iCloud, Outlook or any iCal link), styled your way
- Tap the left, middle or right of the screen for previous, pause and next
- Set up from any phone or computer, with a live preview

Tested with Immich v3.3. Frameinator is an independent project, not affiliated with or endorsed by Immich.

For why I built it and a walkthrough of setup with screenshots, see
[Frameinator is now open source](https://blog.chrisbtech.com/posts/frameinator-is-now-open-source) on my blog.

## Run it with Docker

It's a single container, for `linux/amd64` and `linux/arm64`. With Docker Compose, all you need is
[`docker-compose.yml`](docker-compose.yml):

```bash
mkdir frameinator && cd frameinator
curl -fsSLO https://raw.githubusercontent.com/chrisbtech-dev/frameinator/master/docker-compose.yml
docker compose up -d
```

Or with plain Docker:

```bash
docker run -d --name frameinator --restart unless-stopped -p 8777:8080 -v frameinator-data:/data ghcr.io/chrisbtech-dev/frameinator:latest
```

Then:

1. On a phone or computer, open `http://<your-server>:8777/setup`.
2. Enter your Immich address and an API key, test, and save.
   - Use the address your server reaches Immich on, e.g. `192.168.1.50` with port `2283` (Immich's default).
     HTTPS is assumed; tick **Use HTTP** for a plain-HTTP Immich on your home network. **Not `localhost`**:
     inside a container, `localhost` is the container itself.
   - Create the key in Immich under **Account Settings → API Keys** with `album.read`, `asset.read` and
     `asset.view`. Best: create it for a separate Immich user that the frame's albums are shared with (see
     [Security](#security)).
3. Write down the **setup PIN** shown after saving. It's shown only once, and you'll need it to change settings later.
4. Pick albums and adjust the display, then open `http://<your-server>:8777/` on the tablet.

To update, run `docker compose pull && docker compose up -d` (or pull and recreate the container); your settings
stay in the volume. To build the image yourself instead, clone this repository and run `docker compose up -d --build`.

### Recommended setup

Frameinator is light: one instance is plenty for every frame in the house. Measured against a test Immich with a
1000-photo album, the load of 200 tablets on the default 30 second interval took about 2% of one CPU core and
120 MB of memory, with photos served in under 10 ms. Flat out, it topped out at about 250 photos a second, which is
roughly 7,000 tablets' worth, and even then Immich and the network were the limit, not Frameinator.

**Server**

| | Recommended |
|---|---|
| CPU / memory | 1 core, 256 MB is plenty (a 512 MB VM or LXC leaves room for the OS) |
| Disk | Nothing to speak of; `/data` holds a settings file and its encryption keys |
| Network | On the same network as Immich. Every photo passes through Frameinator (about 200 KB each) |
| Instances | One for all your tablets. There's no need for one per frame |

To cap it under Docker Compose, add this to the `frameinator` service:

```yaml
    mem_limit: 256m
    cpus: 1
```

**Immich**

- Give the frame its own Immich user and share the frame's albums with it, then make the API key as that user with
  only `album.read`, `asset.read` and `asset.view`. The key can then only ever see what you've shared.
- Pick albums on the setup page. With none picked, the frame shows the key user's own timeline, which is empty for a
  user made just for the frame.
- Leave Immich's thumbnail settings at their defaults. The frame shows Immich's preview size, which looks right on
  tablets and keeps each photo small.

**Display**

- **Slide interval:** the default 30 seconds is a good place to start. Shorter is fine for the server (5 seconds is
  the minimum); it mostly matters for how restful the frame feels.
- **Check for new photos:** every 15 minutes (the default and the minimum) is cheap even for big albums. Use
  **Check now** on the setup page when you've just added something and don't want to wait.

**Where it runs**

| You want... | Settings |
|---|---|
| Frames at home only (most setups) | Defaults. No access key, `/setup` works from your local network only |
| Frames outside your home too, or HTTPS (e.g. an iCUE display) | A reverse proxy with HTTPS, an access key (`FRAMEINATOR_ACCESS_KEY`), and `FRAMEINATOR_BIND=127.0.0.1` if the proxy is on the same host. See [Behind a reverse proxy](#behind-a-reverse-proxy-eg-nginx-proxy-manager) |
| To change settings from outside | Only with a login in front of `/setup` at the proxy, plus `Setup__AllowRemote=true` |

Either way, write down the setup PIN, and back up the `frameinator-data` volume if you'd rather not set it up again.

### Setup PIN

Once Frameinator is set up, changing anything on `/setup` needs the PIN, so other people on your network
can't change your frame. It's shown **once**, at the end of setup (or, if you connected Immich through
environment variables, once in the log at the first start). Only a one-way hash of it is stored.

Forgot it? This prints a new one (the old one stops working; no restart needed):

```bash
docker compose exec frameinator dotnet SSR_Frameinator.Web.dll --reset-pin
```

To choose your own instead, set `Setup__Pin`. Wrong guesses block only the device making them: five in a row
block it for 1 minute, then 5, 15 and 60 minutes for each further five. Fifty wrong guesses within 15 minutes
from anywhere block setup for everyone for 15 minutes.

### Security

What Frameinator protects, and what it doesn't:

- **The setup page only works from your local network** (private addresses, plus Tailscale-style 100.64.x.x).
  From anywhere else `/setup` simply doesn't exist, even through a reverse proxy. To allow it, set
  `Setup__AllowRemote=true`, and then put a login in front of `/setup` at the proxy.
- **The setup PIN** keeps other people who can open the page (guests, kids) from changing the frame. It isn't
  meant to stop a determined attacker on the internet; keeping setup local (above) is what does that.
- **The access key** (optional) keeps the frame and its photos private when it's reachable from the internet.
- **Saved secrets** (the Immich API key and calendar links) are encrypted in `settings.json`, but the keys to
  them live in the same `/data` volume. That keeps a copied settings file unreadable; it doesn't protect against
  anyone who can read the whole volume or the server. Treat the volume and its backups as private.
- **Limit what the API key can see.** The key only needs read access (`album.read`, `asset.read`,
  `asset.view`), so a leaked key can't change or delete anything, but it can see that user's photos. For the
  smallest exposure, create a separate Immich user for the frame and share just the frame's albums with it. The
  frame itself only ever serves photos from the chosen albums.
- **Plain HTTP on a home network** means the PIN and API key cross it unencrypted when you use the setup page.
  That's usually fine at home; through a reverse proxy, use HTTPS.

The setup page's **Administration** section shows how your installation is set up, warns about risky
combinations (for example a reverse proxy in front of a frame without an access key), and explains how to change
each setting.

### Behind a reverse proxy (e.g. Nginx Proxy Manager)

To reach the frame from outside your network:

1. **Set an access key**, so nothing (the frame, your photos) is visible without it:

   ```bash
   # .env next to docker-compose.yml
   FRAMEINATOR_ACCESS_KEY=<a long random value, e.g. from: openssl rand -hex 16>
   ```

   Then open the frame and type the key into the box it shows (or open `https://frame.example.com/?key=<your key>`
   directly). Ten wrong keys from one address block it from trying for ten minutes. The key is remembered in a cookie,
   but keep it in the tablet's bookmark or home-screen link: on iOS, a home-screen app has its own cookies. The
   setup page shows the full link after you unlock it. Health checks and static CSS/JS stay reachable without
   the key.
2. **Use HTTPS** at the proxy (in Nginx Proxy Manager: the SSL tab, a Let's Encrypt certificate, "Force SSL").
3. **Point the proxy at Frameinator**: on the same Docker network, `frameinator:8080` (the port inside the
   container); otherwise the server's address and port 8777. Set `FRAMEINATOR_BIND=127.0.0.1` when the proxy runs
   directly on the same host.
4. **Keep setup local.** That's the default: through the proxy, `/setup` answers "not found" to anyone outside
   your network, so you keep using `http://<your-server>:8777/setup` at home. You can also block it at the proxy
   (in Nginx Proxy Manager, a custom location for `/setup` and one for `/_blazor` with `deny all;` in their
   advanced configuration).
5. **Only if you want setup from outside:** set `Setup__AllowRemote=true`, turn on **Websockets Support** in the
   proxy (the setup page needs it), and put a login in front of the site or at least `/setup` and `/_blazor` (an
   Nginx Proxy Manager Access List, or a sign-in service such as Authelia). Don't put that login in front of the
   frame itself: a tablet on a wall can't answer a login prompt.

Frameinator trusts `X-Forwarded-For`/`-Proto` only from proxies on the local network, and only the last hop.
With two proxies in a row (for example Cloudflare in front of Nginx Proxy Manager), visitors appear as the outer
proxy's address, so remote setup stays blocked: it fails closed. The proxy's access logs contain the frame's link
with its key; treat them as private.

### Settings and data

Everything the setup page saves (the Immich address, the API key and calendar links encrypted, albums, display
options and the PIN's hash) lives in the `frameinator-data` volume, mounted at `/data`, together with the keys
that decrypt those secrets. Keep that volume and you keep your settings; delete it to start over. Keep its
backups private (see [Security](#security)).

| Environment variable | Purpose |
|---|---|
| `Setup__Pin` | Your own setup PIN instead of the generated one |
| `Setup__AllowRemote` | `true` to allow `/setup` from outside the local network (put a login in front of it) |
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
many days and events to show, and which details each event shows. The links are saved with the other settings
(encrypted like the API key; see [Security](#security)) and never reach the tablet; Frameinator's server needs
internet access to download them (every 15 minutes).

### Inside another page (iCUE, dashboards)

The frame can be shown inside other pages, such as a Corsair iCUE web widget or a dashboard's iframe (the setup
page can't, so no other site can overlay the PIN form). Use the frame's address, with `?key=…` if you've set an
access key: the frame passes the key along with its own requests, because embedded pages often don't get cookies.

Many of these widgets only accept `https://` addresses. You don't have to expose Frameinator to the internet for
that: give it a name on your own domain in Nginx Proxy Manager, get the certificate with a **DNS challenge**
(e.g. Cloudflare, on the SSL tab), and point that name at the proxy's address on your home network (a DNS record
with the private address, or your router's local DNS). The certificate is real, but the address only works at home.

### Tablet tips

- **Full screen on an iPad:** open the frame in Safari, tap Share → **Add to Home Screen**, and start it from that
  icon. If you added it before Frameinator v0.3.0, remove the icon and add it again.

- Immich's preview images must be **JPEG** (Administration → Settings → Image Settings → Preview).
  Old Safari can't show WebP.
- Use the tablet's kiosk/guided-access mode and turn off auto-lock.

## Development

A .NET 11 solution: `SSR_Frameinator.Web` is the app (pages, the frame's endpoints) and hosts
`SSR_Frameinator.Core` (Immich client, photo pool, settings, setup PIN) in-process. `SSR_Frameinator.AppHost`
runs it under Aspire: run the AppHost from Rider/Visual Studio or `dotnet run --project SSR_Frameinator.AppHost`.
Settings are saved in `SSR_Frameinator.Web/data/` (git-ignored). In Development, `/dev/immich/*` and `/dev/pool`
help poke at Immich and the pool. Tests: `dotnet test SSR_Frameinator.Core.Tests`.

The tests run on every push and pull request (`.github/workflows/ci.yml`). Releases: pushing a `v*.*.*` tag
builds `linux/amd64` and `linux/arm64` images, publishes them to GHCR and creates a GitHub release
(`.github/workflows/docker.yml`).

Bugs and ideas are welcome as [issues](https://github.com/chrisbtech-dev/frameinator/issues); see
[CONTRIBUTING.md](CONTRIBUTING.md). Security problems: please report them privately, see [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE).
