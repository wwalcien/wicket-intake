# Firm landing

The public home page lists the demo firms. Each firm page names the firm, its region, and offers sign-in. A firm with intake turned on also offers to start an application.

## Sub-features

- `home-firms` lists Northline Immigration and Harbour on `/`.
- `northline-landing` shows Canada Central and the start and sign-in actions.
- `harbour-landing` shows Australia East and sign-in. Harbour also has intake, so start is present.

## How to get to it (user POV)

- Open the site root.
- Choose `Northline Immigration`.
- Choose `Harbour & Co.`.
- On a firm page, choose `Sign in` or `Start an application`.

## Driving it with wicket-verify

Preconditions:

- Doctor reports `http://localhost:47241` and `WicketIntake_Verify`.
- No cookie session is required.

- **Home.** Open the site root. Run `powershell -NoProfile -ExecutionPolicy Bypass -File .grok\skills\verify-wicket\scripts\wicket-verify.ps1 drive -Feature firm-landing`. `home.html` contains `Northline Immigration` and `Harbour`.
- **Northline.** The same command saves `northline.html`. It contains `Start an application`, `Sign in`, and `CanadaCentral`.
- **Harbour.** The same command saves `harbour.html`. It contains `Harbour` and `AustraliaEast`.

## Gotchas

- `CanadaCentral` and `AustraliaEast` are the region strings the page prints. Do not look for a spaced label.
- Harbour has intake on and automated review off. A missing `Start an application` link on Harbour means intake is off, which is a product change, not a regional difference.
- This recipe does not sign in and does not create a file.
