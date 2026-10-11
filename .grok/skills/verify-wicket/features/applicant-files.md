# Applicant files

Mei Nguyen signs in at Northline and sees the files seeded for her. Opening the visitor file shows that same program on the application page. The database rows for her email match the list.

## Sub-features

- `applicant-sign-in` accepts Mei's email and password and lands on My files. There is no authenticator step.
- `applicant-list` shows Visitor, Study, the combined Visitor and Study file, and Pathway, including a ChangesRequested phase.
- `applicant-open-visitor` opens the visitor file from the list.
- `applicant-stored` reads the same applicant's case rows from `WicketIntake_Verify`.

## How to get to it (user POV)

- Open `/t/northline` and choose `Sign in`.
- Enter `mei@northline.example` and the demo password, then choose `Continue`.
- On My files, choose the Visitor file.
- The direct list URL is `/t/northline/mine`. The visitor file URL is `/t/northline/mine/88888888-8888-8888-8888-888888888888`.

## Driving it with wicket-verify

Preconditions:

- Doctor reports `http://localhost:47241` and `WicketIntake_Verify`.
- The database was reseeded by this launch, so Mei's four files exist.
- Sign in as Mei, not as Rita. A staff session is redirected away from My files.

- **Sign in and list.** Choose `Sign in` on Northline and submit Mei's email and password. Run `powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 drive -Feature applicant-files`. `mine.html` contains `My files`, `Visitor`, `Study`, `Pathway`, `ChangesRequested`, and `88888888-8888-8888-8888-888888888888`.
- **Open the visitor file.** The same command opens the visitor URL. `visitor.html` contains `Your application` and `Visitor`.
- **Stored rows.** The same command writes `cases.tsv` from `dbo.Cases` where `ApplicantEmail` is `mei@northline.example`. The file has at least four data rows and includes `Draft` and `ChangesRequested`.

## Gotchas

- Mei has `TotpConfirmed` false. If the run stops on Authenticator, the account under test is a staff user.
- The study file's phase text is `ChangesRequested` with no space.
- `Pathway` is the chip for the Best PR pathway file, not the word "exploratory".
- Re-seeding happens at launch via `-ResetDb` on `WicketIntake_Verify` only. A drive against `WicketIntake_Dev` is a failed isolation check, not a passed test.
- Login writes an auth cookie named `wicket`. The HTML proof is the My files page fetched with that cookie, plus the SQL rows.
