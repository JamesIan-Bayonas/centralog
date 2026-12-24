# CentraLog partner QA • 19 December 2026

## Publish the tested changes

The PDF numbers 1–10 map to [GitHub issues 14–23](https://github.com/JamesIan-Bayonas/centralog/issues). The links in the replies will work **after the branch is pushed**. No comments have been posted. The original checkout already contains the edits. Do not apply them a second time.

1. From the original solution folder, import the local branch. This leaves the working files and current branch untouched.

```powershell
git bundle verify ./artifacts/CentraLog-QA.bundle
git fetch ./artifacts/CentraLog-QA.bundle refs/heads/qa/partner-tickets:refs/heads/qa/partner-tickets
git log --oneline 9c52fa1..qa/partner-tickets
git diff --stat 9c52fa1 qa/partner-tickets
```

2. Review the commits. When ready to publish, run `git push origin qa/partner-tickets`. Open a pull request into main. Use a regular merge to preserve the linked commits. The fixes use GitHub closing keywords except #17 and #21, which have outstanding historical-data limits.
3. Open each issue below and paste the quoted reply including its commit links. Open the links first to verify the diffs are accessible. Deploy the API and frontend together before requesting a live retest. No database migration is needed.
4. Use the two steps under each reply to demonstrate the patch. Ask the tester to record pass or still failing on the deployed version. Do not test disposal or repair writes on school records.

## Local evidence

Frontend production build and .NET build passed. All 25 Vitest cases passed. Ten compiled .NET cases passed in-process using EF InMemory, including two inputs to the history test. The normal test host did not return a result. MySQL concurrency, production data, physical sticker printing and deployment remain unverified. Chrome rendered simulated Overview data at 1366, 768 and 375 pixels and the desktop audit view. ESLint reported 27 errors and 3 warnings, matching the previous project record.

## PDF 1 · [#14 Current asset values](https://github.com/JamesIan-Bayonas/centralog/issues/14)

> I excluded disposed assets from Overview’s procurement total and the ledger’s current book value, including filtered totals. Historical rows and original costs remain visible.
>
> [Commit c3b9ce3](https://github.com/JamesIan-Bayonas/centralog/commit/c3b9ce371a8657e97a06afd414df5ba302f8dde3)

1. Open Overview and the unfiltered financial ledger with the same inventory as the report.
2. Subtract asset #35 once. The PDF snapshot gives ₱1,232,500 and ₱1,155,741.89 respectively. For live data, sum the current non-disposed rows because depreciation changes over time.

## PDF 2 · [#15 Sticker queue](https://github.com/JamesIan-Bayonas/centralog/issues/15)

> I blocked printing eligibility for disposed assets at the API and property screen. Disposal clears the queue flag, and the queue ignores older disposed records.
>
> [Commit 9287be0](https://github.com/JamesIan-Bayonas/centralog/commit/9287be0176c2153cf3414557927e708f61ec2f42)

1. Open the sticker queue and check that #35 is absent. Open its property record and check that adding it is disabled.
2. Queue an eligible test asset, dispose of it in a test database, then reopen the queue. Confirm other stickers remain.

## PDF 3 · [#16 Urgent count](https://github.com/JamesIan-Bayonas/centralog/issues/16)

> The dashboard now counts each non-disposed flagged asset and each asset in repair whose service date has arrived, once per asset. Starting a repair can clear the flag without hiding the overdue service.
>
> [Commit 19c2055](https://github.com/JamesIan-Bayonas/centralog/commit/19c2055babe3bb9142c25b67e01ff2bc1d32059b)

1. Check #29’s actual service date and repair status. Its name alone cannot make it overdue.
2. Compare the count to the expanded list. Confirm a future-dated, unflagged repair stays out.

## PDF 4 · [#17 Audit accuracy and repeated resolutions](https://github.com/JamesIan-Bayonas/centralog/issues/17)

> I separated room moves from custodian changes and added a concurrency check on the open repair. Existing rows remain intact. Where both custodian IDs are equal, no handoff is reported. Please retest with a new repair.
>
> [Commit 349b960](https://github.com/JamesIan-Bayonas/centralog/commit/349b96040614d4d69cb6b593fa23eec0d182d6cf) · [Commit 17c3403](https://github.com/JamesIan-Bayonas/centralog/commit/17c34033bb84e5571f3dc10d89660ab09bb084f5)

1. Move an asset without changing its custodian, then perform a real handoff. Check that only the corresponding columns change.
2. In a test database, resolve one open repair from two sessions. Expect one successful resolution and one rejection. Separate repair cycles can legitimately have separate resolutions.

## PDF 5 · [#18 Consistent labels](https://github.com/JamesIan-Bayonas/centralog/issues/18)

> I aligned peso icons, room names and lifecycle labels across Overview, asset details and the ledger. The ledger also uses the same status names in its CSV.
>
> [Commit 03f76a0](https://github.com/JamesIan-Bayonas/centralog/commit/03f76a0f13b3661b251691d012a740ac92b55349) · [Commit 17c3403](https://github.com/JamesIan-Bayonas/centralog/commit/17c34033bb84e5571f3dc10d89660ab09bb084f5)

1. Compare Room 101 (Admin Office) in registration and inventory. Check the peso symbol on the value card.
2. Compare Active and In Repair Loop in inventory, ledger and its export.

## PDF 6 · [#19 Custodian roles](https://github.com/JamesIan-Bayonas/centralog/issues/19)

> Known custodians now show the same ID and role used in registration, including on stickers. Actual handoffs show the previous and new roles. Unknown IDs stay visible without an invented name.
>
> [Commit 03f76a0](https://github.com/JamesIan-Bayonas/centralog/commit/03f76a0f13b3661b251691d012a740ac92b55349)

1. Compare custodian #1 in registration, inventory and the sticker preview. Expect Systems Lead.
2. Check a handoff to #2 in the audit report. Expect Network Admin as the new role.

## PDF 7 · [#20 Audit filters and CSV](https://github.com/JamesIan-Bayonas/centralog/issues/20)

> I added inclusive local dates and a Performed by filter. The CSV uses the same filtered rows and columns as the audit table.
>
> [Commit 0b341e2](https://github.com/JamesIan-Bayonas/centralog/commit/0b341e2ef07b1e9c0d722b29a6a751e3c3c9296f)

1. Combine an asset search with a date range and manager_cl. Include an entry on the final day.
2. Export CSV and compare the order, row count and users with the table. Clear filters to restore all entries.

## PDF 8 · [#21 Audit field values](https://github.com/JamesIan-Bayonas/centralog/issues/21)

> New edits record field names with before and after values. Status changes, activations and verifications have explicit labels. The older Printer Epson entries cannot be reconstructed when the original values were never saved. Those rows identify the missing detail.
>
> [Commit 349b960](https://github.com/JamesIan-Bayonas/centralog/commit/349b96040614d4d69cb6b593fa23eec0d182d6cf) · [Commit 17c3403](https://github.com/JamesIan-Bayonas/centralog/commit/17c34033bb84e5571f3dc10d89660ab09bb084f5)

1. Edit a test asset’s name and cost. Confirm the prior and new values appear. Start and resolve maintenance and check both status transitions.
2. Inspect the November 20 entries for #30. Confirm recorded changes are preserved. Long values are abbreviated after 44 characters when longer than 48, and edits exceeding four fields use multiple rows to fit the existing database column.

## PDF 9 · [#22 Inventory filters](https://github.com/JamesIan-Bayonas/centralog/issues/22)

> Status and category now combine with name or category search before pagination. Clear filters restores the full inventory.
>
> [Commit 4e25356](https://github.com/JamesIan-Bayonas/centralog/commit/4e253563db3e1dab610514be170a4e2bf1f60d76) · [Commit bf026c8](https://github.com/JamesIan-Bayonas/centralog/commit/bf026c88e03124b3345a405b421ccd12aa34839d)

1. Using the PDF dataset, choose In Repair Loop and expect #27, #28 and #29. Choose Disposed and expect #35.
2. Add a category and search word, then clear filters. Expect nine records only if the original dataset is unchanged.

## PDF 10 · [#23 Urgent details](https://github.com/JamesIan-Bayonas/centralog/issues/23)

> Select Urgent alerts to see IDs, names, reasons and time overdue. The count comes from that list. Assets flagged without a past service date are identified separately.
>
> [Commit 19c2055](https://github.com/JamesIan-Bayonas/centralog/commit/19c2055babe3bb9142c25b67e01ff2bc1d32059b)

1. Open the card and compare the listed IDs with the count. Check #29 against its saved service date.
2. Resolve a single overdue repair in a test database. Confirm it disappears and remains cleared after the next maintenance sweep. No due dates are changed.
