import type { AuditLogEntryDto } from './api'
import { formatAuditTimestamp } from './auditTimestamp'

export function auditCells(entry: AuditLogEntryDto) {
  return [
    formatAuditTimestamp(entry.timestamp), '#' + entry.assetId + ' ' + entry.assetName, entry.changeSummary,
    entry.oldCustodianId === entry.newCustodianId ? '—' : entry.oldCustodianName + ' → ' + entry.newCustodianName,
    entry.oldRoomId === entry.newRoomId ? '—' : entry.oldRoomName + ' → ' + entry.newRoomName,
    entry.operatorUsername,
  ]
}

export function auditCsv(entries: AuditLogEntryDto[]) {
  const header = ['Timestamp', 'Asset', 'What changed', 'Custodian handoff', 'Room relocation', 'Performed by']
  const quote = (cell: string) => {
    const safe = /^\s*[=+@-]/.test(cell) ? "'" + cell : cell
    return '"' + safe.replaceAll('"', '""') + '"'
  }
  return '\ufeff' + [header, ...entries.map(auditCells)].map(row => row.map(quote).join(',')).join('\r\n')
}
