export function auditDate(timestamp: string) {
  // Older API versions returned UTC values without a zone suffix.
  const utcTimestamp = /(?:Z|[+-]\d{2}:?\d{2})$/i.test(timestamp) ? timestamp : `${timestamp}Z`;
  return new Date(utcTimestamp);
}

export function formatAuditTimestamp(timestamp: string) {
  return auditDate(timestamp).toLocaleString();
}

export function auditDay(timestamp: string) {
  const date = auditDate(timestamp);
  return [date.getFullYear(), date.getMonth() + 1, date.getDate()].map(n => String(n).padStart(2, '0')).join('-');
}
