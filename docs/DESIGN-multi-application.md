# Multi-application intake workflow

**Product:** Wicket (ozcan-dev/wicket-intake @ `f3e264d59eaa15edccc55e873bbc2bf21085dfdb`)  
**Audience:** Web (Webern Walcien)  
**Status:** Design only — no code changes in this slice  
**Date:** 5 Oct 2026 (PT / AWST)

Today a case stores one `Program` (`visitor` | `study`) and one `FamilyForm` (`5645` | `5707`). The invite page `/t/{slug}/invite` is a single select. `CatalogueRules.Compose` already unions form placements inside **one** program and asks each canonical key once. This design extends that pattern across **several candidate applications** on one case, plus an exploratory PR-pathway mode with no form selected.

---

## 1. Data shape

### Case config

| Field | Today | Proposed |
| --- | --- | --- |
| `CaseRecord.Program` | single string | keep as **primary** (export / gist default); null when exploratory |
| `CaseRecord.FamilyForm` | `5645` \| `5707` | unchanged (still case config, not an answer) |
| **new** `CaseMode` | — | `targeted` \| `exploratory` |
| **new** `CaseApplications[]` | — | ordered candidate apps: `{ code, status, pinnedAt }` |
| Answers | one row per `(case, key)` | unchanged — still canonical keys |

`CaseApplication.code` examples: `visitor_trv`, `study_permit`, `work_permit`, `eta`, `pgwp`, `ee_fsw`, `ee_cec`, `ee_fst`, `pnp_*`, `family_sponsor_inland`, `family_sponsor_outland`, `exploratory_pr`.  
`status`: `active` | `narrowed` | `blocked`. Narrowed apps stay on the case; their-only keys drop out of Compose but rows stay in `Answers`.

`InviteRecord` gains the same multi-app list (JSON or child rows). Accept copies it onto the case via `OpenCaseAsync`.

### Canonical field registry

Already the catalogue model in `docs/DESIGN.md` and `catalogue/ca-mvp.release.json`:

- `QuestionDef` keyed once (`person.date_of_birth`, `passport.number`, …)
- `QuestionPlacement` on each `FormDef` maps that key into a form/section with `visibleWhen` / `requiredWhen`
- Compose: visible if **any** placement is visible; required if **any** visible placement requires it; one answer fans out on Project

**“Common” means the UNION of fields the selected applications need, with each shared key asked once.**  
Do **not** ask only the intersection — that underfills forms.

**Recommended ask order**

1. **Intersection first** — keys required by every active application (identity, contact, passport, current address). Builds early progress rings.
2. **Shared-but-not-universal** — keys needed by two or more apps.
3. **Application-specific extras** — e.g. study school/DLI/CAQ, visitor purpose/funds/host.
4. Within a repeated history (address / travel / education / employment), collect once at the **strictest** lookback and detail level among active apps.

### Lookback / detail (strictest wins)

| Domain | Typical IRCC window (cite) | MVP catalogue today | Rule when combining |
| --- | --- | --- | --- |
| Employment / activity history | IMM 5257 asks past **10 years** ([IMM 5257](https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm5257.html)) | Thin / mostly current occupation — **extend in catalogue** | Max years among selected apps |
| Address history | Often since age 18 or **10 years**, whichever more recent (common on Schedule A / background — [IMM 5669](https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm5669.html); exact TR form wording **unverified** for every package) | Current city/country only | Strictest window + no gaps |
| Education | Full post-secondary (and often secondary) as listed on form | Study-intent fields on IMM 1294 | Union of required rows; keep full history once |
| Travel / countries visited | Package-dependent | Visit purpose/dates on visitor | Strictest list wins |
| Family members | Parents, children, siblings on IMM 5645/5707 ([IMM 5645](https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm5645.html), [IMM 5707](https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm5707.html)) | Partial keys | One family section; form code still from `FamilyForm` |

Catalogue metadata to add per placement (or per form): `lookbackYears`, `detailLevel` (`summary` | `full`). Compose takes `max(lookbackYears)` and the richer detail level when the same key appears on multiple apps.

---

## 2. Representative invite and applicant experience

### Invite (`/t/northline/invite`)

