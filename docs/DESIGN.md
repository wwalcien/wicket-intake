# Wicket

Wicket is the intake window Web sells to immigration firms. An applicant answers one interview. The firm sees the file, the missing pieces, and suggestions a professional can accept or ignore. The applicant never sees those suggestions as advice.

The product starts with Canada. Australia is another catalogue in the same shape, not a second application.

The prompts in `catalogue/ca-mvp.release.json` paraphrase public IRCC instruction pages. They are not the official forms. A licensed RCIC or lawyer must verify every prompt, rule, and document slot before anyone relies on the catalogue.

## Data shapes

A published catalogue is one JSON document. Its identity is the SHA-256 of the raw UTF-8 file. A case stores that hash and never floats to a newer release on its own.

```
ReleaseBody
  jurisdiction          "CA" now, "AU" later
  label
  provisional           true until a licensee signs the wording
  disclaimer
  questions[]           QuestionDef, keyed once
  forms[]               FormDef

QuestionDef
  key                   dotted lowercase, underscores allowed
  kind                  text | longText | date | choice | yesNo | number | email
  prompt
  options

QuestionPlacement
  key
  section, sectionOrder, order
  visibleWhen, requiredWhen
  legalLabel, csvColumn, pdfField

DocumentPlacement
  key, section, order
  visibleWhen, requiredWhen
  prompt

FormDef
  code                  IMM5257, IMM1294, later a Home Affairs form id
  program               visitor, study, later a program code
  title
  questions, documents
```

`Expr` is a closed set. `Always`, `Equal`, `AnyOf`, `All`, `Any`, `Not`. A new operator is a new record. The compiler then asks every match site to handle it.

Compose walks every form in one program. A key is asked once. It is visible if any placement is visible. It is required if any visible placement requires it. Project writes the same stored answer onto each form whose own rule still passes. Hidden answers stay in the database and stay out of the interview and the export.

```
Interview
  program, provisional, disclaimer
  questions[]           AskedQuestion
  documents[]           AskedDocument

FormExport
  form, program, title, provisional
  fields[]              key, value, legalLabel, csvColumn, pdfField
```

`pdfField` is the later PDF-fill mapping. This phase exports JSON and CSV only.

Answers are one current row per case and key. There is no event fold. Erase deletes the row. A history of every keystroke would have to be scrubbed too.

```
Tenant
  id, slug, name
  primaryColor, accentColor, logoPath
  contactEmail, contactPhone
  dataRegion            CanadaCentral | AustraliaEast
  aiReviewEnabled
  subscriptionStatus    Trial | Active | Suspended
  retentionMonths, policyVersion

Membership            tenant, user, role
Case                  tenant, program, releaseHash, phase, applicant, erasedAt
Answer                tenant, case, key, value
Document              tenant, case, requirementKey, blobName, displayName
ChangeRequest         tenant, case, targetKey, note, status, response
Message               tenant, case, author, body
AiRun                 tenant, case, promptVersion, model, inputsHash, outputJson
AccessEvent           tenant, case, actor, action
Consent               tenant, user, purpose, policyVersion
Invite                tenant, email, token, program, expiresAt
Release               hash, json
Watch                 jurisdiction, url, lastHash
Notice                url, previousHash, newHash, status, reviewedBy
```

Invites are not tenant-filtered. The person opens the link before they have a membership. Accept always takes the firm id from that link.

Case phase is a small machine. `Draft`, `Submitted`, `ChangesRequested`, `Accepted`, `Withdrawn`.

| Command | Who | From | To |
| --- | --- | --- | --- |
| save | applicant | Draft or ChangesRequested | same phase |
| submit | applicant | Draft or ChangesRequested | Submitted |
| submit again | applicant | Submitted | stays Submitted |
| request-changes | professional or firm admin | Submitted | ChangesRequested |
| accept | professional or firm admin | Submitted | Accepted |
| withdraw | applicant, professional, or firm admin | an open phase | Withdrawn |

