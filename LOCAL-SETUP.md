# Wicket intake: local setup on WEBERN-ASUS

This copy runs on this PC with no Docker and no Azurite. It uses the local SQL Server and the
app's built-in in-memory blob store. The repo's own Docker-based setup (README.md,
docker-compose.yml) is unchanged and still works if Docker Desktop is running.

## Quick start

```powershell
cd C:\Dev\wicket-intake
.\run-local.ps1
```

Then open **https://localhost:47232** (http://localhost:47231 also works). Press Ctrl+C to stop.

If PowerShell blocks the script, run `powershell -ExecutionPolicy Bypass -File .\run-local.ps1`.

Options:

| Command | What it does |
|---|---|
| `.\run-local.ps1` | Build and run in Development on ports 47232 (https) and 47231 (http) |
| `.\run-local.ps1 -ResetDb` | Drop `WicketIntake_Dev` first. The app recreates and reseeds it on startup |
| `.\run-local.ps1 -HttpsPort 47300 -HttpPort 47301` | Use other ports |

## What it uses

| Piece | Local setting |
|---|---|
| .NET | Projects target net8.0. The .NET 8 SDK is **not** installed on this PC. The installed SDK 10.0.401 builds the app and it runs on the installed .NET 8.0.31 runtime. Installing the .NET 8 SDK is optional. |
| SQL Server | `localhost`: default instance `MSSQLSERVER` on WEBERN-ASUS (Developer Edition 16.x) |
| Database | `WicketIntake_Dev` (new, only used by this app) |
| Auth | Windows integrated auth as the signed-in Windows user. No SQL login or password |
| Connection string | `Server=localhost;Database=WicketIntake_Dev;Trusted_Connection=True;TrustServerCertificate=True` |
| Blob storage | Built-in `MemoryBlobStore`. Uploaded documents live in memory and are lost when the app stops. Download links point to `https://blobs.invalid/...` and do not open |
| AI reviewer | Built-in fake reviewer (`Ai:Provider=fake`) |
| MFA | `Demo:ShowMfaCode=true`, so the current staff code is shown on the MFA page |
| HTTPS | Existing trusted ASP.NET Core dev certificate (`dotnet dev-certs https --check --trust`) |

### How the settings are applied

`run-local.ps1` sets these environment variables for its own process only, so nothing is stored
in git and no tracked file is edited:

- `ASPNETCORE_ENVIRONMENT=Development`
- `ConnectionStrings__Regional=<connection string above>`
- `Blob__ConnectionString=" "` (a single space). The app treats a blank value as "use the
  in-memory store". It has to be a space and not empty, because PowerShell deletes empty
  environment variables.
- `Ai__Provider=fake`, `Demo__ShowMfaCode=true`

Environment variables override the committed `src/Intake.Web/appsettings.Development.json`.
That file still holds the Docker values (SQL on 127.0.0.1,14333 with the dev-only `sa`
password, and the public Azurite key). It is part of the upstream repo and was left as is.

The schema is created by `EnsureCreated` on startup, and demo data is seeded when the
`northline` firm doesn't exist yet. There are no EF migrations.

## Demo logins

Every account uses the password **`Northline-demo-1`** (seed data, demo only).

| Who | Email | Sign in at | Notes |
|---|---|---|---|
| Rita: professional, Northline (AI review on) | rita@northline.example | /t/northline/login | Staff: asks for MFA code (shown on screen) |
| Sam: firm admin, Northline | sam@northline.example | /t/northline/login | Staff: MFA code shown on screen |
| Mei: applicant, Northline | mei@northline.example | /t/northline/login | Visitor case (Draft) and study case (ChangesRequested) |
| Leo: professional, Harbour (AI review off) | leo@harbour.example | /t/harbour/login | Staff: MFA code shown on screen |
| Ada: platform admin | ada@webern.example | /admin/login | MFA code shown on screen |

The seeded TOTP secret is `JBSWY3DPEHPK3PXP` if you'd rather use an authenticator app.

Seeded case pages (staff): `/t/northline/cases/88888888-8888-8888-8888-888888888888` (visitor) and
`/t/northline/cases/99999999-9999-9999-9999-999999999999` (study).

## Reset the database

Either:

```powershell
.\run-local.ps1 -ResetDb
```

or drop it by hand and start the app again:

```powershell
sqlcmd -S localhost -E -C -Q "ALTER DATABASE [WicketIntake_Dev] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [WicketIntake_Dev];"
.\run-local.ps1
```

(`sqlcmd` is at `C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE`
if it isn't on PATH.) Only `WicketIntake_Dev` is touched; the script refuses any other database name.

## Persistent uploads (optional)

To keep uploaded files, run Azurite and let the committed Azurite connection string apply. Azurite
is not installed on this PC; `npx azurite` would download it from npm on first use. After that,
remove the `Blob__ConnectionString` line from `run-local.ps1`. Docker Desktop
(`docker compose up -d`) is the other option, as in README.md.

## What to try (current version)

Sign in as Rita and open Mei's study case at `/t/northline/cases/99999999-9999-9999-9999-999999999999`:

- **Assistant briefing**: three short paragraphs about the client (who they are, the main concern,
  and what is still missing). Click **Run review** (the fake reviewer; Northline has review on) and the
  second paragraph names the expired passport (1 January 2020).
- **Open file** shows the case dashboard: a case-health ring plus 10 cards (Applicant, Passport and
  identity, Travel, Family, Education and work, Finances, Documents, Forms required, Review flags,
  Representative). Clicking a card opens its dialog. After a review, the Passport card shows **Risk** and
  its dialog includes "Passport expiry is in the past" next to 2020-01-01.
- **Forms required** card: IMM 1294, IMM 5645 and IMM 5476. **Generate field plans** downloads
  `field-plans.zip` (field-plan JSON + data-sheet PDF per form, plus a READ-ME). These are generated by
  the app; no official IRCC PDFs are downloaded or needed. The zip contains applicant answers (demo data
  here). Keep it on this PC.

No new settings were needed for this version. Schema changes need `.\run-local.ps1 -ResetDb`
(the app uses EnsureCreated, which never alters an existing database).

## Where this code came from

Imported from `https://origin.cursor.com/ozcan-dev/wicket-intake.git`, branch `main`, through the
Cursor Origin API (git clone had no credentials). Every file was checked against the upstream blob SHAs.

| Local commit | Upstream commit |
|---|---|
| Import @ b280a0c... | `b280a0c0b54d0eb77098ae79bf3de7ad2409fcba` (first import) |
| Import @ 6b75cf2... | `6b75cf2512d2c84730e3341b6f59d5d4525c0b0e` |
| Import @ ba3112a... | `ba3112a134a83c769d12349bfb37c12cc136ecc3` (current; tree `ec58c6ef...`) |

The local commit ids differ from upstream, and the local history also has the commit that adds
`run-local.ps1` and `LOCAL-SETUP.md`. To switch to the real remote later:

```powershell
git remote add origin https://origin.cursor.com/ozcan-dev/wicket-intake.git
git fetch origin
git checkout -b upstream-main origin/main
git checkout main -- run-local.ps1 LOCAL-SETUP.md
git commit -m "Add local run script and setup notes"
git branch -f main upstream-main; git checkout main; git branch -D upstream-main
```
