import { useMemo, useState } from 'react'
import { api, fmtDateTime } from '../api'
import type { Alarm, AuditEvent } from '../types'

const SEVERITIES = ['All', 'Critical', 'High', 'Medium', 'Low'] as const

function sevColor(s: Alarm['severity']) {
  switch (s) {
    case 'Critical': return '#c8544c'
    case 'High': return '#d0784a'
    case 'Medium': return '#c9a24a'
    default: return '#8a98a6'
  }
}

function stateLabel(a: Alarm) {
  switch (a.state) {
    case 'UnackActive': return 'UNACK'
    case 'AckActive': return 'ACK'
    case 'UnackCleared': return 'RTN UNACK'
    default: return 'NORMAL'
  }
}

export function AlarmPanel({ alarms, compact = false }: { alarms: Alarm[]; compact?: boolean }) {
  const [filter, setFilter] = useState<(typeof SEVERITIES)[number]>('All')
  const [showAll, setShowAll] = useState(false)

  const rows = useMemo(() => {
    let list = alarms.filter((a) => (showAll ? true : a.active || a.needsAck))
    if (filter !== 'All') list = list.filter((a) => a.severity === filter)
    const order = { Critical: 0, High: 1, Medium: 2, Low: 3 }
    return list.sort((a, b) => Number(b.needsAck) - Number(a.needsAck) || order[a.severity] - order[b.severity])
  }, [alarms, filter, showAll])

  const pending = alarms.filter((a) => a.needsAck).length

  return (
    <div className="panel flex flex-col min-h-0 h-full">
      <div className="panel-title">
        <span>Active alarms {pending > 0 && <span className="ml-2 text-[#e08a84] normal-case tracking-normal">{pending} unacknowledged</span>}</span>
        <div className="flex items-center gap-2 normal-case tracking-normal">
          <div className="seg">
            {SEVERITIES.map((s) => (
              <button key={s} className={filter === s ? 'on' : ''} onClick={() => setFilter(s)}>{s}</button>
            ))}
          </div>
          <label className="flex items-center gap-1 text-[11px] text-[#8a98a6] cursor-pointer">
            <input type="checkbox" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} /> all configured
          </label>
          <button className="btn btn-ack" disabled={pending === 0} onClick={() => api.ackAll()}>Ack all</button>
        </div>
      </div>
      <div className="overflow-auto scroll flex-1">
        <table className="hmi">
          <thead>
            <tr>
              <th style={{ width: 130 }}>Time</th>
              <th style={{ width: 80 }}>Tag</th>
              <th style={{ width: 50 }}>Cond</th>
              <th>Message</th>
              {!compact && <th style={{ width: 90 }}>Severity</th>}
              <th style={{ width: 90 }}>Value</th>
              <th style={{ width: 90 }}>State</th>
              <th style={{ width: 70 }}></th>
            </tr>
          </thead>
          <tbody>
            {rows.length === 0 && (
              <tr><td colSpan={8} className="text-center text-[#6b7884] py-6">No alarms for this filter</td></tr>
            )}
            {rows.map((a) => (
              <tr key={a.id} style={{ background: a.needsAck ? 'rgba(200,84,76,0.06)' : undefined }}>
                <td className="mono text-[#aab6c0]">{fmtDateTime(a.raisedAt)}</td>
                <td className="mono">{a.tag}</td>
                <td className="mono" style={{ color: sevColor(a.severity) }}>{a.condition}</td>
                <td>{a.message}</td>
                {!compact && (
                  <td>
                    <span className="inline-flex items-center gap-1">
                      <span className={`led ${a.severity === 'Critical' ? 'led-alarm' : a.severity === 'Low' ? 'led-off' : 'led-warn'} ${a.needsAck && a.severity === 'Critical' ? 'pulse-alarm' : ''}`} style={{ background: sevColor(a.severity) }} />
                      {a.severity}
                    </span>
                  </td>
                )}
                <td className="mono">{a.value.toFixed(a.unit === 'bar' ? 2 : 1)} <span className="text-[#8a98a6]">{a.unit}</span></td>
                <td className={`mono text-[11px] ${a.needsAck ? 'blink-unack' : ''}`} style={{ color: a.active ? sevColor(a.severity) : '#8a98a6' }}>{stateLabel(a)}</td>
                <td>
                  {a.needsAck && <button className="btn btn-ack py-[2px] px-2 text-[11px]" onClick={() => api.ack(a.id)}>Ack</button>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

const TYPE_COLOR: Record<string, string> = {
  ALARM: '#c8544c',
  RTN: '#4f9d69',
  ACK: '#c9a24a',
  CMD: '#5b8fb0',
  SP: '#5b8fb0',
  WRITE: '#5b8fb0',
  MODE: '#9a86b8',
}

export function EventLog({ events }: { events: AuditEvent[] }) {
  return (
    <div className="panel flex flex-col min-h-0 h-full">
      <div className="panel-title"><span>Event audit log</span><span className="normal-case tracking-normal">{events.length} entries</span></div>
      <div className="overflow-auto scroll flex-1">
        <table className="hmi">
          <thead>
            <tr>
              <th style={{ width: 130 }}>Time</th>
              <th style={{ width: 70 }}>Source</th>
              <th style={{ width: 70 }}>Type</th>
              <th>Message</th>
              <th style={{ width: 90 }}>User</th>
            </tr>
          </thead>
          <tbody>
            {events.map((e, i) => (
              <tr key={i}>
                <td className="mono text-[#aab6c0]">{fmtDateTime(e.timestamp)}</td>
                <td className="mono">{e.source}</td>
                <td className="mono text-[11px]" style={{ color: TYPE_COLOR[e.type] ?? '#8a98a6' }}>{e.type}</td>
                <td>{e.message}</td>
                <td className="mono text-[#8a98a6]">{e.user ?? ''}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}
