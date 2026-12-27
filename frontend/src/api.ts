import type { Alarm, AuditEvent, HistorySeries, RegisterRow, Snapshot } from './types'

async function post<T>(url: string, body?: unknown): Promise<T> {
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body ?? {}),
  })
  if (!res.ok) throw new Error((await res.text()) || res.statusText)
  return res.json() as Promise<T>
}

async function get<T>(url: string): Promise<T> {
  const res = await fetch(url)
  if (!res.ok) throw new Error(res.statusText)
  return res.json() as Promise<T>
}

export const api = {
  snapshot: () => get<Snapshot>('/api/snapshot'),
  alarms: () => get<Alarm[]>('/api/alarms'),
  events: (limit = 80) => get<AuditEvent[]>(`/api/events?limit=${limit}`),
  registers: () => get<RegisterRow[]>('/api/registers'),
  historian: (tags: string[], minutes: number) =>
    get<{ series: HistorySeries[] }>(`/api/historian?tags=${tags.join(',')}&minutes=${minutes}&maxPoints=500`),
  pump: (pump: string, run: boolean) => post('/api/commands/pump', { pump, run }),
  valve: (valve: string, position: number) => post('/api/commands/valve', { valve, position }),
  setpoint: (tag: string, value: number) => post('/api/commands/setpoint', { tag, value }),
  mode: (auto: boolean) => post('/api/commands/mode', { auto }),
  duty: (pump: number) => post('/api/commands/duty', { pump }),
  estop: (active: boolean) => post('/api/commands/estop', { active }),
  ack: (id: string) => post(`/api/alarms/${encodeURIComponent(id)}/ack`, { user: 'OPERATOR' }),
  ackAll: () => post<{ acknowledged: number }>('/api/alarms/ack-all', { user: 'OPERATOR' }),
  writeRegister: (offset: number, value: number) => post(`/api/registers/${offset}`, { value, user: 'OPERATOR' }),
  writeCoil: (offset: number, value: boolean) => post(`/api/coils/${offset}`, { value, user: 'OPERATOR' }),
}

export function fmtTime(iso: string | null | undefined) {
  if (!iso) return '--:--:--'
  const d = new Date(iso)
  return d.toLocaleTimeString('en-GB', { hour12: false })
}

export function fmtDateTime(iso: string | null | undefined) {
  if (!iso) return ''
  const d = new Date(iso)
  return d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' }) + ' ' + fmtTime(iso)
}
