# Platform firms

Ada Pell signs in on the platform desk with email, password, and authenticator code on one form, then opens the firm table. Northline is listed with intake, forms, and CRM. Harbour is listed by its slug.

## Sub-features

- `admin-sign-in` accepts Ada's email, password, and the printed code.
- `firm-table` shows Northline Immigration and the harbour slug, with Northline's three products.

## How to get to it (user POV)

- Open `/admin/login`.
- Enter `ada@webern.example`, the demo password, and the code in `Demo code for this half minute`, then choose `Sign in`.
- Choose `Manage firms`, or open `/admin/firms`.

## Driving it with wicket-verify

Preconditions:

- Doctor reports `http://localhost:47241` and `WicketIntake_Verify`.
- Use `/admin/login`, not `/t/northline/login`. Ada is not a Northline member.

- **Sign in and table.** Submit Ada's email, password, and the code shown on the same page, then open Firms. Run `powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 drive -Feature platform-firms`. `firms.html` contains `Northline Immigration`, `harbour`, and `Intake, Forms, CRM`.

## Gotchas

- The platform form posts `code` with the password. A staff firm login posts the code on the next page. Using the firm login for Ada fails the membership check.
- `Intake, Forms, CRM` is the joined product list for Northline. Harbour's cell is `Intake` only. The recipe asserts Northline's list and Harbour's slug.
- Creating a firm is not part of this recipe. `New firm` is only a link that must remain reachable from this page's template, and this drive does not click it.
