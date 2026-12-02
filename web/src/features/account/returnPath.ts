const fallback = '/lessons'

/** Where to send the user after signing in: the page they came from (router state), if it is a path on this site. */
export function returnPath(state: unknown): string {
  const from = (state as { from?: unknown } | null)?.from
  return typeof from === 'string' && from.startsWith('/') && !from.startsWith('//') && !from.startsWith('/\\') && !/^\/(login|register|recover)/.test(from) ? from : fallback
}
