# Case file

A Northline professional opens the file list and then Mei Nguyen's study file. The file page shows her name, her email, the Study chip, and the phase Waiting on them.

## Sub-features

- `work-list` lists Mei Nguyen and links to the study case id.
- `study-file` opens that case and shows the applicant, program, and phase.

## How to get to it (user POV)

- Sign in as Rita Chen, including the authenticator code.
- Choose `Open files` on the desk, or open `/t/northline/work`.
- Choose Mei Nguyen's study file, or open `/t/northline/cases/99999999-9999-9999-9999-999999999999`.

## Driving it with wicket-verify

Preconditions:

- Doctor reports `http://localhost:47241` and `WicketIntake_Verify`.
- The signed-in user is Rita (professional). An applicant cannot open `/t/northline/cases/{id}`.

- **File list.** Sign in as Rita and open Files. Run `powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 drive -Feature case-file`. `work.html` contains `Mei Nguyen` and `99999999-9999-9999-9999-999999999999`.
- **Study file.** The same command opens the study case. `study.html` contains `Mei Nguyen`, `mei@northline.example`, `Study`, and `Waiting on them`.

## Gotchas

- The visitor case id `88888888-8888-8888-8888-888888888888` is a different file and is Draft. Do not treat it as the study proof.
- Opening the case writes an access event. That is expected. The proof is the rendered file, not an empty audit table.
- The seeded study passport expiry is in the past so a later review can cite it. This recipe does not click `Run review`.
