# Staff desk

Rita Chen signs in at Northline, enters the authenticator code shown on the page, and lands on the product desk. Northline has intake, forms, and CRM turned on.

## Sub-features

- `staff-password` accepts Rita's email and password and shows the authenticator page.
- `staff-code` accepts the printed six-digit code.
- `desk-products` shows Intake, Forms, and CRM, with a link to the file list.

## How to get to it (user POV)

- Open `/t/northline/login`.
- Enter `rita@northline.example` and the demo password, then choose `Continue`.
- Read the code in `Demo code for this half minute` and choose `Sign in`.
- The desk URL is `/t/northline/desk`. The page opens on Today, with one next step, then the open files. Intake, Forms, and CRM stay on the page.

## Driving it with wicket-verify

Preconditions:

- Doctor reports `http://localhost:47241` and `WicketIntake_Verify`.
- `Demo:ShowMfaCode` is true, which `run-local.ps1` sets for this launch.

- **Password then code.** Submit Rita's email and password, then submit the code from the authenticator banner. Run `powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 drive -Feature staff-desk`.
- **Desk.** The same command saves `desk.html`. It contains `Northline Immigration`, `Intake`, `Forms`, `CRM`, and `/t/northline/work`.

## Gotchas

- The code changes every 30 seconds. The verifier allows one step of drift. If the banner is missing, the launch was not started with `Demo:ShowMfaCode`.
- Harbour's desk is a different firm and does not prove Northline's product switches.
- The desk is not the file list. Opening a case is the case-file recipe.
