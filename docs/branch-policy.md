# Permanent branch policy and repository onboarding

All Meitou-Modding-Ecosystem repositories use the [central permanent policy](https://github.com/TheIvoryDisaster/GutenStructure/blob/main/docs/branch-policy.md):

| Branch | Requirement |
| --- | --- |
| Ordinary branches | Unprotected |
| beta | PR + passing CI; no approval |
| main / release | PR + passing CI; one approval from another writer only where the repo has a CODEOWNERS file on `release`; the owner's `release-debugger` team may bypass it through a PR |

GitHub Actions has no review bypass, and PR/CI safety has none. A CODEOWNERS file marks a collaborative repo: add one only where main and release should need an approval; the approver need not be a code owner.

GitHub templates copy source, not branch rulesets, team permissions, environments or secrets. GutenStructure's Configure release branch protections discovers new public org repositories hourly at minute 17, assigns the team repository write access if missing, and applies the policy. To configure a new repo immediately, ask an authorized GutenStructure maintainer to preview then apply that workflow on main, target organization. Do this before relying on protected merges or publishing. Keep Release readiness in the caller CI and verify actual passing runs; expected checks with no matching workflow will wait forever.

Create main/release from reviewed stable source when ready; policy targets them even before they exist. Keep this template's immutable reviewed central workflow pins, updating both release gate and package publisher together through PRs. Private repos require separate plan/protection validation; no Azure access is granted by discovery. External platform secrets remain in author-owned environments and are never copied from this template.
