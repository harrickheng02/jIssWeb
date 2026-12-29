import type { MyReportFilter } from '@/api/clients'

// A receipt is one path segment. Older records may have identifiers other than ObjectIds.
export function isReportId(value: unknown): value is string {
  return typeof value === 'string' && value.length > 0 && value.trim() === value &&
    value !== '.' && value !== '..' && !/[\/\\\u0000-\u001f\u007f]/.test(value)
}

export function myReportsRoute(status: MyReportFilter = 'all', page = 1, report?: string) {
  return {
    name: 'me-reports',
    query: {
      ...(status !== 'all' ? { status } : {}),
      ...(page > 1 ? { page: String(page) } : {}),
      ...(isReportId(report) ? { report } : {}),
    },
  }
}
