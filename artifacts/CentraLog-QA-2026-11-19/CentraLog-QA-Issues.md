# CentraLog QA issue drafts

Live demo tested on November 19, 2026, in the ChatGPT in-app browser. Use the demo role buttons on the sign-in page. The transfer test stopped at confirmation and did not move any assets.

## BUG: Bulk transfer confirmation omits assets hidden by search

**Type:** Bug

**Where:** https://centralog.vercel.app/ → Overview → Asset inventory → Transfer selected

**Steps:**

1. Open https://centralog.vercel.app/. Expand **Use a project demo account**, choose **Manager**, and sign in.
2. In **Asset inventory**, search for `Lenovo Legion R7` and check **Lenovo Legion R7 (RTX 4060)** (asset **#27**) for bulk transfer.
3. Replace the search with `Printer Epson` and click **Search**. The only visible row is **Printer Epson** (asset **#30**), and its checkbox is clear.
4. Click **Transfer selected** and inspect the confirmation. Click **Cancel**. Search for `Lenovo Legion R7` again to verify that **#27** stayed selected.

**Expected:** The confirmation identifies each asset that will be moved by name and asset ID so the Manager can verify the transfer before submitting.

**Actual:** Asset **#27** remains selected while filtered out, and the confirmation says only “Move 1 selected asset to a new room and custodian.” It offers **Transfer assets** without identifying which asset will move.

**Account I used:** `manager_cl` (Manager demo account).

**Evidence:**

![Asset 27 checked in the Lenovo search results](01-transfer-selected.jpg)

![Only unchecked asset 30 is visible, while the toolbar still shows one asset selected](01-transfer-filtered.jpg)

![Transfer confirmation shows the count and omits the selected asset identity](01-transfer-confirmation.jpg)

## BUG: Asset details mislabels a maintenance resolution as verification or decommissioning

**Type:** Bug

**Where:** https://centralog.vercel.app/ → Overview → Asset inventory → Asset details → Transfer history

**Steps:**

1. Open https://centralog.vercel.app/. Expand **Use a project demo account**, choose **Accountant**, and sign in.
2. Open **Audit log** from the workspace navigation. Find **#30 Printer Epson** on **October 17, 2026**, and note the timestamp for the **Maintenance resolved** event.
3. Open **Overview**, click **Printer Epson** in the inventory, and scroll down to **Transfer history** in the asset drawer.
4. Compare the entry at the same timestamp with the Audit log. Use the time shown in your browser when matching the entries.

**Expected:** Printer Epson’s history identifies the matching event as “Maintenance resolved,” consistent with the Audit log.

**Actual:** The matching entry says “Asset status verified/decommissioned natively inside current workspace.”

**Account I used:** `accountant_cl` (Accountant demo account).

**Evidence:**

![Audit log identifies the Printer Epson event as Maintenance resolved](02-audit-log.jpg)

![Asset details gives the same timestamp a verification or decommissioning label](02-asset-history.jpg)

## FEATURE: Search the Audit log by asset name or ID

**Type:** Feature

**Who it is for:** Accountants who need to review all recorded changes for a particular asset.

**What they can do when it is done:** Filter Audit log entries by partial asset name, ignoring capitalization, or by exact asset ID with or without a leading `#`. Clear the search to restore the original list and order.

**How I will test it:**

1. Open https://centralog.vercel.app/. Use the **Accountant** project demo account (`accountant_cl`) and open **Audit log**. Note the starting entry count and find **#30 Printer Epson**.
2. Search for `pRiNtEr eP`. Confirm every Printer Epson entry remains and entries for other assets disappear.
3. Search for `#30`, then `30`. Confirm both searches return all and only entries for asset **#30**.
4. Search for `QA-NO-ASSET-99999`. Confirm a clear no-results message appears. Clear the search and confirm the original count and order return.

**Out of scope:** Date and operator filters, export, editing audit entries, and changes to existing access permissions.

**Evidence:** The live Audit log showed 31 entries across several assets and offered no asset search.

![Audit log with 31 mixed-asset entries and no search control](02-audit-log.jpg)