1. Email (unchanged).
2. **Tick one or more applications** (not a single `<select>`). Include family-form choice once for temporary-residence apps that need it.
3. Optional: **Best PR pathway (exploratory)** — mutually exclusive with ticking concrete apps at send time (or allowed alone).
4. **Live preview** panel (client or small POST): sections, approx. question count, chips **Shared** vs **{app}**, document slots.
5. **Conflict strip** from the compatibility registry (`block` disables Create; `warn` needs acknowledge; `info` is soft).
6. Create link → `InviteAsync` stores the multi-app payload.

### Applicant

- Section cards from `ApplicantBoard` still work; Compose feeds the union interview.
- Each section (and optionally each field in the sheet) shows tags of which **active** applications it feeds.
- Progress rings count the union’s required keys (same as today, broader pool).

### Later narrowing (rep on case desk)

- Rep drops an application → `status = narrowed`.
- Re-Compose; keys only needed by narrowed apps become hidden (same rule as DESIGN: hidden answers stay in DB, out of interview and export).
- Re-activating an app restores those keys without re-asking answered ones.
- Changing `FamilyForm` stays the existing `SetFamilyFormAsync` path.

---

## 3. Compatibility registry

Store as data (catalogue sibling or `Intake.Rules` table), **not** scattered `if`s. Each rule: `{ id, apps[], severity, message, sourceUrl }`. Severity: **block** | **warn** | **info**.

