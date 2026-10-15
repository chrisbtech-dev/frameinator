# Immich Frame (Server-Rendered) — Project Context

## What this is
A fresh **Blazor Server** photo-frame app that displays photos from an existing, self-hosted **Immich** instance via its REST API. Intended to run in **kiosk mode** on low-end or older devices (old tablets, cheap Android devices) whose browsers can't handle the official Immich web UI or the existing Immich Frame project.

## Why it exists
- The existing Immich Frame project is a fork of Immich's SvelteKit frontend: JS-heavy, doesn't render on older browsers (e.g. an old iPad).
- Its setup was painful: hard-to-get-right configuration, and unset optional values (empty album IDs, missing weather config) caused null-reference errors instead of falling back to defaults.
- Goal: old-browser-friendly, and easy enough to share with other people.

## Key decisions
- **Fresh project, not a fork.** Forking means inheriting SvelteKit/Immich tooling just to rip it out. Use the Frame project only as a reference for which Immich endpoints to call and in what order.
- **Server-rendered.** Logic stays on the server. Target device is an **iPad Air 1 (iOS 12.5.7 / Safari 12)**.
- **Frame page is static SSR with no Blazor script.** .NET 10's `blazor.web.js` uses `?.`, `??`, `||=` and class `static {}` blocks, which Safari 12 can't parse, so Interactive Server (and MudBlazor) can't run there. The frame page is `[ExcludeFromInteractiveRouting]`, and `App.razor` omits `blazor.web.js` for it. `wwwroot/frame.js` (hand-written ES5) polls `frame/next` and cross-fades two `<img>` elements; `<noscript>` meta-refresh is the fallback.
- **Interactive Blazor only on admin pages** (setup/settings), which are used from a modern phone/PC.
- **One app, one image (merged in v0.2.0 for easy sharing).** Projects: `Web` (the host: Blazor pages, `/frame/*` endpoints, access key; the only thing the browser talks to), `Core` (class library hosted in-process by Web: Immich client, photo pool, settings store, setup PIN, `SetupService`, `FrameService`; registered via `builder.AddFrameinatorCore()`), `Contracts` (shared records), `Core.Tests`, `AppHost` (Aspire, runs Web only), `ServiceDefaults`. There are no internal HTTP APIs: pages call Core's services directly.
- **API key stays server-side.** The browser never sees it; images are proxied through the server.
- **Minimal required config: Immich URL + API key.** Everything else is optional with a working default.

## Design principles
- Every optional setting has a sane default. Missing config never throws.
- Validate and coerce at the boundary: null lists become empty lists when config is read, before touching any logic.
- No album filter → show a default pool (e.g. favorites or most recent), not an error.
- Optional features (weather) render only when configured and never block photos.
- Keep client CSS/JS minimal and Safari 12 safe. Frame JS is ES5 (no `let`/`const`, arrows, `fetch`, `?.`, `??`). Frame CSS avoids flex `gap`, `aspect-ratio`, `inset`, and `:is()`/`:where()`.

## Immich API notes
- Immich's API is pre-1.0 and changes between releases. **Use the OpenAPI spec from the running instance** (Swagger UI at `/api/...` or the raw spec JSON) as the source of truth, and note the Immich version.
- Auth: `x-api-key` header with a key generated in Immich account settings.
- Image pool: search-assets endpoint (POST, JSON body). Filters: album ID, favorites, date range. Results are paged.
- Image bytes: thumbnail / view-asset endpoints return **binary**. Read as a stream; don't deserialize.

## Division of work
- **Backend (Christopher):** API client, image pool selection, image streaming, config validation.
- **Frontend (possibly Claude):** first-run setup page, rotation + transitions, optional weather widget.

---

## Task breakdown

### 1. Immich API client (backend)
- [ ] Pull the OpenAPI spec from the running instance and note the Immich version
- [ ] Set up `HttpClient` with the `x-api-key` header
- [ ] Handle base URL quirks (trailing slash, http vs https on LAN)
- [ ] Add a lightweight "test connection" call for the setup page to reuse

### 2. Image pool selection (backend)
- [ ] Query the search-assets endpoint (POST + JSON body)
- [ ] Support optional filters: album ID, favorites, date range
- [ ] Handle paging to build the full pool of asset IDs
- [ ] Default behavior when no filter is given

### 3. Image streaming endpoint (backend)
- [ ] Fetch asset/thumbnail bytes from Immich as a stream
- [ ] Choose thumbnail vs full-size based on display needs
- [ ] Proxy through the server so the API key never reaches the client
- [ ] Set correct content-type and caching headers

### 4. Boundary validation / null safety (backend)
- [ ] Coerce a null album list to an empty list when config is read
- [ ] Give every optional setting a sane default; no null refs on missing config
- [ ] Validate and normalize config before it reaches any logic

### 5. First-run setup page (frontend)
- [x] Detect the no-config state (`GET /setup/status`); frame shows "open /setup on a phone or computer"
- [x] Fields: Immich URL + API key; Test (ping → version → `api-keys/me` permission check), then Save
- [x] Test the connection live before saving (Save re-tests server-side)
- [x] Write config out on success: `data/settings.json` (key encrypted with Data Protection, keys in `data/keys`)
- [x] Step 2: album picker (`GET/PUT /setup/albums`), empty selection = default pool
- [x] Lock down `/setup` after first run: setup PIN (generated at the first connection save and shown once, or
      `Setup__Pin`), stored only as a PBKDF2 hash (`PinHasher`; v0.3 encrypted PINs are migrated at startup),
      `--reset-pin` CLI. Locked whenever a PIN exists (not tied to decrypting the API key). Enforced in-process by
      `SetupService` per device (remote address): 5 wrong = 1/5/15/60 min, plus a global cap (50 in 15 min)
- [x] Setup only from the local network (`SetupNetworkMiddleware`, `LocalNetwork`; `Setup__AllowRemote` opts in).
      Forwarded headers trusted only from local-network proxies, one hop (Program.cs PostConfigure; works with or
      without ASPNETCORE_FORWARDEDHEADERS_ENABLED). Setup page "Security" section reports the real state and warns
      (proxy without access key, remote setup from outside). Docs say plainly that saved secrets are only as safe as /data.
- [x] Setup page "Administration" section (was "Security"): status rows with "How to…" steps per setting, version,
      and a generate-an-access-key helper (display only)
- [x] Frame embeddable (iCUE widget, iframes): `FrameEmbeddingMiddleware` drops X-Frame-Options / CSP
      frame-ancestors for `/` and `/frame/*` only (setup keeps them). frame.js and Home.razor carry `?key=` onto
      frame/next, frame/calendar and image URLs, since embedded pages often don't get the access-key cookie
- [x] New photos: albums re-checked every `Immich:RefreshMinutes` (setup step 2, 15 min–24 h, default 15) plus
      "Check now" (`IPhotoPool.RefreshNowAsync`). A refresh of the same albums keeps the cycle: shown photos stay
      shown, newly found ones come next, then the rest (`PhotoPoolService.Refreshed`)
- [x] Frame hardening: `v` includes the app build (tablets reload on a new release), nightly reload ~3 a.m.,
      `/frame/image` serves only pool/recently-served IDs, empty pools retried after a minute, calendar downloads
      time out after 60 s including the body
- [ ] Album cover thumbnails in the picker (needs the image proxy)