A platform admin cannot drive case commands. Accept is not a filing decision. It only marks the intake.

Roles are `PlatformAdmin`, `FirmAdmin`, `Professional`, `Assistant`, `Applicant`.

## Architecture

Three projects.

`Intake.Rules` has no framework and no database. Catalogue parse, compose, project, export, the phase machine, the review contract, and the change-monitor diff live here. Tests call these functions directly.

`Intake.Data` is EF Core on SQL Server, ASP.NET Identity, and the blob store. `CaseDesk` is the only writer of applicant rows.

`Intake.Web` is Razor Pages. The pages check the role, call the desk, and render. They do not reimplement visibility or phase rules.

Razor Pages is the UI because a phone that sleeps should resume from the last POST. A Blazor Server circuit dies when the browser does. The CSS is one file. Targets are at least 44px. Inputs are 16px so iOS does not zoom. A skip link is the first control.

Local process map.

```
browser
  -> Intake.Web :47231
       -> SQL Server in Docker :14333
       -> Azurite blob :10000
       -> FakeCaseReviewer (no network, no key)
```

`Ai:Provider=azure` selects `AzureOpenAiReviewer`. That type throws until an endpoint and a Key Vault secret exist. The desk catches that and does not write a fake success row.

Schema creation is `Database.EnsureCreated`. There is no migration history. Production alters need EF migrations before the first real firm.

## Tenancy

Every request under `/t/{slug}` binds a firm. A confirmed member sets `TenantContext.CaseTenantId` to that firm. Anyone else, including a public visit to the branded page, gets `Guid.Empty`.

EF global query filters on memberships, cases, answers, documents, change requests, messages, AI runs, access events, and consents compare `TenantId` to `CaseTenantId`. An empty id matches nothing. A forgotten filter returns no rows. It does not return every firm.

`SaveChanges` stamps `TenantId` on insert and refuses a change that would move a row to another firm.

Membership lookup runs before the filter can see the firm, so that one query uses `IgnoreQueryFilters`. Invites stay unfiltered for the reason above.

SQL row-level security is the production backstop, in `infra/sql/rls.sql`. It is not applied locally. The local login is `sa`, and the table owner bypasses row-level security. A stale `SESSION_CONTEXT` on a pooled connection was the leak both design sketches named, so the local path does not pretend that context is the lock. The tests prove the EF filter. A public bind reads zero rows. Another firm's member reads zero rows.

`DataRegion` is stored on the tenant. One process and one database run locally. Production is one deployment of the same Bicep template per region. Canada Central and Australia East do not share a database. The connection string is the seam.

`SubscriptionStatus` is the billing seam. `Suspended` blocks new answers and new invites. Export still works. No invoices, no plans, no prices.

A custom hostname is an edge mapping onto `/t/{slug}`. The MVP does not store a hostname column. Adding one later does not change case rows.

## Catalogue and versioning

`ReleaseCodec.Parse` is the boundary. Bad JSON throws. After that, keys, expressions, and placements are typed.

The seed release covers two programs, plus the forms those programs pull in.

- Visitor visa, IMM 5257. Purpose, dates, funds, host, occupation, prior refusal.
- Study permit, IMM 1294. School, DLI number, level, dates, province, and a CAQ slot when the province is Quebec.
- Family information. The representative chooses IMM 5645 or IMM 5707 when they invite the applicant, and can change it later on the forms card. The choice is stored on the case as `FamilyForm`, not as an answer. An applicant who is 18 or older completes that form. A missing date of birth keeps IMM 5645 in the list, because the app does not yet know the person is a minor. A parsed age under 18 drops both. The applicant is not asked which form, and the interview does not cite the guide.
- IMM 5476 Use of a Representative. Included for every case when `RepresentsApplicants` is true, which is the default. The applicant answers consent and the signature date. The representative's name, membership number, body, email, phone, and paid or unpaid flag live on the firm profile, not in the applicant interview.