| Id | Combination | Severity | Why | Source |
| --- | --- | --- | --- | --- |
| `trv_vs_eta` | TRV + eTA for same trip/person | **block** (or warn if nationality unknown) | Traveller needs a visitor visa **or** an eTA, not both | [eTA eligibility](https://www.canada.ca/en/immigration-refugees-citizenship/services/visit-canada/eta/eligibility.html); [Help Centre q1453](https://www.ircc.canada.ca/english/helpcentre/answer.asp?qnum=1453&top=16) |
| `study_plus_trv_outland` | Study permit + separate TRV when applying from outside | **info** | If a visa/eTA is needed, IRCC issues it **automatically** with the study permit — do not apply/pay separately | [Study permit: How to apply](https://www.canada.ca/en/immigration-refugees-citizenship/services/study-canada/study-permit/apply.html) |
| `study_plus_trv_inland` | Study/work permit holder applying for a new TRV from inside Canada | **info** | Separate TRV application is valid when criteria are met (valid permit, need to leave/return, visa expired/expiring/single-entry) | [Visitor visas for workers and students](https://www.canada.ca/en/immigration-refugees-citizenship/services/visit-canada/apply-new-temporary-resident-visa-within-canada.html) |
| `inland_vs_outland_spouse` | Inland spouse class + outland Family Class as dual “same filing” | **block** | Sponsor must choose **one** class of application on the checklist | [Guide IMM 5289](https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/guide-5289-sponsor-your-spouse-common-law-partner-conjugal-partner-dependent-child-complete-guide.html) |
| `applicant_vs_sponsor_person` | Applicant family form (5645/5707) + sponsor undertaking / sponsor forms on **same** invitee | **block** | Different people: principal applicant vs sponsor. Note: IMM 5645 and IMM 5707 are **both applicant** family-info forms for visitors/students/workers ([IMM 5645](https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm5645.html)); they are alternatives by package, not sponsor forms. Sponsor-side forms (e.g. undertaking) belong on a **sponsor case** or second invite |
| `5645_and_5707` | Both family forms active | **block** | Mutually exclusive package choice (existing product rule in DESIGN.md) | Package naming; firm chooses one |
| `study_plus_trv_sensible` | Study + TRV marked for counselling / inland return travel | **info** | Common planning pair; filing may still be one IRCC flow (see rules above) | Same IRCC study + inland TRV pages |
| `work_plus_trv` | Work permit + TRV | **info** | Same pattern as study: outland often auto-visa/eTA; inland TRV separate when needed | Study/work visa pages above |
| `pgwp_then_ee` | PGWP then Express Entry (CEC) | **info** | Sensible sequence, not a same-day dual filing; PGWP work can support CEC if TEER/language rules met | [PGWP](https://www.canada.ca/en/immigration-refugees-citizenship/services/study-canada/work/after-graduation.html); [CEC](https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/who-can-apply/canadian-experience-class.html) |
| `visitor_only_vs_study_intent` | Visitor purpose “study” without study permit | **warn** | Short-term study may be visit; program study usually needs a study permit — RCIC call | Study vs visit guidance on canada.ca (**exact boundary unverified in product copy**) |

---

## 4. Exploratory “Best PR pathway”

### Mode

- Invite with **no** concrete IMM program — `CaseMode = exploratory`, single app `exploratory_pr`.
- Questionnaire is a catalogue form (or release section) with its own placements; still canonical keys so handoff is a copy, not a transform.

### What to gather (for the rep’s recommendation)

| Topic | Example keys | Why |
| --- | --- | --- |
| Age / DOB | `person.date_of_birth` | CRS age bands |
| Education + ECA | `education[]`, `education.eca_status` | FSW / CRS / PNP |
| Language | `language.english_clb_*`, `language.french_clb_*` | CLB floors; French bonus |
| Work | `employment[]` with NOC/TEER, CA vs foreign, dates | FSW / CEC / FST / PNP |
| Job offer | `offer.*` | FSW selection / some PNP / AIP (**CRS job-offer points: confirm current CRS table** — IRCC has changed this; treat calculator as indicative) |
| Provincial ties | `ties.province`, relatives, study/work in province | PNP / AIP / rural |
| Spouse | education, language, CA work | CRS spouse factors |
| Canadian relatives | sibling 18+ citizen/PR | CRS +15 |
| Funds | `finance.settlement_funds` | FSW / some streams |
| Admissibility flags | prior refusals, criminal, medical | Hard stops for advice |
| French | NCLC / CLB French | Additional CRS points |

### Mapping to candidate programs (AI surfaces; **rep decides**)

| Pathway | Indicative fit signals | Official list source |
| --- | --- | --- |
| Express Entry — FSW | ≥1y skilled foreign work TEER 0–3, language, education, 67-point grid | [FSW](https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/who-can-apply/federal-skilled-workers.html) |
| Express Entry — CEC | ≥1y Canadian skilled work in last 3y | [CEC](https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/who-can-apply/canadian-experience-class.html) |
| Express Entry — FST | Trade experience + offer or cert of qualification | [Express Entry who can apply](https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/who-can-apply.html) |
| Indicative CRS | Age, education, language, CA/foreign work, spouse, French, sibling, CA education, PNP | [CRS criteria](https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/check-score/crs-criteria.html) — label **estimate only** |
| PNP | Provincial ties / offer / EE-aligned | [Provincial nominees](https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/provincial-nominees.html) |
| Family sponsorship | Spouse/partner/child/relative in Canada | [Family sponsorship](https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/family-sponsorship.html) |
| Study → PGWP → CEC | Study intent, funds, then work plan | Study + PGWP + CEC pages above |
| Atlantic / rural | Atlantic job offer / designated community | [Atlantic Immigration Program](https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/atlantic-immigration.html); Rural Community Immigration Pilot on canada.ca |

**Regulation:** Pathway recommendation is **regulated advice**. The AI may only list **candidate** pathways, gaps, and citations. Copy must say the licensed representative (RCIC/lawyer) makes the recommendation. Align with existing DESIGN rule: applicant never sees suggestions as advice; firm sees flags they can accept or ignore.

### Handoff

1. Rep reviews candidates and picks one or more concrete applications.
2. Case flips `exploratory` → `targeted`; `CaseApplications` replaced/extended with chosen codes.
3. Exploratory answers already on canonical keys **pre-fill** the multi-app interview; Compose adds missing extras.
4. Optional: store an `AiRun` / pathway snapshot for audit (prompt version, model, input hash) — same pattern as review.

---

## 5. End-to-end flow

```mermaid
flowchart TD
  A[Rep opens /t/northline/invite] --> B{Mode?}
  B -->|Targeted| C[Tick candidate applications]
  B -->|Exploratory| D[Send Best PR pathway invite]
  C --> E[Compatibility registry]
  E -->|block| C
  E -->|warn/info OK| F[Live preview: union sections + counts]
  F --> G[Create invite link]
  D --> G
  G --> H[Applicant joins]
  H --> I{CaseMode}
  I -->|exploratory| J[Pathway questionnaire]
  J --> K[AI surfaces candidates + gaps]
  K --> L[Rep recommends and picks apps]
  L --> M[Convert to multi-app case]
  I -->|targeted| N[Compose UNION interview]
  M --> N
  N --> O[Section cards + app tags]
  O --> P[Submit to firm]
  P --> Q{Rep narrows apps?}
  Q -->|yes| R[status=narrowed; hide extras; keep answers]
  R --> N
  Q -->|no| S[Project/export per active form]
```

---

## 6. Build slices (shippable order)

| # | Slice | Verify | Code touchpoints (named from repo) |
| --- | --- | --- | --- |
| 1 | **Multi-app on case + invite (data only)** — `CaseApplications` JSON column (or table); invite payload; backfill `Program` ↔ single active app | Unit: invite round-trip; existing single-program cases still open | `Records.cs` (`CaseRecord`, `InviteRecord`); `AppDbContext.cs`; `CaseDesk.InviteAsync` / `AcceptInviteAsync` / `OpenCaseAsync`; startup column ensure (same pattern as `FamilyForm`) |
| 2 | **Compose over many programs** — `FormsFor` / `Compose` / `Project` accept `IReadOnlyList<string> programs` (or derive from active apps); union placements; document lookback max | `CatalogueTests` + `GistFormTests`: visitor+study asks shared keys once, study-only extras once | `Catalogue.cs` (`FormsFor`, `Compose`, `Project`); callers in `CaseDesk.cs`, `Forms.cs`, `ApplicantHome` build path, `Gist.cs`, `Board.cs` |
| 3 | **Invite UI** — checkboxes, preview endpoint, registry evaluation | Manual on northline: tick study+visitor, see shared vs specific counts; block TRV+eTA | `Invite.cshtml`, `Invite.cshtml.cs`; new `Compatibility.cs` (+ JSON registry under `catalogue/` or `src/Intake.Rules`); `desk.js` / `ask.css` as needed |
| 4 | **Applicant tags + narrowing** — section tags; rep control on `Case.cshtml` to drop/reactivate apps | Narrow study after answers: study keys hidden, person.* still shown | `ApplicantHome.cs` (`ApplicantSection` + tags); `Case.cshtml` / `Case.cshtml.cs`; `CaseDesk` narrow API; access log action |
| 5 | **Exploratory catalogue + handoff** — `exploratory_pr` questions in release; invite mode; convert action pre-fills | Seed path: exploratory → pick CEC+study extras → keys already filled | `catalogue/ca-mvp.release.json` (new form/program); `IntakeSeeder.cs`; `CaseDesk` convert; review/gist copy that AI is not the recommender |
| 6 | **Indicative CRS / pathway surfacing** — optional AI or rules table; citations required | Fake reviewer lists FSW/CEC with gaps; no “you should apply” wording | `Review.cs` / new `PathwayRules.cs`; `FakeCaseReviewer`; tenant `AiReviewEnabled` gate |

Slice 1–2 alone deliver multi-app ask-once without exploratory. Slice 5 depends on 1–2. Compatibility registry can land with slice 3 using a minimal hard-coded set, then move to JSON.

---

## 7. Open questions (Web / licensed RCIC)

1. For outland study (+ work), should the product **hide** a separate TRV tick by default (info-only), or keep it for counselling notes?
2. Confirm when packages require IMM **5707** vs **5645** for this firm’s corridors — product already treats them as exclusive case config.
3. May exploratory pathway run without a signed retainer / representation agreement, or only after IMM 5476 consent?
4. Which PNP / rural / Atlantic streams are in v1 of the pathway list (full canada.ca set vs firm shortlist)?
5. CRS calculator: ship indicative score now, or wait until an RCIC signs off on factor tables after recent IRCC CRS changes?

---

*Catalogue prompts remain provisional study aids, not official forms. A licensed RCIC or lawyer must verify every rule and prompt before reliance.*
