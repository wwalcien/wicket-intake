# Wicket intake: local setup on WEBERN-ASUS

This copy runs on this PC against the local SQL Server. Uploaded documents go to Azure Blob
Storage emulated by **Azurite** in Docker Desktop (container `wicket-azurite`, see
[Document storage: Azurite](#document-storage-azurite)). The repo's own Docker-based setup
(README.md, docker-compose.yml) is unchanged; see the port note below before using it.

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
| `.\run-local.ps1 -MemoryBlobs` | Use the app's in-memory blob store instead of Azurite (no Docker needed; uploads are lost when the app stops) |

Docker Desktop has to be running for the default (Azurite) mode. If `wicket-azurite` is stopped,
the script runs `docker start wicket-azurite` and waits up to 15 seconds for it.

## What it uses

| Piece | Local setting |
|---|---|
| .NET | Projects target net8.0. The .NET 8 SDK is **not** installed on this PC. The installed SDK 10.0.401 builds the app and it runs on the installed .NET 8.0.31 runtime. Installing the .NET 8 SDK is optional. |
| SQL Server | `localhost`: default instance `MSSQLSERVER` on WEBERN-ASUS (Developer Edition 16.x) |
| Database | `WicketIntake_Dev` (new, only used by this app) |
| Auth | Windows integrated auth as the signed-in Windows user. No SQL login or password |
| Connection string | `Server=localhost;Database=WicketIntake_Dev;Trusted_Connection=True;TrustServerCertificate=True` |
| Blob storage | Azurite in Docker: container `wicket-azurite`, blob endpoint `http://127.0.0.1:10010/devstoreaccount1`, blob container `intake`, data in Docker volume `wicket-azurite-data`. Documents survive app and PC restarts. Staff "open document" links are 5-minute SAS URLs on 127.0.0.1:10010 |
| AI reviewer | Built-in fake reviewer (`Ai:Provider=fake`) |
| MFA | `Demo:ShowMfaCode=true`, so the current staff code is shown on the MFA page |
| HTTPS | Existing trusted ASP.NET Core dev certificate (`dotnet dev-certs https --check --trust`) |

### How the settings are applied

`run-local.ps1` sets these environment variables for its own process only, so nothing is stored
in git and no tracked file is edited:

- `ASPNETCORE_ENVIRONMENT=Development`
- `ConnectionStrings__Regional=<connection string above>`
- `Blob__ConnectionString=DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=<well-known Azurite key>;BlobEndpoint=http://127.0.0.1:10010/devstoreaccount1;`
  and `Blob__Container=intake`. The key is Azurite's public development key and only works
  against the emulator. `UseDevelopmentStorage=true` is not used because it always means port
  10000, which is taken on this PC (see below).
- With `-MemoryBlobs`: `Blob__ConnectionString=" "` (a single space). The app treats a blank
  value as "use the in-memory store". It has to be a space and not empty, because PowerShell
  deletes empty environment variables.
- `Blob__AccountUrl=" "` in both modes. Upstream added `Blob:AccountUrl` (an Azure account URL used
  with `DefaultAzureCredential` when the connection string is blank). Keeping it blank means the
  local app only ever uses Azurite or memory.
- `Ai__Provider=fake`, `Demo__ShowMfaCode=true`

Environment variables override the committed `src/Intake.Web/appsettings.Development.json`.
That file still holds the Docker values (SQL on 127.0.0.1,14333 with the dev-only `sa`
password, and `Blob:ConnectionString=UseDevelopmentStorage=true`, which means Azurite on port
10000). It is part of the upstream repo and was left as is. **Always start the app with
`run-local.ps1`**: a plain `dotnet run` in Development would use port 10000, which is the FNE
project's Azurite, and the app would create an `intake` container there at startup.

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

## Document storage: Azurite

The app picks its blob store from `Blob:ConnectionString` (then `Blob:AccountUrl`): both blank
means the in-memory store, otherwise a real Azure Blob client (`AzureBlobStore`,
Azure.Storage.Blobs). Pointed at Azurite, uploads go to the `intake` container, which the app
creates at startup (`CreateIfNotExists`). If Azurite is down, startup fails; `run-local.ps1`
starts the container first. Staff open a document through the case page, which redirects to a
5-minute read-only SAS link. Applicants can upload but not open documents.

**Replace and versions (since 2baefb1).** Every upload or replace writes a new blob named
`<tenantId>/<caseId>/<versionId>` (GUIDs without dashes; files uploaded before 2baefb1 keep their
`<documentId>` name). Earlier blobs are kept, never overwritten. The `DocumentVersions` table
lists each version, with `IsCurrent` on the latest. The applicant sees only the current file.
Staff see every version in the **Documents** card, can replace a file there, and can **Accept**
(lock) a document so the applicant can't replace it unless the firm reopens it or asks for a
change. Blobs are only deleted when a whole case is erased.

The container (created once, already done on this PC):

```powershell
docker run -d --name wicket-azurite --restart unless-stopped `
  -p 127.0.0.1:10010:10000 -p 127.0.0.1:10011:10001 -p 127.0.0.1:10012:10002 `
  -v wicket-azurite-data:/data `
  mcr.microsoft.com/azure-storage/azurite `
  azurite --blobHost 0.0.0.0 --queueHost 0.0.0.0 --tableHost 0.0.0.0 --location /data --skipApiVersionCheck
```

`--skipApiVersionCheck` lets newer clients talk to it. Without it, the installed Azure CLI (and
possibly newer Storage Explorer builds) gets "The API version ... is not supported by Azurite".
The app itself doesn't need it.

| Host port (127.0.0.1 only) | Azurite service |
|---|---|
| 10010 | Blob (the one the app uses) |
| 10011 | Queue (unused) |
| 10012 | Table (unused) |

**Why 10010 and not 10000:** the FNE project's Azurite container (`fne-azurite`, from
`C:\Dev\FNE\docker-compose.yml`) already publishes 10000-10002 on this PC. The two emulators are
separate, with separate data volumes. For the same reason, the repo's own `docker compose up`
(its `azurite` service also wants port 10000) fails while `fne-azurite` is running. If
`fne-azurite` is ever removed and you want the standard ports, recreate `wicket-azurite` with
`-p 127.0.0.1:10000:10000 ...` (the volume keeps the data) and run `.\run-local.ps1 -BlobPort 10000`.

Everyday commands:

| Command | What it does |
|---|---|
| `docker ps --filter name=wicket-azurite` | Is it running? |
| `docker stop wicket-azurite` | Stop it (stays stopped until started again, even after a reboot) |
| `docker start wicket-azurite` | Start it again (`run-local.ps1` also does this) |
| `docker logs wicket-azurite` | Startup log |
| `docker exec wicket-azurite ls -R /data` | Raw Azurite data files (blob content lives under `/data/__blobstorage__`) |

`--restart unless-stopped` means it comes back by itself when Docker Desktop starts, unless you
stopped it by hand. Documents are kept in the Docker volume `wicket-azurite-data`.
`docker rm -f wicket-azurite` removes the container but keeps the volume. Only
`docker volume rm wicket-azurite-data` deletes the stored documents.

Note: resetting the database (`-ResetDb`) does not empty Azurite. Old blobs stay in the `intake`
container, but nothing points at them anymore.

### Viewing the blobs

**Azure Storage Explorer** (free, https://azure.microsoft.com/products/storage/storage-explorer):

1. Open **Connect** (the plug icon), choose **Local storage emulator**.
2. Set **Blobs port** to `10010`, **Queues port** to `10011`, **Tables port** to `10012`; give it a
   name such as `wicket-azurite`, and connect.
3. Open **Emulator & Attached > Storage Accounts > wicket-azurite > Blob Containers > intake**.

Or choose **Storage account or service > Connection string** and paste:

```
DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint=http://127.0.0.1:10010/devstoreaccount1;
```

Storage Explorer's built-in "Emulator (default ports)" entry points at 10000, which is the FNE
emulator, not this one.

**From the command line**, with the Azure CLI if it's installed (`az --version`):

```powershell
$c = 'DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint=http://127.0.0.1:10010/devstoreaccount1;'
az storage blob list --connection-string $c --container-name intake --output table
```

To map a blob back to a document, `DocumentVersions` holds every version (`Documents` holds only
the current one per slot):

```powershell
sqlcmd -S localhost -E -C -d WicketIntake_Dev -Q "SELECT CaseId, RequirementKey, DisplayName, IsCurrent, UploadedByName, UploadedAt, BlobName FROM DocumentVersions ORDER BY CaseId, RequirementKey, UploadedAt"
```

## What to try (current version)

Sign in as Rita and open Mei's study case at `/t/northline/cases/99999999-9999-9999-9999-999999999999`:

- **Assistant briefing**: three short paragraphs about the client (who they are, the main concern,
  and what is still missing). Click **Run review** (the fake reviewer; Northline has review on) and the
  second paragraph names the expired passport (1 January 2020).
- **Open file** shows the case dashboard: a case-health ring plus 10 cards (Applicant, Passport and
  identity, Travel, Family, Education and work, Finances, Documents, Forms required, Review flags,
  Representative). Clicking a card opens its dialog. After a review, the Passport card shows **Risk** and
  its dialog includes "Passport expiry is in the past" next to 2020-01-01.
- **Forms required** card: IMM 1294, IMM 5645 and IMM 5476. **Generate filled forms** downloads
  `form-pack.zip`. IMM5476.pdf is the official November 2025 form with the file's answers written in.
  Open it in Acrobat Reader, review, validate, and sign. The app does not submit it. IMM 1294 and
  IMM 5645 in the same zip are still a field plan and a data sheet. Filling needs Python and pikepdf
  (`python -m pip install -r tools/requirements-fill.txt`). The zip contains applicant answers (demo data
  here). Keep it on this PC.
- **Documents** card: each checklist document with its versions (current first, uploader, time,
  size), **Replace**, and **Accept this document** / **Reopen**. As Mei, a document slot shows only
  the current file and a **Replace** button (hidden once the firm accepts it).

No new settings were needed for 2baefb1. Its schema change (`Documents.Locked` and the
`DocumentVersions` table) is applied in place at startup (`PatchDocumentsAsync`), and existing
documents get a version row, so no `-ResetDb` was needed. Other schema changes may still need
`.\run-local.ps1 -ResetDb`: the app uses EnsureCreated, which never alters an existing database
by itself.

## Where this code came from

Imported from `https://origin.cursor.com/ozcan-dev/wicket-intake.git`, branch `main`, through the
Cursor Origin API (git clone had no credentials). Every file was checked against the upstream blob SHAs.

| Local commit | Upstream commit |
|---|---|
| Import @ b280a0c... | `b280a0c0b54d0eb77098ae79bf3de7ad2409fcba` (first import) |
| Import @ 6b75cf2... | `6b75cf2512d2c84730e3341b6f59d5d4525c0b0e` |
| Import @ ba3112a... | `ba3112a134a83c769d12349bfb37c12cc136ecc3` |
| Import @ f22c830... | `f22c830bd7d491a3a69387d75d97f47ef69c8e66` |
| Import @ 7086dae... | `7086dae885426a56e5cef6a9cbf907afcba2ce10` |
| Import @ 71ddce9... | `71ddce9ae4d51e0ba7443333fdcdbbe2e98248c2` |
| Import @ 2baefb1... | `2baefb1bf698fff8be9acbeb13a13e64bbbe0442` |
| Import @ fdfdac9... | `fdfdac958ba93a985b1f493b854b6c9577e5b3a8` |
| Import @ f3e264d... | `f3e264d59eaa15edccc55e873bbc2bf21085dfdb` |
| Import @ b96eb82... | `b96eb82c61b1fd6d3db43828f69faeeebf03c193` (current; tree `e8ebb7ce...`) |


The local commit ids differ from upstream, and the local history also has the commits that add and
update `run-local.ps1` and `LOCAL-SETUP.md`. To switch to the real remote later:

```powershell
git remote add origin https://origin.cursor.com/ozcan-dev/wicket-intake.git
git fetch origin
git checkout -b upstream-main origin/main
git checkout main -- run-local.ps1 LOCAL-SETUP.md
git commit -m "Add local run script and setup notes"
git branch -f main upstream-main; git checkout main; git branch -D upstream-main
```

| d1d9c4edb295efc880383ffcb8dedecc58a2a00a | e1509afde452bc955d2672f596930f9261867b09 | slices 1-6 multi-app invite, compatibility, chips, Best PR pathway, indicative CRS; CaseMode/ApplicationsJson |
| b96eb82c61b1fd6d3db43828f69faeeebf03c193 | 40218bb3fbe388ebdb6b90fd6cb7bfb5af3220ff | structured personal-history timeline replacing Education/work free-text |


Imported tip 02aaae837d434651fed91e0b3870f11c7cb9a939 (documents-first + passport/CV draft-fill Accept review).

