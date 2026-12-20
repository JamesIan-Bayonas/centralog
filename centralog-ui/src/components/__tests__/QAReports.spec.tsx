import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { vi } from 'vitest';
import App from '../../App';
import { AssetDetailSidebar } from '../AssetDetailSidebar';
import { AuditLogReport } from '../AuditLogReport';
import { PropertyOverview } from '../PropertyOverview';
import { useAuth } from '../../context/AuthContext';
import { api, assetApi, assetApiEnriched, type Asset } from '../../services/api';
import { formatAuditTimestamp } from '../../services/auditTimestamp';

vi.mock('../../context/AuthContext', () => ({ useAuth: vi.fn() }));

const asset: Asset = {
  id: 40, name: 'Thinkpad', categoryTag: 'Workstations', procurementCost: 35000,
  roomId: 101, custodianId: 1, lifecycleState: 1,
  createdAt: '2026-01-01T00:00:00Z', updatedAt: '2026-01-01T00:00:00Z',
  acquisitionDate: '2026-01-10T00:00:00Z', nextServiceDate: null,
  isMaintenanceFlagged: false, expectedLifespanMonths: 60, depreciationMethod: 1,
  salvageValue: 0
};

const maintenanceEvent = {
  logId: 1, oldRoomId: 101, oldRoomName: 'Admin office', newRoomId: 101, newRoomName: 'Admin office',
  oldCustodianId: 1, oldCustodianName: 'Systems lead', newCustodianId: 1, newCustodianName: 'Systems lead',
  modifiedByUserId: 1, operatorUsername: 'qa', timestamp: '2026-10-17T00:00:00Z',
  changeSummary: 'Maintenance resolved'
};

function setRole(roleName = 'Manager') {
  vi.mocked(useAuth).mockReturnValue({
    user: { userId: 1, username: 'qa', email: 'qa@example.invalid', roleName },
    token: 'fixture', isAuthenticated: true, loginSession: vi.fn(), logoutSession: vi.fn(),
    hasClearance: roles => roleName === 'SystemAdmin' || roles.includes(roleName)
  });
}

beforeEach(() => {
  vi.restoreAllMocks();
  setRole();
  vi.spyOn(api, 'get').mockImplementation(async url => ({ data: url.includes('summary') ? {
    totalAssetCount: 1, totalSystemValue: 35000, activeCount: 0,
    inMaintenanceCount: 0, urgentAlertCount: 0, disposedCount: 0
  } : { items: [asset], totalCount: 1, pageNumber: 1, pageSize: 20, totalPages: 1 } }));
  vi.spyOn(assetApiEnriched, 'getCategoryTagSuggestions').mockResolvedValue(['Workstations']);
  vi.spyOn(assetApiEnriched, 'getHardwareNameSuggestions').mockResolvedValue([]);
  vi.spyOn(assetApiEnriched, 'getAssetById').mockResolvedValue(asset);
  const history = { assetId: asset.id, assetName: asset.name, timelineEntries: [] };
  vi.spyOn(assetApi, 'getAssetHistory').mockResolvedValue(history);
  vi.spyOn(assetApiEnriched, 'getAssetHistory').mockResolvedValue(history);
});