### 6. Image rotation + transitions (frontend)
- [x] Static frame page (no blazor.web.js), first image rendered server-side
- [x] ES5 `frame.js` polls `frame/next` (replaces the SignalR push idea; Safari 12 can't run Blazor's script)
- [x] Light CSS opacity cross-fade between two `<img>` elements
- [x] Configurable interval (setup step 3, `Display:IntervalSeconds`, default 30, clamped 5–3600)
- [x] Server decides "next": `PhotoPoolService` shuffle-bag (tests in `SSR_Frameinator.Core.Tests`)
- [x] Info overlay: date taken, location, description (each a toggle; details via `GET /api/assets/{id}`). People was tried and dropped.
- [x] Text sizes: photo info, clock time and clock date each 50–250% (inline font-size from `FrameWidgets.razor`)
- [x] Slow zoom + pan (`.kb-1`…`.kb-4` keyframes in app.css), pauses with the slideshow
- [x] Tap zones: left = previous (last 50), middle = pause, right = next; arrow keys/space on a PC
- [x] Frames reload themselves when display settings change (`v` in each `frame/next` response)
- [x] Setup step 3 "Display" with a live preview (a pool photo via `SampleAsync`, or `wwwroot/preview-sample.svg`)
- [x] Blurred background behind photos that don't fill the screen (`.frame-bg`, same URL so no extra download)
- [x] Hover buttons for mouse users (`@media (hover: hover)` so iOS sticky-hover can't strand them; hidden when idle)
- [x] Clock (tablet's own time zone/locale, filled by frame.js) and per-item corner placement (`FrameWidgets.razor`, shared with the setup preview)
- [x] Display step layout: one collapsible `SettingsPanel` per feature (switch + summary in the header; options only
      while it's on and open); preview beside the settings on wide screens, pinned to the top on phones
- [x] Calendar: iCal (ICS) links added in the Display step's Calendar panel (saved immediately; stored encrypted, `SettingsStore.SaveCalendarFeedsAsync`),
      parsed with Ical.Net (repeats, exceptions, all-day, Windows/IANA time zones) by `Core/Calendar/CalendarService`
      (in-memory, refresh every 15 min, ETag, keeps last good copy). `CalendarAgendaBuilder` lays it out for both the
      frame (`GET frame/calendar?tz=`, tablet's time zone + language) and the setup preview. Step 3 styles it:
      corner, size, days ahead, max events, and which fields (time, end, location, calendar name, colour, all-day).
      More events than "at most": `BuildPages` splits them into pages and frame.js takes turns (CalendarRotate,
      CalendarRotateSeconds; paused with the slideshow). Each event is a dark card (no backdrop-filter: too heavy
      for the iPad over the moving photo).
- [x] Defaults: clock bottom left (big bold condensed system font, small raised AM/PM), photo info bottom right,
      calendar top right
- [x] Frame uses the saved display settings even with no photo yet, so the clock and calendar work without Immich
- [ ] Test on the actual iPad Air 1

### 8. Docker
- [x] One image (v0.2.0+): `Dockerfile` at the repo root (`$BUILDPLATFORM` cross-compile for amd64 + arm64,
      non-root, `/data`). v0.1.0 shipped two images (`-api`, `-web`); those GHCR packages are now unused.
- [x] `docker-compose.yml`: one `frameinator` service, one named volume `frameinator-data`
- [x] Health checks without curl: `dotnet App.dll --healthcheck` (ServiceDefaults); `/health` mapped in all environments
- [x] GHCR workflow (`.github/workflows/docker.yml`) on `v*.*.*` tags; images stay private (VM pulls with a
      classic token that only has `read:packages`)
- [x] Optional access key for exposing via a reverse proxy (Nginx Proxy Manager planned): `Access__Key` /
      `FRAMEINATOR_ACCESS_KEY`, `AccessKeyMiddleware` in Web. `?key=` once, then an HttpOnly cookie; the key stays
      in the URL so iOS home-screen links keep working. `/health` and static CSS/JS are exempt.
- Gotcha: Web needs `<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>` or the csproj-only Docker
  restore drops `_framework/blazor.web.js` (setup page stuck on "Loading...")

### 7. Optional weather widget (frontend)
- [ ] Render only when a weather key is present
- [ ] Degrade gracefully; its absence never blocks photos
