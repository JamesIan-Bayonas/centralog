# CentraLog QA patch comments

Copy the corresponding **Patch Applied** section into each existing issue. At the image line, attach the matching PNG from this package so GitHub inserts its attachment URL. The images show local test results. Patched UI screenshots remain pending because the local browser preview could not be reached.

## Bug 1 — Bulk transfer confirmation omits assets hidden by search

### Patch Applied

- **Root Cause**: Inventory search replaced the visible rows while selection retained only asset IDs. The transfer dialog could show the selection count but had no names to display for hidden assets.
- **Resolution**: Selection now keeps each asset’s name and ID. The confirmation lists every selected asset, and the inventory tells users that selection stays active across searches. The transfer sends the listed IDs with the chosen room and custodian.
- **Verification**: A local regression test selected an asset, filtered it out, and confirmed it still appeared by name and ID. The test verified that Cancel sent no request and that a subsequent two-asset transfer called the existing method with both listed IDs and the chosen destination.

**Retest**: As Manager, select Lenovo Legion R7 (#27), search for Printer Epson, and open **Transfer selected**. Expect #27 and its name in the dialog. Add #30 and reopen the dialog to check both IDs. Cancel to leave the records as they are.

**Status**: Patch applied locally. Browser layout verification, deployment, and partner retest remain pending.

![Passing bulk transfer regression test](01-transfer-verification.png)

Fixed in commit:
    
## Bug 2 — Asset details mislabels a maintenance resolution

### Patch Applied

- **Root Cause**: The per-asset history response omitted the recorded change summary. The drawer treated any entry with an unchanged room as verification or decommissioning.
- **Resolution**: The existing asset-history response now includes the recorded summary, and the drawer shows it under **Asset history**. Older entries without a summary display “Asset record changed.” Actual room relocations still show the original and destination rooms.
- **Verification**: The frontend regression test covered Maintenance resolved, a room relocation, and a response without a summary. Two .NET test cases run in-process confirmed that the same history and Audit log entry return matching summaries for both recorded and blank values.

**Retest**: As Accountant, find the **Maintenance resolved** entry for Printer Epson (#30) in **Audit log**. Open the asset drawer from **Overview** and compare the same timestamp under **Asset history**. Expect **Maintenance resolved** in both places.

**Status**: Patch applied locally. This fix requires the updated API and frontend. Browser layout verification, deployment, and partner retest remain pending.

![Passing asset history regression test](02-history-verification.png)

Fixed in commit:

## Feature — Search the Audit log by asset name or ID

### Patch Applied

- **Root Cause**: The Audit log rendered all loaded entries without a control to narrow the list by asset.
- **Resolution**: Added a labeled search that matches partial names regardless of capitalization or exact IDs with an optional leading `#`. It shows a result count and a no-match message. Clear search restores all entries in their original order.
- **Verification**: The local regression test verified mixed-case name matching, exact ID matching with and without `#`, no results, and restoration of the original list and order. Filtering used the existing audit response.

**Retest**: As Accountant, open **Audit log**. Search for `pRiNtEr eP`, `#30`, and `30`. Expect only the Printer Epson entries for each query. Search for `QA-NO-ASSET-99999`, verify the no-match message, then clear the search and confirm the original order and count return.

**Status**: Feature applied locally. Browser layout verification, deployment, and partner retest remain pending.

![Passing Audit log search regression test](03-audit-search-verification.png)

Fixed in commit:
