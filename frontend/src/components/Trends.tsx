import { useEffect, useMemo, useState } from 'react'
import { api, fmtTime } from '../api'
import type { Snapshot } from '../types'

interface Pen {
  tag: string
  label: string
  unit: string
  color: string
  min: number
  max: number
}

const PENS: Pen[] = [
  { tag: 'LT-101', label: 'T-101 level', unit: '%', color: '#5b8fb0', min: 0, max: 100 },
  { tag: 'PT-101', label: 'Discharge pressure', unit: 'bar', color: '#c9a24a', min: 0, max: 8 },
  { tag: 'FT-101', label: 'Discharge flow', unit: 'm3/h', color: '#4f9d69', min: 0, max: 120 },
  { tag: 'TT-101', label: 'Tank temperature', unit: '°C', color: '#c8544c', min: 15, max: 40 },
  { tag: 'P-101.SPD', label: 'P-101 speed', unit: 'rpm', color: '#9a86b8', min: 0, max: 3000 },
  { tag: 'P-102.SPD', label: 'P-102 speed', unit: 'rpm', color: '#7f9c8a', min: 0, max: 3000 },
  { tag: 'MV-201', label: 'MV-201 position', unit: '%', color: '#b08a6a', min: 0, max: 100 },
  { tag: 'MV-202', label: 'MV-202 position', unit: '%', color: '#6f8f9f', min: 0, max: 100 },
]

type Point = { t: number; v: number }

interface Props {
  snap: Snapshot | null
  live: Record<string, Point[]>
}

const RANGES = [
  { label: 'Live 3 min', minutes: 3, live: true },
  { label: '15 min', minutes: 15, live: false },
  { label: '1 h', minutes: 60, live: false },
  { label: '6 h', minutes: 360, live: false },
]