describe('November partner QA fixes', () => {
  it('confirms assets selected across inventory searches and submits the listed IDs', async () => {
    const printer = { ...asset, id: 30, name: 'Printer Epson' };
    vi.mocked(api.get).mockImplementation(async (url, config) => ({ data: url.includes('summary') ? {
      totalAssetCount: 2, totalSystemValue: 70000, activeCount: 0,
      inMaintenanceCount: 0, urgentAlertCount: 0, disposedCount: 0
    } : { items: (config?.params as { searchTerm?: string } | undefined)?.searchTerm === 'Printer Epson' ? [printer] : [asset] } }));
    const transfer = vi.spyOn(assetApiEnriched, 'executeBulkTransfer').mockResolvedValue({ message: 'Transferred' });
    render(<App />);
    fireEvent.click(await screen.findByRole('checkbox', { name: /Select Thinkpad/ }));
    const search = screen.getByRole('textbox', { name: /Search assets by name or category/ });
    fireEvent.change(search, { target: { value: 'Printer Epson' } });
    fireEvent.click(screen.getByRole('button', { name: 'Search' }));
    const printerSelection = await screen.findByRole('checkbox', { name: /Select Printer Epson/ });
    expect(screen.queryByRole('checkbox', { name: /Select Thinkpad/ })).not.toBeInTheDocument();
    expect(printerSelection).not.toBeChecked();
    fireEvent.click(screen.getByRole('button', { name: 'Transfer selected' }));
    const confirmation = screen.getByRole('dialog', { name: 'Transfer selected assets' });
    expect(within(confirmation).getByRole('list', { name: 'Assets to transfer' })).toHaveTextContent('#40 Thinkpad');
    expect(confirmation).not.toHaveTextContent('Printer Epson');
    fireEvent.click(within(confirmation).getByRole('button', { name: 'Cancel' }));
    expect(transfer).not.toHaveBeenCalled();

    fireEvent.click(printerSelection);
    fireEvent.click(screen.getByRole('button', { name: 'Transfer selected' }));
    const batchConfirmation = screen.getByRole('dialog', { name: 'Transfer selected assets' });
    expect(within(batchConfirmation).getAllByRole('listitem').map(row => row.textContent)).toEqual([
      '#40 Thinkpad', '#30 Printer Epson',
    ]);
    fireEvent.change(within(batchConfirmation).getByLabelText('Destination room'), { target: { value: '202' } });
    fireEvent.change(within(batchConfirmation).getByLabelText('New custodian'), { target: { value: '2' } });
    fireEvent.click(within(batchConfirmation).getByRole('button', { name: 'Transfer assets' }));
    await waitFor(() => expect(transfer).toHaveBeenCalledWith([40, 30], 202, 2));
    await waitFor(() => expect(batchConfirmation).not.toBeInTheDocument());
    expect(printerSelection).not.toBeChecked();
  });

  it('shows the recorded maintenance event and gives older responses a neutral fallback', async () => {
    vi.mocked(assetApi.getAssetHistory).mockResolvedValue({
      assetId: asset.id, assetName: asset.name, timelineEntries: [
        maintenanceEvent,
        { ...maintenanceEvent, logId: 2, changeSummary: undefined },
        { ...maintenanceEvent, logId: 3, changeSummary: 'Room relocation', newRoomId: 202, newRoomName: 'Server room' },
      ]
    });
    render(<App />);
    fireEvent.click(await screen.findByRole('button', { name: 'Thinkpad' }));
    const drawer = within(screen.getByRole('dialog', { name: 'Asset details' }));
    expect(await drawer.findByText('Maintenance resolved')).toBeInTheDocument();
    expect(drawer.getByText('Asset record changed')).toBeInTheDocument();
    expect(drawer.getByText('Room relocation')).toBeInTheDocument();
    expect(drawer.getByText('Server room')).toBeInTheDocument();
    expect(drawer.queryByText(/verified\/decommissioned/)).not.toBeInTheDocument();
  });

  it('uses the authorized Audit log to recover a missing summary by asset and log ID', async () => {
    setRole('Accountant');
    const timestamp = '2026-11-20T08:54:18';
    vi.mocked(assetApi.getAssetHistory).mockResolvedValue({
      assetId: asset.id, assetName: asset.name, timelineEntries: [
        { ...maintenanceEvent, timestamp, changeSummary: undefined },
      ]
    });
    const request = vi.spyOn(assetApiEnriched, 'getAuditLog').mockResolvedValue([
      { ...maintenanceEvent, assetId: asset.id, assetName: asset.name, timestamp },
      { ...maintenanceEvent, assetId: 99, assetName: 'Other asset', changeSummary: 'Unrelated event' },
    ]);
    render(<AssetDetailSidebar
      asset={asset}
      onClose={vi.fn()}
      onActivateAsset={vi.fn()}
      onInitiateMaintenance={vi.fn()}
      onResolveMaintenance={vi.fn()}
      onOpenOverview={vi.fn()}
    />);
    const drawer = within(screen.getByRole('dialog', { name: 'Asset details' }));
    expect(await drawer.findByText('Maintenance resolved')).toBeInTheDocument();
    expect(drawer.getByText(new Date(`${timestamp}Z`).toLocaleString())).toBeInTheDocument();
    expect(drawer.queryByText('Unrelated event')).not.toBeInTheDocument();
    expect(request).toHaveBeenCalledTimes(1);
  });

  it.each(['2026-11-20T08:54:18', '2026-11-20T08:54:18Z', '2026-11-20T16:54:18+08:00'])(
    'formats the same instant in local time for %s', timestamp => {
      expect(formatAuditTimestamp(timestamp)).toBe(new Date('2026-11-20T08:54:18Z').toLocaleString());
    }
  );

  it('refreshes the open drawer after successful maintenance actions and keeps state on a rejected start', async () => {
    const active = { ...asset, lifecycleState: 2, isMaintenanceFlagged: true };
    vi.mocked(api.get).mockImplementation(async url => ({ data: url.includes('summary') ? {
      totalAssetCount: 1, totalSystemValue: 35000, activeCount: 1,
      inMaintenanceCount: 0, urgentAlertCount: 1, disposedCount: 0
    } : { items: [active] } }));
    const history = vi.mocked(assetApi.getAssetHistory);
    const startedEvent = { ...maintenanceEvent, logId: 2, changeSummary: 'Maintenance started' };
    vi.spyOn(assetApiEnriched, 'initiateMaintenanceAction')
      .mockRejectedValueOnce(new Error('Start rejected by server'))
      .mockImplementationOnce(async () => {
        history.mockResolvedValue({ assetId: active.id, assetName: active.name, timelineEntries: [startedEvent] });
        return { message: 'Started' };
      });
    vi.spyOn(assetApiEnriched, 'resolveMaintenanceAction').mockImplementation(async () => {
      history.mockResolvedValue({ assetId: active.id, assetName: active.name, timelineEntries: [maintenanceEvent, startedEvent] });
      return { message: 'Resolved' };
    });

    render(<App />);
    fireEvent.click(await screen.findByRole('button', { name: active.name }));
    const drawer = within(screen.getByRole('dialog', { name: 'Asset details' }));
    await drawer.findByText('No changes have been recorded for this asset.');
    fireEvent.click(drawer.getByRole('button', { name: 'Start maintenance' }));
    await screen.findByText(/Start rejected by server/);
    expect(drawer.queryByRole('button', { name: 'Complete maintenance' })).not.toBeInTheDocument();

    fireEvent.click(drawer.getByRole('button', { name: 'Start maintenance' }));
    expect(await drawer.findByText('Maintenance started')).toBeInTheDocument();
    fireEvent.click(drawer.getByRole('button', { name: 'Complete maintenance' }));
    expect(await drawer.findByText('Maintenance resolved')).toBeInTheDocument();
    expect(drawer.getByRole('button', { name: 'Start maintenance' })).toBeInTheDocument();
  });

  it('keeps maintenance events out of the property Transfer History tab', async () => {
    vi.mocked(assetApiEnriched.getAssetHistory).mockResolvedValue({
      assetId: asset.id, assetName: asset.name, timelineEntries: [
        maintenanceEvent,
        { ...maintenanceEvent, logId: 2, oldRoomId: 101, newRoomId: 202, newRoomName: 'Server room' },
      ]
    });
    render(<PropertyOverview assetId={asset.id} onBack={vi.fn()} />);
    const panel = await screen.findByRole('tabpanel');
    expect(within(panel).getByText('Transferred from Admin office to Server room')).toBeInTheDocument();
    expect(within(panel).queryByText('Transferred from Admin office to Admin office')).not.toBeInTheDocument();
  });

  it('filters audit entries by name or exact ID and restores the original order on clear', async () => {
    setRole('Accountant');
    const request = vi.spyOn(assetApiEnriched, 'getAuditLog').mockResolvedValue([
      { ...maintenanceEvent, assetId: 30, assetName: 'Printer Epson' },
      { ...maintenanceEvent, logId: 2, assetId: 130, assetName: 'Projector 30' },
      { ...maintenanceEvent, logId: 3, assetId: 30, assetName: 'Printer Epson', changeSummary: 'Asset record changed' },
    ]);
    render(<AuditLogReport />);
    const search = await screen.findByRole('searchbox', { name: 'Search by asset name or ID' });
    expect(screen.getAllByText(new Date(maintenanceEvent.timestamp).toLocaleString()).length).toBe(3);
    const assetCells = () => screen.getAllByRole('row').slice(1).map(row => within(row).getAllByRole('cell')[1]?.textContent);
    const originalOrder = assetCells();
    expect(originalOrder).toEqual(['#30 Printer Epson', '#130 Projector 30', '#30 Printer Epson']);
    for (const value of ['pRiNtEr eP', '#30', ' 30 ']) {
      fireEvent.change(search, { target: { value } });
      expect(assetCells()).toEqual(['#30 Printer Epson', '#30 Printer Epson']);
      expect(screen.getByRole('status')).toHaveTextContent('2 of 3 entries');
    }
    fireEvent.change(search, { target: { value: 'QA-NO-ASSET-99999' } });
    expect(screen.getByText('No audit entries match this asset search.')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Clear search' }));
    expect(search).toHaveFocus();
    expect(assetCells()).toEqual(originalOrder);
    expect(request).toHaveBeenCalledTimes(1);
  });
});

describe('Partner QA reports #8, #9 and #10', () => {
  it.each(['   ', '\t\u00a0 '])('#10 rejects whitespace-only registration (%j) before dispatch and permits correction', async name => {
    const register = vi.spyOn(assetApiEnriched, 'importAssetRegistryBatch').mockResolvedValue({ recordsImported: 1, message: 'Registered' });
    render(<App />);
    await screen.findByRole('row', { name: /Thinkpad/ });
    const nameInput = screen.getByLabelText(/Asset name/);
    fireEvent.change(nameInput, { target: { value: name } });
    fireEvent.change(screen.getByLabelText(/Procurement cost/), { target: { value: '5000' } });
    fireEvent.submit(nameInput.closest('form')!);
    expect(register).not.toHaveBeenCalled();
    expect(nameInput).toHaveAttribute('aria-invalid', 'true');
    expect(nameInput).toHaveFocus();
    expect(screen.getByRole('alert')).toHaveTextContent('Enter an asset name containing more than spaces.');

    fireEvent.change(nameInput, { target: { value: '  Thinkpad  ' } });
    fireEvent.submit(nameInput.closest('form')!);
    await waitFor(() => expect(register).toHaveBeenCalledWith([{
      name: 'Thinkpad', categoryTag: 'Workstations', procurementCost: 5000,
      roomId: 101, custodianId: 1, imageUrl: undefined
    }]));
  });

  it('#8 rejects a cleared acquisition date and saves the explicitly corrected date', async () => {
    const update = vi.spyOn(assetApiEnriched, 'updateProperty').mockResolvedValue({ message: 'Saved' });
    render(<PropertyOverview assetId={40} onBack={vi.fn()} />);
    fireEvent.click(await screen.findByRole('button', { name: /Edit Property/i }));
    const date = screen.getByLabelText(/Acquisition date/);
    expect(date).toHaveValue('2026-01-10');
    fireEvent.change(date, { target: { value: '' } });
    fireEvent.submit(date.closest('form')!);
    expect(update).not.toHaveBeenCalled();
    expect(date).toHaveAttribute('aria-invalid', 'true');
    expect(date).toHaveFocus();
    expect(screen.getByRole('alert')).toHaveTextContent('Enter a valid acquisition date.');
    expect(screen.getByRole('dialog', { name: 'Edit property' })).toBeInTheDocument();

    fireEvent.change(date, { target: { value: '2026-02-15' } });
    fireEvent.submit(date.closest('form')!);
    await waitFor(() => expect(update).toHaveBeenCalledWith(40, expect.objectContaining({ acquisitionDate: '2026-02-15' })));
  });

  it('#8 does not prefill today when the stored acquisition date is absent', async () => {
    vi.mocked(assetApiEnriched.getAssetById).mockResolvedValue({ ...asset, acquisitionDate: undefined });
    render(<PropertyOverview assetId={40} onBack={vi.fn()} />);
    fireEvent.click(await screen.findByRole('button', { name: /Edit Property/i }));
    expect(screen.getByLabelText(/Acquisition date/)).toHaveValue('');
  });

  it.each(['Manager', 'SystemAdmin', 'InventoryStaff', 'GeneralStaff'])('#9 exposes an accessible category detail action for %s and returns focus after dismissal', async role => {
    setRole(role);
    render(<App />);
    const categoryButton = await screen.findByRole('button', { name: 'Workstations: open asset details for Thinkpad' });
    expect(categoryButton).toHaveAttribute('type', 'button');
    expect(categoryButton).toHaveAttribute('aria-haspopup', 'dialog');
    expect(categoryButton.tabIndex).toBe(0);
    categoryButton.focus();
    fireEvent.click(categoryButton);
    expect(await screen.findByRole('dialog')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Close asset details' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Close asset details' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(categoryButton).toHaveFocus();
  });

  it('#9 opens the correct asset when two category actions have the same visible text', async () => {
    const secondAsset = { ...asset, id: 41, name: 'Laboratory workstation' };
    vi.mocked(api.get).mockImplementation(async url => ({ data: url.includes('summary') ? {
      totalAssetCount: 2, totalSystemValue: 70000, activeCount: 0,
      inMaintenanceCount: 0, urgentAlertCount: 0, disposedCount: 0
    } : {
      items: [asset, secondAsset], totalCount: 2, pageNumber: 1, pageSize: 20, totalPages: 1
    } }));
    render(<App />);
    fireEvent.click(await screen.findByRole('button', { name: 'Workstations: open asset details for Laboratory workstation' }));
    expect(await screen.findByRole('heading', { name: 'Laboratory workstation' })).toBeInTheDocument();
    await waitFor(() => expect(assetApi.getAssetHistory).toHaveBeenCalledWith(41));
  });
});

describe('December partner QA', () => {
  it('combines inclusive local dates with operator and exports just those entries', async () => {
    setRole('Accountant');
    const entry = { ...maintenanceEvent, assetId: 29, assetName: 'Router, "A"', timestamp: new Date(2026, 10, 20, 23, 59).toISOString() };
    vi.spyOn(assetApiEnriched, 'getAuditLog').mockResolvedValue([entry,
      { ...entry, logId: 2, operatorUsername: 'admin' },
      { ...entry, logId: 3, timestamp: new Date(2026, 10, 21).toISOString() }]);
    render(<AuditLogReport />);
    fireEvent.change(await screen.findByLabelText('From'), { target: { value: '2026-11-20' } });
    fireEvent.change(screen.getByLabelText('Through'), { target: { value: '2026-11-20' } });
    fireEvent.change(screen.getByLabelText('Performed by'), { target: { value: 'qa' } });
    expect(screen.getByRole('status')).toHaveTextContent('1 of 3 entries');
    const create = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:test');
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    fireEvent.click(screen.getByText('Export CSV'));
    const csv = await (create.mock.calls[0][0] as Blob).text();
    expect(csv.split('\r\n')).toHaveLength(2);
    expect(csv).toContain('Router, ""A""');
    expect(csv).not.toContain('admin');
  });

  it('opens the urgent list and submits inventory filters together', async () => {
    vi.mocked(api.get).mockImplementation(async url => ({ data: url.includes('summary') ? {
      totalAssetCount: 1, totalSystemValue: 1, activeCount: 0, inMaintenanceCount: 1,
      urgentAlertCount: 1, urgentAssets: [{ assetId: 29, name: 'Router', reason: 'In Repair Loop', dueUtc: '2026-01-01T00:00:00Z' }]
    } : { items: [asset] } }));
    render(<App />);
    fireEvent.click(await screen.findByRole('button', { name: /Urgent alerts/ }));
    expect(screen.getByText(/#29 Router.*overdue/)).toBeVisible();
    fireEvent.change(screen.getByLabelText('Status'), { target: { value: '3' } });
    fireEvent.change(screen.getByRole('combobox', { name: 'Inventory category' }), { target: { value: 'Workstations' } });
    fireEvent.change(screen.getByLabelText('Search assets by name or category'), { target: { value: 'Think' } });
    fireEvent.click(screen.getByRole('button', { name: 'Search' }));
    await waitFor(() => expect(api.get).toHaveBeenCalledWith('/assets/search', { params: {
      searchTerm: 'Think', categoryTag: 'Workstations', lifecycleState: '3', pageNumber: 1, pageSize: 20
    } }));
  });
});
