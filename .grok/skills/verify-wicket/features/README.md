# Wicket verification map

This directory is the maintained source for verifying the user-facing behavior of Wicket. Read the index before driving the app, then use the matching feature file as the recipe.

## Baseline preconditions

- Launch with `wicket-verify.ps1 launch` so the site is `http://localhost:47241` and the database is `WicketIntake_Verify`.
- Run `wicket-verify.ps1 doctor` and require that pid, port, and database.
- Never drive `WicketIntake_Dev` or ports 47231 and 47232.
- Password for every seeded account is `Northline-demo-1`.
- Mei Nguyen (`mei@northline.example`) is an applicant and has no authenticator step.
- Rita Chen (`rita@northline.example`) and Ada Pell (`ada@webern.example`) stop on the authenticator code printed on the page.

## Driving conventions

- Start every recipe from the seeded database created by launch.
- The harness posts the real forms. Keep the routes, field names, and flags unchanged.
- Run every command from `C:\Dev\wicket-intake`.
- A new sign-in uses a new cookie session. Do not reuse a staff session for an applicant check.
- Cleanup drops `WicketIntake_Verify` and does not remove proof files.

## Proof and skip reporting

- Save the HTML returned after each user action.
- A list page is not proof of a file. Open the file URL as well.
- Where the recipe names a SQL read, that read is the stored-state check beside the HTML.
- Record the feature id in the evidence folder name.
- Report an unreachable path with the command and the unmet precondition.
- Do not report a skipped entry point as verified through a different path.

## Feature entry contract

Each feature file starts with an H1 title and one paragraph describing the user-visible behavior. It then uses exactly four H2 sections in this order.

1. `Sub-features` lists short IDs with one line for each behavior.
2. `How to get to it (user POV)` lists every user entry point.
3. `Driving it with wicket-verify` starts with `Preconditions:` and uses labeled bullets that pair each user action with an exact command and observable result.
4. `Gotchas` lists traps that can waste or invalidate a verification run.

## Features

- [Firm landing](./firm-landing.md) covers the public home page and the Northline and Harbour firm pages.
- [Applicant files](./applicant-files.md) covers Mei signing in and opening her visitor file.
- [Staff desk](./staff-desk.md) covers Rita's authenticator sign-in and the Northline product desk.
- [Case file](./case-file.md) covers the staff file list and Mei's study file.
- [Platform firms](./platform-firms.md) covers Ada signing in and the firm table.