Shared keys include identity, contact, passport, and address. Spouse keys appear only when marital status is married or common-law. Tourism asks for funds and hides the host. A family visit does the opposite. Quebec asks for a CAQ. Ontario does not.

Sources used as structure, not copied as form text.

- https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm5257.html
- Guide 5256
- https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm1294.html
- Guide 5269

A later release is a new file and a new hash. Open cases keep the hash they were built against. Answers survive because they are stored on the canonical key, not on a form field id. The pinned release still projects after the prompt text changes.

`FamilyForm` is a column on `Cases` and `Invites`. `EnsureCreated` does not add it to a database that already exists. Startup adds the column when it is missing, copies any `family.package` answer onto the case, and deletes that answer. In Development the same startup publishes the catalogue file on disk and points open cases at that release, so a prompt fix shows up without dropping the database. Production does not repin. Dropping the `intake` database and restarting is the clean path.

## Change monitoring

`ChangeMonitor.Diff` hashes each watched page. The first observation stores the hash and creates no notice. A later different hash inserts a `Pending` notice. Approve sets the reviewer and returns the same release JSON. It cannot edit legal content.

`WatchHostedService` waits 30 seconds, then checks every six hours. The admin page can check the official URLs or record a sample change. A seeded pending notice exists so the page is not empty on a fresh database. Approving it does not change the release.

Australia is the same watch list with Home Affairs URLs and `jurisdiction = AU`. The workflow does not change.

## AI review

`ICaseReviewer` takes a `ReviewPacket` and returns suggestions. Each suggestion has a severity (`Info`, `Warning`, `Risk`) and at least one citation. `ReviewRules.KeepCited` drops a suggestion whose citation is missing or whose key is not in the packet.

The local reviewer is `FakeCaseReviewer`, model `fake-rules-1`, prompt version `2026-10-04.3`. It flags empty required answers, a passport that is expired or inside six months, a departure before an arrival, a disclosed prior refusal, and missing required documents. Suggestion text uses the catalogue label for a field. Every detail says the text is a suggestion for the professional.

The inputs hash is SHA-256 of canonical JSON of the case id, program, release hash, questions, and documents. `AsOf` is not in the hash, so the same answers hash the same way tomorrow. The audit row stores prompt version, model, hash, and the kept JSON.

Northline has review on. Harbour has it off. A disabled firm writes no `AiRun` row.

The production reviewer is Azure OpenAI with a structured output of the same suggestion records. The app does not call it until `Ai:Provider` is `azure` and the deployment is configured. Switching a firm off is the `AiReviewEnabled` column. No code change.

A suggestion that cites one answer sits beside that answer. The badge is the severity. The title is the summary. The detail opens on click, because a phone has no hover. A suggestion that cites a document, or more than one field, stays in "Flags that span fields" and links to every cited key. The top of the file counts risks and warnings and links to those keys.

## Client briefing

`GistRules.FromAnswers` writes three short paragraphs from stored answers, the program, the phase, the missing keys, and the current flags. The first says who the applicant is and what they want. The second names the main cited concern and the risk and warning counts. The third names up to five missing items in catalogue labels, then "plus N more", and a place to start. Dates are spoken. A known country becomes a demonym. A province code becomes the province name. Sex is not inferred, so the story does not say she or he. Consent and the signature date collapse into one phrase when both are missing.

Each paragraph is a `GistClause`. A story clause is kept only when its sentence and its key list match a rebuild from the stored answers, the program, the phase, the missing list, and the suggestions. A sentence that adds a fact does not match and is dropped. Older one-fact clauses still use the word list. "Family name Nguyen and a brother in Toronto" is dropped. "Family name Nguyen." stays. The page shows the live rebuild. The key list sits behind a Sources toggle that starts closed. The disclaimer and the review notice share one slim strip that starts closed.

