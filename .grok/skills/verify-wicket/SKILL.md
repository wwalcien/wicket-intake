---
name: verify-wicket
description: "Drive the Wicket intake web app in C:\\Dev\\wicket-intake the way a user does: firm landing, applicant files, staff desk, a case file, and the platform firm list. Use when proving a Wicket UI, login, or seeded-demo change, or when asked to verify wicket-intake."
---

# Verify Wicket

Wicket is a server-rendered Razor Pages app. Users sign in through a firm site (`/t/northline`, `/t/harbour`) or the platform desk (`/admin`). This skill launches a disposable copy and drives those pages over HTTP, using the same forms a browser submits.

The user's everyday copy is not a verification target. `.\run-local.ps1` with no flags uses database `WicketIntake_Dev` and ports 47231 (http) and 47232 (https), and Azurite container `wicket-azurite` on port 10010. Refuse that instance. A second verification launch is also refused while the recorded process is still alive, because both would share `WicketIntake_Verify`. The user's copy and one verification copy can run at the same time: different database, different ports, in-memory blobs.

Demo password for every seeded account is `Northline-demo-1`. Staff and the platform admin also enter the six-digit code printed on the authenticator page. Applicants do not.

## Launch

From `C:\Dev\wicket-intake`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 launch
```

That starts `run-local.ps1 -ResetDb -Database WicketIntake_Verify -HttpPort 47241 -HttpsPort 47242 -MemoryBlobs`. Reset drops only `WicketIntake_Verify`. The app recreates and reseeds it. Blobs stay in the process (`MemoryBlobStore`), so the shared Azurite container is not written.

Ready means `http://localhost:47241/` returns the home page containing `Wicket` and `Northline Immigration`. Kestrel is bound to `localhost` by `run-local.ps1`. The helper waits up to 8 minutes (schema creation on a fresh database included) and records the launcher pid in `.grok\verify-state\instance.json`. Launch starts that process with `Win32_Process.Create`, so it keeps running after the launch command returns.

Startup still requests the seeded IRCC form pages (`WatchHostedService` GETs the visitor and study guide URLs on canada.ca). Memory blobs do not touch Azurite. Those watch requests do leave the machine.

The app opens `https://localhost:47242` in a browser on startup (`OpenSite` in `Program.cs`). That window is not the harness. Leave it. Cleanup does not close it.

## Doctor

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 doctor
```

Doctor is read-only. It requires all of the following:

- State file names database `WicketIntake_Verify` and base URL `http://localhost:47241`.
- The recorded pid is still running.
- Port 47241 is listened on by that process or one of its children.
- Home page is HTTP 200 and contains `Wicket`, `Northline Immigration`, and `Harbour`.

Run doctor before every drive, and again whenever a page looks like the wrong site. Do not drive a port you did not launch.

## Drive

The harness is `wicket-verify.ps1`. It keeps a cookie session, reads `__RequestVerificationToken` from each form, and posts the same fields the pages post. Feature recipes are in `features/`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 drive -Feature applicant-files
```

Feature ids: `firm-landing`, `applicant-files`, `staff-desk`, `case-file`, `platform-firms`.

Stable handles are the routes, element ids, and visible labels, not coordinates:

| Page | Handles |
| --- | --- |
| `/t/{slug}/login` | `#email`, `#password`, button `Continue` |
| `/t/{slug}/mfa` | `#code`, button `Sign in`, banner `Demo code for this half minute` |
| `/admin/login` | `#email`, `#password`, `#code`, button `Sign in` |
| `/t/northline/mine` | heading `My files`, links under `/t/northline/mine/{caseId}` |
| `/t/northline/work` | heading `Files`, links under `/t/northline/cases/{caseId}` |
| `/t/northline/desk` | `Start here`, headings `Intake`, `Forms`, `CRM`, link `Open files` |
| `/admin/firms` | heading `Firms`, link `New firm` |

Seeded case ids: visitor `88888888-8888-8888-8888-888888888888`, study `99999999-9999-9999-9999-999999999999`.

## Evidence

Each drive writes a new folder under `.grok\verify-evidence\<timestamp>\<feature>\` and records that path in `.grok\verify-evidence\LATEST.txt`. Capture the page after the action, not only the last screen. `applicant-files` also writes `cases.tsv`, a SQL read of `dbo.Cases` for `mei@northline.example`, so the list on screen is checked against stored rows.

Proof rules:

- Use the real sign-in forms and the real case routes. Do not insert rows or call an internal setter.
- A heading alone is not enough for a file. Open the file URL and check the applicant, program chip, and phase.
- `-MemoryBlobs` means uploads never reach Azurite. Absence of a blob is not evidence that upload failed, and it is not evidence that upload worked. This map does not prove document upload.
- The demo authenticator code is the real TOTP check with the seeded secret. It is not a bypass header.

## Cleanup

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 cleanup
```

Cleanup kills the recorded pid and its children (`taskkill /PID <pid> /T /F`). It then drops `WicketIntake_Verify` and deletes `.grok\verify-state\instance.json`. It does not delete `.grok\verify-evidence\`, does not stop `wicket-azurite`, and does not drop `WicketIntake_Dev`. After cleanup, the evidence folder named in the drive output must still be on disk.

Run cleanup after a failed launch too, so a half-started process is not left on 47241.

## Helpers

`scripts\wicket-verify.ps1` is the only helper. Invoke it with the four commands above. `launch` and `cleanup` take no feature. `drive -Feature <id>` runs one mapped feature and prints `Evidence <folder>`.
