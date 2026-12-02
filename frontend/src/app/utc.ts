/** Today's calendar date in UTC, as yyyy-MM-dd. */
export function todayUtc(now: Date = new Date()): string {
  return now.toISOString().slice(0, 10);
}

/** Combines a UTC date (yyyy-MM-dd) and a time (HH:mm) into an ISO UTC timestamp. */
export function toUtcIso(dateUtc: string, timeHHmm: string): string {
  return `${dateUtc}T${timeHHmm}:00Z`;
}

/** Formats an ISO UTC timestamp as HH:mm in UTC (independent of the browser's time zone). */
export function formatUtcTime(isoUtc: string): string {
  const d = new Date(isoUtc);
  return `${String(d.getUTCHours()).padStart(2, '0')}:${String(d.getUTCMinutes()).padStart(2, '0')}`;
}
