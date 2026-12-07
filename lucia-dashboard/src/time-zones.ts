/** IANA zones this browser knows, for time zone pickers. Empty when the browser can't list them. */
export const TIME_ZONES: string[] = typeof Intl.supportedValuesOf === 'function'
  ? Intl.supportedValuesOf('timeZone')
  : []

/** True for a zone this browser knows, or any well-formed name when it can't list zones. The appliance checks again. */
export function isKnownTimeZone(zone: string): boolean {
  if (zone === 'UTC' || zone === 'Etc/UTC') return true
  if (TIME_ZONES.length > 0) return TIME_ZONES.includes(zone)
  return /^[A-Za-z0-9_+-]+(?:\/[A-Za-z0-9_+-]+)*$/.test(zone)
}

export function browserTimeZone(): string {
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone
  return zone && isKnownTimeZone(zone) ? zone : 'Etc/UTC'
}
