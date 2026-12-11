export interface DownloadHeaderFields {
  referer?: string
  ua?: string
  cookie?: string
  ftpUser?: string
  ftpPassword?: string
}

export function downloadHeaders(target: string, fields: DownloadHeaderFields): Record<string, string> | undefined {
  if (/^ftps?:\/\//i.test(target)) return { ftpUser: fields.ftpUser ?? '', ftpPassword: fields.ftpPassword ?? '' }
  const headers: Record<string, string> = {}
  if (fields.referer?.trim()) headers.Referer = fields.referer.trim()
  if (fields.ua?.trim()) headers['User-Agent'] = fields.ua.trim()
  if (fields.cookie?.trim()) headers.Cookie = fields.cookie.trim()
  return Object.keys(headers).length ? headers : undefined
}