export function Trends({ snap, live }: Props) {
  const [selected, setSelected] = useState<string[]>(['LT-101', 'PT-101', 'FT-101', 'TT-101'])
  const [range, setRange] = useState(RANGES[0])
  const [history, setHistory] = useState<Record<string, Point[]>>({})
  const [hover, setHover] = useState<number | null>(null)

  useEffect(() => {
    if (range.live) return
    let cancelled = false
    const load = () =>
      api.historian(PENS.map((p) => p.tag), range.minutes).then((res) => {
        if (cancelled) return
        const next: Record<string, Point[]> = {}
        for (const s of res.series) next[s.tag] = s.points.map((p) => ({ t: new Date(p.timestamp + (p.timestamp.endsWith('Z') ? '' : 'Z')).getTime(), v: p.value }))
        setHistory(next)
      })
    load()
    const id = setInterval(load, 5000)
    return () => { cancelled = true; clearInterval(id) }
  }, [range])

  const data = range.live ? live : history
  const pens = PENS.filter((p) => selected.includes(p.tag))

  const W = 1000, H = 470
  const left = 56, right = 20, top = 16, bottom = 34
  const plotW = W - left - right
  const plotH = H - top - bottom

  const { tMin, tMax } = useMemo(() => {
    const now = Date.now()
    if (range.live) return { tMin: now - range.minutes * 60000, tMax: now }
    let max = 0
    for (const tag of Object.keys(data)) for (const p of data[tag]) max = Math.max(max, p.t)
    if (!max) max = now
    return { tMin: max - range.minutes * 60000, tMax: max }
  }, [data, range, snap?.timestamp])

  const x = (t: number) => left + ((t - tMin) / (tMax - tMin)) * plotW
  const y = (v: number) => top + (1 - v / 100) * plotH

  const path = (pen: Pen) => {
    const pts = (data[pen.tag] ?? []).filter((p) => p.t >= tMin - 2000)
    if (pts.length === 0) return ''
    return pts
      .map((p, i) => {
        const norm = ((p.v - pen.min) / (pen.max - pen.min)) * 100
        return `${i === 0 ? 'M' : 'L'} ${x(p.t).toFixed(1)} ${y(Math.max(0, Math.min(100, norm))).toFixed(1)}`
      })
      .join(' ')
  }

  const toggle = (tag: string) =>
    setSelected((s) => (s.includes(tag) ? s.filter((t) => t !== tag) : [...s, tag]))

  const hoverT = hover == null ? null : tMin + ((hover - left) / plotW) * (tMax - tMin)
  const valueAt = (tag: string, t: number) => {
    const pts = data[tag] ?? []
    let best: Point | null = null
    for (const p of pts) if (!best || Math.abs(p.t - t) < Math.abs(best.t - t)) best = p
    return best?.v
  }

  return (
    <div className="panel flex flex-col h-full min-h-0">
      <div className="panel-title">
        <span>Trend — process values</span>
        <div className="flex items-center gap-3 normal-case tracking-normal">
          <div className="seg">
            {RANGES.map((r) => (
              <button key={r.label} className={range.label === r.label ? 'on' : ''} onClick={() => setRange(r)}>{r.label}</button>
            ))}
          </div>
        </div>
      </div>
      <div className="flex flex-wrap gap-2 px-3 py-2 border-b border-[#222d37]">
        {PENS.map((p) => {
          const on = selected.includes(p.tag)
          const cur = snap?.trendTags[p.tag]
          return (
            <button
              key={p.tag}
              onClick={() => toggle(p.tag)}
              className="flex items-center gap-2 px-2 py-[3px] rounded-sm border text-[11.5px] transition-colors"
              style={{ borderColor: on ? p.color : '#2b3844', background: on ? '#1b252e' : 'transparent', color: on ? '#e3ebf1' : '#6b7884' }}
            >
              <span className="inline-block w-[14px] h-[3px]" style={{ background: on ? p.color : '#3b4a57' }} />
              <span>{p.tag}</span>
              <span className="mono">{cur == null ? '--' : cur.toFixed(p.unit === 'rpm' ? 0 : p.unit === 'bar' ? 2 : 1)}</span>
              <span className="text-[#8a98a6]">{p.unit}</span>
            </button>
          )
        })}
      </div>
      <div className="flex-1 min-h-0 p-2">
        <svg
          viewBox={`0 0 ${W} ${H}`}
          className="w-full h-full"
          preserveAspectRatio="none"
          onMouseMove={(e) => {
            const rect = e.currentTarget.getBoundingClientRect()
            const px = ((e.clientX - rect.left) / rect.width) * W
            setHover(px >= left && px <= W - right ? px : null)
          }}
          onMouseLeave={() => setHover(null)}
        >
          <rect x={left} y={top} width={plotW} height={plotH} fill="#111820" stroke="#2b3844" />
          {[0, 20, 40, 60, 80, 100].map((g) => (
            <g key={g}>
              <line x1={left} x2={W - right} y1={y(g)} y2={y(g)} stroke="#1f2a34" />
              <text x={left - 8} y={y(g) + 4} textAnchor="end" fontSize={11} fill="#6b7884" fontFamily="IBM Plex Mono">{g}%</text>
            </g>
          ))}
          {Array.from({ length: 7 }).map((_, i) => {
            const t = tMin + ((tMax - tMin) * i) / 6
            const px = x(t)
            return (
              <g key={i}>
                <line x1={px} x2={px} y1={top} y2={top + plotH} stroke="#1f2a34" />
                <text x={px} y={H - 12} textAnchor="middle" fontSize={11} fill="#6b7884" fontFamily="IBM Plex Mono">
                  {new Date(t).toLocaleTimeString('en-GB', { hour12: false })}
                </text>
              </g>
            )
          })}
          {pens.map((pen) => (
            <path key={pen.tag} d={path(pen)} fill="none" stroke={pen.color} strokeWidth={1.8} vectorEffect="non-scaling-stroke" />
          ))}
          {hover != null && hoverT != null && (
            <g>
              <line x1={hover} x2={hover} y1={top} y2={top + plotH} stroke="#8a98a6" strokeDasharray="3 3" />
              <g transform={`translate(${Math.min(hover + 8, W - 210)} ${top + 8})`}>
                <rect width={190} height={20 + pens.length * 16} fill="#0f151b" stroke="#33424f" opacity={0.95} />
                <text x={8} y={14} fontSize={11} fill="#8a98a6" fontFamily="IBM Plex Mono">{fmtTime(new Date(hoverT).toISOString())}</text>
                {pens.map((pen, i) => {
                  const v = valueAt(pen.tag, hoverT)
                  return (
                    <text key={pen.tag} x={8} y={30 + i * 16} fontSize={11} fill={pen.color} fontFamily="IBM Plex Mono">
                      {pen.tag}: {v == null ? '--' : v.toFixed(pen.unit === 'rpm' ? 0 : 2)} {pen.unit}
                    </text>
                  )
                })}
              </g>
            </g>
          )}
          <text transform={`translate(14 ${top + plotH / 2}) rotate(-90)`} textAnchor="middle" fontSize={11} fill="#6b7884">% of range</text>
        </svg>
      </div>
      <div className="px-3 py-[6px] border-t border-[#222d37] text-[11px] text-[#6b7884] flex justify-between">
        <span>{range.live ? 'Live rolling window, 500 ms updates from SignalR' : `Historian query, last ${range.label}, 1 s samples`}</span>
        <span>Each pen scaled to its own range</span>
      </div>
    </div>
  )
}
