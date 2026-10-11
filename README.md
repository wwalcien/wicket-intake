# Hexagon Forms

Intake for immigration firms. An applicant answers one interview. The firm reviews the file. Suggestions stay with the professional.

The catalogue is provisional. The prompts paraphrase public IRCC pages. A licensed RCIC or lawyer must verify them before production. See [docs/DESIGN.md](docs/DESIGN.md) and [docs/DESIGN-multi-application.md](docs/DESIGN-multi-application.md).

An invite can tick more than one application. Shared questions are asked once. Best PR pathway is a separate invite. The representative sees an indicative CRS estimate on the case desk. The applicant does not. Personal history is a timeline of work, study, and other activities. The lookback is the strictest selected application, and skilled years for the CRS estimate are read from those entries.

The applicant starts with documents. A passport or a CV can be read into the answers when they choose that on the upload. A photo or a scanned PDF is read the same way when `Vision:ApiKey` or `XAI_API_KEY` is set. Leave the key empty in appsettings and set it with user secrets or the environment. A confirmed answer stays until they choose to replace it. The representative can see which answers came from a document.

## Run locally

You need the .NET 8 SDK, Docker, and nothing else. The demo uses no cloud keys.

```bash
docker compose up -d
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_ROOT="$HOME/.dotnet"
dotnet run --project src/Intake.Web/Intake.Web.csproj --urls http://127.0.0.1:47231
```

Open http://127.0.0.1:47231.

SQL Server listens on port 14333. Azurite listens on port 10000. The app creates the `intake` database on startup. Schema creation is `EnsureCreated`, not a migration.

The password in `appsettings.Development.json` and in `docker-compose.yml` is a local demo password. Do not reuse it. Production reads `ConnectionStrings__Regional` from the environment or from Key Vault.

## Blob storage

Files go to Azure Blob Storage when it is configured, and to an in-memory store when it is not. The container is created on startup if it is missing. Each upload is a new blob name, so a replace leaves the earlier bytes in place.

| Key | Environment variable | What it does |
| --- | --- | --- |
| `Blob:ConnectionString` | `Blob__ConnectionString` | Account connection string. This wins when it is set. |
| `Blob:AccountUrl` | `Blob__AccountUrl` | Blob service URL, such as `https://<account>.blob.core.windows.net`. Used with `DefaultAzureCredential` when the connection string is empty. Set `AZURE_CLIENT_ID` for a user-assigned identity. |
| `Blob:Container` | `Blob__Container` | Container name. Defaults to `intake`. |

Azurite on the default host:

```bash
Blob__ConnectionString=UseDevelopmentStorage=true
Blob__Container=intake
```

`UseDevelopmentStorage=true` is the emulator shortcut. It uses account `devstoreaccount1` and `http://127.0.0.1:10000/devstoreaccount1`. `docker compose up -d` already publishes Azurite on port 10000, and `appsettings.Development.json` sets that connection string. A connection string with an explicit `BlobEndpoint` also works if Azurite is not on the default host. Leave both `Blob:ConnectionString` and `Blob:AccountUrl` empty to keep files in memory for a test.

## Demo accounts

Password for every account is `Northline-demo-1`. Staff also enter the six digit code shown on the authenticator screen. That hint exists only when `Demo:ShowMfaCode` is true. Applicants enter a code emailed to them. In Development that code is also shown on the sign-in page.

| Who | Email | Firm |
| --- | --- | --- |
| Rita Chen, professional | rita@northline.example | Northline, review on |
| Mei Nguyen, applicant | mei@northline.example | Northline |
| Sam Okonkwo, firm admin | sam@northline.example | Northline |
| Leo Marsh, professional | leo@harbour.example | Harbour, review off |
| Ada Pell, platform admin | ada@webern.example | Platform desk at /admin/login |

Northline has intake, forms, and CRM. Harbour has intake only, so the other products stay off. Staff open `/t/northline/desk`. Ada manages firms and product switches from `/admin`.

Mei has a visitor file in draft, a study file with a change request, a visitor-plus-study file, and a Best PR pathway file. The study passport expiry is in the past so the fake reviewer can cite it. None of these people are real applicants. The pathway file's answers are a sample single-applicant profile so the case desk can show an indicative CRS.

In Development, the documents step can upload `samples/sample-passport.pdf` and `samples/sample-resume.pdf`. With Read this into my answers left on, that fills empty identity fields and the personal-history timeline. A confirmed answer stays until Replace is ticked. A scanned passport or CV uses the vision key:

```bash
dotnet user-secrets set "Vision:ApiKey" "<key>" --project src/Intake.Web
```

## Tests

```bash
docker compose up -d sql
dotnet test Intake.sln
```

The tenancy tests create a database on `127.0.0.1,14333` and drop it. Override the password with `INTAKE_SA_PASSWORD` if you change the compose file.

## What is intentionally absent

No billing. `SubscriptionStatus` is the seam. Generate writes the November 2025 IMM 5476 from the answers when Python and pikepdf are installed (`tools/requirements-fill.txt`). The other forms in the pack are still a field plan and a data sheet. The app does not submit the form. An invite is emailed from hello@hexagonfusion.com.au. A new client chooses a password and confirms a code from that inbox. Someone who already has an account is asked to log in, and a code is emailed at sign-in. Staff still use an authenticator. No Azure deploy from this repo. The template is `infra/main.bicep`.