Open file is the primary action beside Run review. It leaves the briefing and shows the case board. `BoardRules` maps catalogue sections onto a fixed set of cards. Applicant, passport, travel, family, education, finances, documents, forms, flags, and representative. Each card has a tone, a label, a percent, and counts. The tone is risk when a suggestion cites a field on the card, then warning, then missing, then complete. Colour is paired with the label and a distinct icon. Flag chips and change requests use the same catalogue labels. The health row shows a readiness ring and segmented counts for risks, warnings, and complete cards. A card opens a dialog. The hash is the card id, Escape closes it, and the dialog holds focus. On a narrow screen the dialog is a full-height sheet. The same muted prompt, bold answer, and inline flag sit inside the dialog.

The glow, the aurora, the ring draw, and the typed reveal are presentation. `prefers-reduced-motion` shows the full briefing at once and skips those motions. Accent and brand colours still come from the firm.

## Official forms and the fill path

`FormRules.Progress` is the forms panel. Each row has the code, title, edition, PDF kind, filled count, total, and the missing prompts. `pdfField` on each placement is the catalogue label. `Imm5476` maps the stored answers onto the real AcroForm paths of the November 2025 file.

That file is checked in at `forms/ca/imm5476e.pdf`. It is a static XFA form that also has an AcroForm. Acrobat Reader shows a text value when three things are true: the AcroForm `/V` is set (and `/RV` for a rich-text family name), the widget has a normal appearance, and the matching XFA datasets node is set. The file is then rewritten without the Reader security wrapper. `tools/fill_imm5476.py` does that with pikepdf. It does not set NeedAppearances, because that rebuilds the radio buttons and drops their marks. Text widgets ship without an appearance, so the script draws the value in Courier New. It does not draw the 2D barcode and it does not submit the form.

Generate filled forms downloads `form-pack.zip` at the moment it is clicked. When Python and pikepdf are available, the zip includes `IMM5476.pdf`. The form pack page does the same fill when the professional clicks View PDF. The click saves the answers on that page, then opens the new PDF in the browser (`Content-Disposition: inline`). Staff can save those answers while the file is in draft, changes have been requested, or it is ready for you. A filled PDF is not stored. The next click fills again from the answers and the firm representative record at that moment. Every form in the zip still contributes a JSON field plan and a plain data sheet. The other forms on the pack page open that data sheet in the browser. The plan is the ordered list of visible placements, with the question, the legal label, `pdfField`, the stored value or null, and the source (`answer` or `representative`). Hidden placements, such as a spouse when the applicant is single, are absent. `fillMode` stays `desktop-agent` for an XFA form, including IMM 5476. If the filler cannot run, the read-me says the official form could not be filled on this computer and the field plan is included. The pack page does not offer CSV or JSON.

IMM 5257, IMM 5645, IMM 5707, and IMM 1294 are not filled. Their rows in the zip are the field plan and the data sheet. The data sheet says it is not the official IMM PDF.

The professional opens `IMM5476.pdf` in Acrobat Reader, reviews every field, validates the barcode, and signs. There is no IRCC send action in this app.

The zip contains applicant answers. The server writes an access event `field-plan` and then the bytes go to the professional's browser. They stay on that machine. The server does not post the plan or the PDF to a model. Do not paste the pack into a chat tool.

## Security and privacy

Auth is ASP.NET Core Identity with TOTP for staff. RFC 6238, SHA-1, 30 seconds, 6 digits, drift of one step. Applicants use a password only. Staff must pass the second step before the cookie is issued.

Entra External ID is the later option if Web wants Microsoft to host the directory. This slice uses Identity because the app has to run with no Entra tenant and no client secret. The user store is real. Demo passwords are demo data.

Uploads are untrusted. The desk sniffs PDF, JPEG, and PNG magic bytes, rejects everything else including HEIC, and stops at 10 MB. The display name is a sanitized basename. Each version is its own blob, `{tenant}/{case}/{version}`, with no filename in the name. The container is private and is created if it is missing. A download is a five-minute read SAS. A connection string uses an account SAS. `Blob:AccountUrl` with no connection string uses the managed identity and a user-delegation SAS. An empty configuration keeps the in-memory store.

