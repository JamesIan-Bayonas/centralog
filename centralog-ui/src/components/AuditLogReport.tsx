import { useEffect, useRef, useState } from 'react';
import { ClipboardList, ShieldAlert } from 'lucide-react';
import { assetApiEnriched, type AuditLogEntryDto } from '../services/api';
import { auditCells, auditCsv } from '../services/auditCsv';
import { auditDay } from '../services/auditTimestamp';
import { useAuth } from '../context/AuthContext';
import './Reports.css';

export const AuditLogReport = () => {
  const { hasClearance } = useAuth();
  const [entries, setEntries] = useState<AuditLogEntryDto[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [assetSearch, setAssetSearch] = useState('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [operator, setOperator] = useState('');
  const assetSearchRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    const loadAuditLog = async () => {
      try {
        setEntries(await assetApiEnriched.getAuditLog());
      } catch (error: any) {
        setErrorMessage(error.message || 'Unable to load the audit log.');
      } finally {
        setIsLoading(false);
      }
    };

    if (hasClearance(['Accountant', 'SystemAdmin'])) {
      loadAuditLog();
    } else {
      setIsLoading(false);
      setErrorMessage('Your account does not have audit-log clearance.');
    }
  }, []);

  if (isLoading) {
    return <div className="report-state" role="status">Loading audit history…</div>;
  }

  if (errorMessage) {
    return (
      <div className="report-state report-error" role="alert">
        <ShieldAlert size={20} aria-hidden="true" /> {errorMessage}
      </div>
    );
  }

  const query = assetSearch.trim().toLowerCase();
  const idQuery = query.replace(/^#/, '');
  const searchById = /^\d+$/.test(idQuery);
  const filtering = Boolean(query || from || to || operator);
  const invalidRange = Boolean(from && to && from > to);
  const matchingEntries = entries.filter(entry => {
    if (operator && entry.operatorUsername !== operator) return false;
    const day = auditDay(entry.timestamp);
    if ((from && day < from) || (to && day > to)) return false;
    return searchById ? String(entry.assetId) === idQuery : entry.assetName.toLowerCase().includes(query);
  });
  const exportCsv = () => {
    const url = URL.createObjectURL(new Blob([auditCsv(matchingEntries)], { type: 'text/csv;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'centralog-audit.csv';
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  };

  return (
    <section className="audit-report" aria-labelledby="audit-report-title">
      <div className="report-header audit-report-header">
        <ClipboardList size={22} className="text-bright" aria-hidden="true" />
        <div>
          <p className="report-eyebrow">ASSET HISTORY</p>
          <h2 id="audit-report-title">Audit log</h2>
          <p>Read-only history of asset changes, custodian handoffs, and room relocations.</p>
        </div>
        <span className="audit-count" role="status">
          {filtering ? `${matchingEntries.length} of ` : ''}{entries.length} {entries.length === 1 ? 'entry' : 'entries'}
        </span>
      </div>

      {entries.length > 0 && (
        <div className="report-filters audit-search no-print" role="search" aria-label="Audit log">
          <div className="report-filter-field">
            <label htmlFor="audit-asset-search">Search by asset name or ID</label>
            <input
              id="audit-asset-search"
              ref={assetSearchRef}
              type="search"
              placeholder="e.g. Printer or #30"
              aria-controls="audit-log-results"
              value={assetSearch}
              onChange={event => setAssetSearch(event.target.value)}
            />
          </div>
          <label className="report-filter-field">From
            <input type="date" value={from} max={to} onChange={e => setFrom(e.target.value)} />
          </label>
          <label className="report-filter-field">Through
            <input type="date" value={to} min={from} onChange={e => setTo(e.target.value)} />
          </label>
          <label className="report-filter-field">Performed by
            <select value={operator} onChange={e => setOperator(e.target.value)}>
              <option value="">All users</option>
              {[...new Set(entries.map(entry => entry.operatorUsername))].sort().map(name => <option key={name}>{name}</option>)}
            </select>
          </label>
          {invalidRange && <span role="alert">The end date must be on or after the start date.</span>}
          <button type="button" className="report-button" disabled={!matchingEntries.length} onClick={exportCsv}>Export CSV</button>
          <button type="button" className="report-button" disabled={!filtering} onClick={() => {
            setFrom(''); setTo(''); setOperator(''); setAssetSearch('');
            assetSearchRef.current?.focus();
          }}>{from || to || operator ? 'Clear filters' : 'Clear search'}</button>
        </div>
      )}

      <div id="audit-log-results" className="report-table-frame" role="region" aria-label="Audit log table" tabIndex={0}>
        <p className="report-scroll-hint no-print">Scroll sideways to see the full audit entry.</p>
        <table className="modern-table ledger-table audit-table">
          <thead>
            <tr>
              <th scope="col">Timestamp</th>
              <th scope="col">Asset</th>
              <th scope="col">What changed</th>
              <th scope="col">Custodian handoff</th>
              <th scope="col">Room relocation</th>
              <th scope="col">Performed by</th>
            </tr>
          </thead>
          <tbody>
            {matchingEntries.length > 0 ? matchingEntries.map((entry) => {
              const [time, , summary, custodian, room, username] = auditCells(entry);
              return (
                <tr key={entry.logId}>
                  <td className="mono">{time}</td>
                  <td><strong>#{entry.assetId}</strong> {entry.assetName}</td>
                  <td>{summary}</td>
                  <td>{custodian}</td>
                  <td>{room}</td>
                  <td>{username}</td>
                </tr>
              );
            }) : (
              <tr><td colSpan={6} className="empty-state-cell">
                {from || to || operator ? 'No audit entries match these filters.' : query ? 'No audit entries match this asset search.' : 'No audited asset changes have been recorded yet.'}
              </td></tr>
            )}
          </tbody>
        </table>
      </div>
    </section>
  );
};
