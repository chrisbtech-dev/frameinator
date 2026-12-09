# Dev Immich

A throwaway Immich with fake photos, for developing and benchmarking the frame without touching a real library.
It runs in a Proxmox LXC.

There are two ways to build it. The quick one is the [community-scripts Immich LXC](https://community-scripts.github.io/ProxmoxVE/scripts?id=immich),
which installs Immich natively (no Docker) and always installs the latest version. It's been tested with
v3.3.4. Give it at least 64 GB of disk (`pct resize <id> rootfs 64G` on the host if
it was made smaller), then skip to the web UI part of step 2. The rest of steps 1 and 2 is the Docker way, for when
you want to pin an exact version.

## 1. The LXC (on the Proxmox host)

Find the current Debian 12 template name and download it:

```bash
pveam update
pveam available --section system | grep debian-12
pveam download local debian-12-standard_<version>_amd64.tar.zst
```

Create the container. Pick a free ID (210 here) and the storage you use for container disks (`local-lvm` here).
`nesting=1,keyctl=1` is what lets Docker run inside an unprivileged LXC.

```bash
pct create 210 local:vztmpl/debian-12-standard_<version>_amd64.tar.zst \
  --hostname immich-dev --cores 4 --memory 4096 --swap 1024 \
  --rootfs local-lvm:64 --net0 name=eth0,bridge=vmbr0,ip=dhcp \
  --unprivileged 1 --features nesting=1,keyctl=1 --onboot 1 --start 1
pct enter 210
```

64 GB covers 5000 fake photos (about 24 GB of originals) plus thumbnails and the database. If the container disk is on
ZFS, Docker needs ZFS 2.2 or newer (Proxmox 8.1+) for overlay2.

## 2. Docker + Immich (inside the LXC)

```bash
apt update && apt install -y curl
curl -fsSL https://get.docker.com | sh
mkdir -p /opt/immich-dev && cd /opt/immich-dev
curl -fsSLo docker-compose.yml https://github.com/immich-app/immich/releases/download/v3.3.1/docker-compose.yml
curl -fsSLo .env https://github.com/immich-app/immich/releases/download/v3.3.1/example.env
sed -i 's/^IMMICH_VERSION=.*/IMMICH_VERSION=v3.3.1/' .env
nano .env    # set DB_PASSWORD to something of your own
docker compose up -d immich-server
```

Starting just `immich-server` brings up the database and redis with it and leaves machine learning off. The frame
doesn't use smart search or faces, and ML would skew the benchmark numbers.

Then in the web UI at `http://<lxc-ip>:2283`:
1. Create the admin account.
2. Administration → Settings → Machine Learning: turn off smart search, facial recognition, duplicate detection and
   OCR. The frame doesn't use them, and they'd eat CPU during benchmarks. Leave reverse geocoding on, that's where
   the place names on the overlay come from.
3. Account Settings → API Keys, make two:
   - **seed**: `asset.upload`, `album.read`, `album.create`, `albumAsset.create`
   - **frame**: `album.read`, `asset.read`, `asset.view`

## 3. Fake photos (on your PC)

```powershell
$env:IMMICH_DEV_KEY = "<the seed key>"
dotnet run scripts/dev-immich/seed.cs -- --url http://<lxc-ip>:2283 --count 5000
```

It makes gradient JPEGs (4000x3000, every 4th one portrait, about 5 MB each) with EXIF in them: dates over the last four years in nine
cities and time zones, every 10th one at 23:30 local (the next day in UTC), every 12th with no EXIF date, every 5th
with no GPS, and about a third with a description. Then it puts them in nested albums: **Bench-100**, **Bench-1000**
and **Bench-5000**.

The photos are generated from their number, so a re-run makes the same files and Immich treats them as duplicates.
`--out <folder>` writes the JPEGs to disk instead of uploading, and `--width` changes the size.

### Real photos

Gradients don't tell you whether the overlay cards are readable on a bright sky, so there are two more albums:

```powershell
# Royalty-free JPEGs (Unsplash, Pexels...) with the same kind of fake dates, places and descriptions -> Bench-Real
dotnet run scripts/dev-immich/seed.cs -- --url http://<lxc-ip>:2283 --from C:\photos\real

# Files with odd metadata (sideways phone shots, unusual cameras) uploaded byte for byte -> Bench-Odd
dotnet run scripts/dev-immich/seed.cs -- --url http://<lxc-ip>:2283 --from C:\photos\odd --keep-exif
```

`--from` takes the folder's JPEGs in name order and re-encodes them with new EXIF (keeping the orientation), so the
originals aren't touched. `--keep-exif` takes any image Immich accepts and doesn't open it. `--album <name>` picks a
different album. Check the license of anything you put in an album you might show other people.

Thumbnails and the place names come from Immich's background jobs after upload. Check Administration → Jobs is idle
before benchmarking.

## 4. Point Frameinator at it

This is the Immich to build and test against, so the normal dev run (Rider, or the AppHost) should point here:
open its setup page, connect to `http://<lxc-ip>:2283` with the **frame** key, and pick the Bench albums. The real
server is left to the deployed frame.

To keep a second dev connection around instead (say, to compare against the real server), run it with its own
data folder:

```powershell
dotnet run --project SSR_Frameinator.Web -- --DataPath ./data/dev-immich
```

Anything under a `data/` folder is gitignored. Don't put either key in a file the repo tracks.

## Start over

```bash
cd /opt/immich-dev && docker compose down -v && rm -rf library postgres && docker compose up -d immich-server
```

That wipes the account and photos too, so it's back to step 2's web UI part.