Replace uploads a new current version and keeps the earlier ones. The access log records `replace:{key}`. The professional sees uploader, time, and size for every version. The applicant sees only the current file. Replacing removes review suggestions that cite that document until the next review run. A professional can accept a document, which locks it. The applicant cannot replace a locked document unless that slot has an open change request, or the professional reopens it. The professional can still replace it.

Access to a case is logged on view, export, download, accept, erase, field-plan, a change of family form (`family-form:5645` or `family-form:5707`), document replace, and document lock or reopen. Consent is a row with the policy version, collected before an applicant account is created. The applicant also records IMM 5476 consent and a signature date on the file.

Retention defaults to 24 months on the tenant. Erase is firm-admin only, and only after the file is accepted or withdrawn. It deletes answers, documents and blobs, messages, change requests, and AI runs. It clears the name and email, sets `ErasedAt`, and keeps the case row and the access log.

PIPEDA is the current duty. The Australian Privacy Act is the same shape once a tenant's region is Australia East. Data for that tenant lives in the Australia East deployment, not in the Canada database. TLS is required on every Azure service in the template. SQL and storage encrypt at rest by platform default. The local demo uses `Encrypt=True` against the Docker SQL instance.

Development shows the current TOTP code when `Demo:ShowMfaCode` is true. Production config leaves that false. No secret belongs in the repo. Development blob storage is `UseDevelopmentStorage=true`, which selects the Azurite emulator account.

## Azure topology

One deployment per region, from `infra/main.bicep`. Nothing in that file is deployed by this repo.

```
Internet
  -> App Service (Linux, .NET 8), system-assigned managed identity
       -> Azure SQL, Entra-only admin, TLS 1.2
       -> Storage account, private blob container, TLS 1.2, no public blob access
       -> Key Vault (RBAC), secrets read by the managed identity
       -> Application Insights on a Log Analytics workspace
```

The web app's SQL setting is `Authentication=Active Directory Default`. No SQL password is stored. Production blob access is `Blob__AccountUrl` plus the app identity (`AZURE_CLIENT_ID` for the user-assigned identity). The Bicep grants that identity Storage Blob Data Contributor on the account. Local Azurite uses `Blob__ConnectionString=UseDevelopmentStorage=true`.

`infra/sql/rls.sql` is applied by a non-owner login after the schema exists. `infra/sql/identity.sql` creates the contained user for the web app's managed identity.

`.github/workflows/ci.yml` builds, tests against SQL Server, and compiles the Bicep. It does not deploy.

## Roadmap

1. MVP, this repo. Two Canadian programs, shared questions, conditions, documents, branding, invite, review suggestions, change requests, JSON and CSV export.
2. The other official forms. IMM 5476 is filled in the pack. IMM 5257, IMM 5645, IMM 5707, and IMM 1294 are still a field plan. A later writer can follow the same AcroForm-plus-datasets path after each file is checked in Acrobat. The barcode is still validated by the professional. The app does not submit.
3. Australia. Add a Home Affairs release under jurisdiction `AU`, watch those URLs, and deploy the same template to Australia East. No new tables.
4. Billing. Read `SubscriptionStatus`. Add a plan and an invoice when Web is ready to charge. The column is already the gate.

## Decisions

Current answer rows, not an event log. Erase has to delete the personal data, and a fold would keep it in history.

Razor Pages, not Blazor Server. A sleeping phone resumes from the last POST.

Identity plus TOTP, not Entra, for the local slice. The directory has to exist without a Microsoft tenant.

Fail-closed EF filters now. Row-level security in SQL for production, not on the local `sa` connection.

A whole-file release hash. Changing a prompt is a new release. Open cases stay pinned.

AI off unless the tenant turns it on. Harbour is the proof.

The catalogue is provisional. The banner is on the release and on the screen.
