# AnimalTracker

Blazor Web App (server-side interactivity) for tracking animal sightings.

## Prereqs
- .NET SDK 10
- Node.js (for Tailwind build)

## Run (dev)
In one terminal:

```powershell
cd C:\src\AnimalTracker
npm run watch:css
```

In another terminal:

```powershell
cd C:\src\AnimalTracker
dotnet run --project .\src\AnimalTracker\AnimalTracker.csproj
```

## Deploy (UnRaid + OPNsense HAProxy)

### Deploy on UnRaid (build the image there)
1. Copy or clone this repo onto UnRaid (for example under `/mnt/user/appdata/animaltracker-src`).
2. In the repo root, create your environment file:

```bash
cp .env.example .env
```

3. Edit `.env` and set:
- `APP_PORT` (default `8085`)
- `ANIMALTRACKER_IMAGE` (name of the built image, default `animaltracker:latest`)
- `DATA_ROOT` (default `./data`, or absolute `/mnt/user/appdata/animaltracker`)
- optional logging levels:
  - `LOG_LEVEL_DEFAULT`
  - `LOG_LEVEL_ASPNETCORE`
  - `LOG_LEVEL_EF_SQL` (set `Information` temporarily to see SQL)
  - `LOG_LEVEL_EF_MIGRATIONS`
- optional first-run admin bootstrap:
  - `ANIMALTRACKER_ADMIN_EMAIL`
  - `ANIMALTRACKER_ADMIN_PASSWORD`
- optional SMTP email delivery:
  - `EMAIL_SMTP_HOST`
  - `EMAIL_SMTP_PORT`
  - `EMAIL_SMTP_USERNAME`
  - `EMAIL_SMTP_PASSWORD`
  - `EMAIL_FROM_EMAIL`
  - `EMAIL_FROM_NAME`
  - `EMAIL_ENABLE_SSL`

4. Start or update the container from repo root:

```bash
bash ./unraid-update.sh
```

The update script:
- fast-forwards your repo on UnRaid
- builds the image from that code
- keeps the image it replaces as `animaltracker:previous`
- recreates only the `animaltracker` container to minimize downtime

#### Container made on Unraid's Docker page
The script stops if the container was made there, because Docker Compose cannot replace it. Instead:

1. Stop the container and copy its data folders somewhere safe: the app updates its database when it starts. The container's **Edit**
   page shows where they are.
2. In the repo root, keep the image that works now. Do this once per update, not again when a step has to be repeated:

   ```bash
   docker tag animaltracker:latest animaltracker:previous
   ```
3. Build the new one:

   ```bash
   git pull --ff-only && docker build --pull -t animaltracker:latest .
   ```

   If this fails, nothing has changed: start the container again.
4. On Unraid's Docker page, open the container's **Edit** page and press **Apply**. The button stays grey until a field changes: type a
   character in any text field and delete it again.

To go back:

1. Stop the container.
2. Move the current data folders away and put the copies in their place. Do not copy over them: files left by the newer version can
   bring its database changes back.
3. Run `docker tag animaltracker:previous animaltracker:latest` and repeat step 4.

Go back before trying another update, so that `animaltracker:previous` stays the image that worked.

Persisted paths (from `docker-compose.yml`):
- `${DATA_ROOT}/Data` → `/app/Data` (SQLite DB)
- `${DATA_ROOT}/App_Data` → `/app/App_Data` (photos, backgrounds, data protection keys)

### Email delivery
- If `EMAIL_SMTP_HOST` and `EMAIL_FROM_EMAIL` are set, account confirmation and password reset emails are sent via SMTP.
- Typical authenticated SMTP setup uses port `587` with `EMAIL_ENABLE_SSL=true`.
- If SMTP is not configured, the page shows the link that confirms a new account. A password reset link is written to the app's log instead
  (`docker logs animaltracker`), because whoever asks for it need not be the account's owner.

### Admin account
- If `ANIMALTRACKER_ADMIN_EMAIL` and `ANIMALTRACKER_ADMIN_PASSWORD` are set in `.env`, the admin user is created/ensured on startup.
- If left blank, register the first account in the UI; it becomes admin automatically.
- Admin dashboard route: `/admin`.

### Reverse proxy
Create `animaltracker.yeradonkey.com` in HAProxy and forward to the host port from `.env` (`APP_PORT`, default `8085`).
Ensure HAProxy forwards:
- whether the caller used https, as `Forwarded: proto=https` (`option forwarded`) or as `X-Forwarded-Proto: https`.
  With the second one, remove any `Forwarded` header that the caller sent, because that one counts first
- `X-Forwarded-For`

Set `PROXY_ADDRESS` in `.env` to the address that the proxy's requests come from. Without it the app doesn't believe these headers, and the
links that it makes begin with `http`. A container made on Unraid's Docker page doesn't read `.env`: add the variable
`AnimalTracker__ProxyAddress` there instead.


