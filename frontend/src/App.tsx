import { useCallback, useEffect, useRef, useState } from 'react'
import * as signalR from '@microsoft/signalr'
import { api } from './api'
import type { Alarm, AuditEvent, RegisterRow, Snapshot } from './types'
import { Faceplate } from './components/Faceplate'
import { Mimic, type Selection } from './components/Mimic'
import { Trends } from './components/Trends'
import { AlarmPanel, EventLog } from './components/Alarms'
import { RegisterInspector } from './components/Registers'

type View = 'mimic' | 'trends' | 'alarms' | 'registers'

const VIEWS: { id: View; label: string }[] = [
  { id: 'mimic', label: 'Process Mimic' },
  { id: 'trends', label: 'Trends' },
  { id: 'alarms', label: 'Alarms & Events' },
  { id: 'registers', label: 'Modbus Registers' },
]

function useClock() {
  const [now, setNow] = useState(new Date())
  useEffect(() => {
    const id = setInterval(() => setNow(new Date()), 1000)
    return () => clearInterval(id)
  }, [])
  return now
}

function Kpi({ label, value, unit, sub, tone }: { label: string; value: string; unit: string; sub?: string; tone?: 'warn' | 'alarm' }) {
  const color = tone === 'alarm' ? '#e08a84' : tone === 'warn' ? '#e0c27a' : '#e6edf2'
  return (
    <div className="px-3 py-2 border-r border-[#222d37] last:border-r-0 min-w-[150px]">
      <div className="text-[10.5px] uppercase tracking-[0.08em] text-[#8a98a6]">{label}</div>
      <div className="mono text-[20px] leading-tight" style={{ color }}>{value}<span className="text-[11px] text-[#8a98a6] ml-1">{unit}</span></div>
      {sub && <div className="text-[11px] text-[#6b7884] mono">{sub}</div>}
    </div>
  )
}

function SidePanel({ snap }: { snap: Snapshot }) {
  const [levelSp, setLevelSp] = useState(snap.levelSp)
  const [pressSp, setPressSp] = useState(snap.pressureSp)
  const [editL, setEditL] = useState(false)
  const [editP, setEditP] = useState(false)

  useEffect(() => { if (!editL) setLevelSp(snap.levelSp) }, [snap.levelSp, editL])
  useEffect(() => { if (!editP) setPressSp(snap.pressureSp) }, [snap.pressureSp, editP])

  return (
    <div className="flex flex-col gap-3 w-[300px] shrink-0">
      <div className="panel">
        <div className="panel-title"><span>Controller</span><span className="mono normal-case tracking-normal">scan {snap.scanTimeMs} ms</span></div>
        <div className="p-3">
          <div className="flex items-center justify-between">
            <span className="text-[#8a98a6]">Mode</span>
            <div className="seg">
              <button className={snap.autoMode ? 'on' : ''} onClick={() => api.mode(true)}>AUTO</button>
              <button className={!snap.autoMode ? 'on' : ''} onClick={() => api.mode(false)}>MANUAL</button>
            </div>
          </div>

          <div className="mt-3">
            <div className="flex justify-between text-[12px]"><span className="text-[#8a98a6]">Level setpoint LT-101</span><span className="mono">{snap.levelSp.toFixed(1)} %</span></div>
            <div className="flex gap-2 mt-1">
              <input type="number" step={0.5} min={10} max={90} value={levelSp} onChange={(e) => { setLevelSp(Number(e.target.value)); setEditL(true) }} className="flex-1" />
              <button className={`btn ${editL ? 'btn-run' : ''}`} disabled={!editL} onClick={async () => { await api.setpoint('LT-101.SP', levelSp); setEditL(false) }}>Write</button>
            </div>
          </div>

          <div className="mt-3">
            <div className="flex justify-between text-[12px]"><span className="text-[#8a98a6]">Pressure setpoint PT-101</span><span className="mono">{snap.pressureSp.toFixed(2)} bar</span></div>
            <div className="flex gap-2 mt-1">
              <input type="number" step={0.1} min={1.5} max={7} value={pressSp} onChange={(e) => { setPressSp(Number(e.target.value)); setEditP(true) }} className="flex-1" />
              <button className={`btn ${editP ? 'btn-run' : ''}`} disabled={!editP} onClick={async () => { await api.setpoint('PT-101.SP', pressSp); setEditP(false) }}>Write</button>
            </div>
          </div>

          <div className="mt-4">
            <button
              className={`w-full py-2 rounded-sm border text-[12px] tracking-wider font-semibold transition-colors ${snap.eStop ? 'border-[#c8544c] bg-[#5a2622] text-white pulse-alarm' : 'border-[#7a3f3b] bg-[#3d2422] text-[#f0c4c1] hover:bg-[#4d2c29]'}`}
              onClick={() => api.estop(!snap.eStop)}
            >
              {snap.eStop ? 'E-STOP ACTIVE — CLICK TO RESET' : 'EMERGENCY STOP'}
            </button>
          </div>
        </div>
      </div>

      <div className="panel">
        <div className="panel-title"><span>Pumps</span></div>
        <table className="hmi">
          <thead><tr><th>Pump</th><th>State</th><th>rpm</th><th>A</th><th></th></tr></thead>
          <tbody>
            {snap.pumps.map((p) => (
              <tr key={p.tag}>
                <td className="mono">{p.tag}<div className="text-[10px] text-[#6b7884]">{p.duty ? 'DUTY' : 'STANDBY'}</div></td>
                <td><span className="inline-flex items-center gap-1"><span className={`led ${p.fault ? 'led-alarm' : p.running ? 'led-on' : 'led-off'}`} />{p.running ? 'RUN' : 'STOP'}</span></td>
                <td className="mono">{p.speed.toFixed(0)}</td>
                <td className="mono">{p.current.toFixed(1)}</td>
                <td>
                  {p.running
                    ? <button className="btn btn-stop py-[1px] px-2 text-[11px]" onClick={() => api.pump(p.tag, false)}>Stop</button>
                    : <button className="btn btn-run py-[1px] px-2 text-[11px]" disabled={snap.eStop} onClick={() => api.pump(p.tag, true)}>Start</button>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <div className="panel flex-1">
        <div className="panel-title"><span>Communication channels</span></div>
        <div className="p-3 flex flex-col gap-2">
          {snap.channels.map((c) => (
            <div key={c.name} className="flex items-center justify-between border border-[#222d37] rounded-sm px-2 py-[6px] bg-[#131a21]">
              <div className="flex items-center gap-2">
                <span className={`led ${c.state === 'Online' ? 'led-on' : c.state === 'Connecting' ? 'led-warn' : 'led-alarm'}`} />
                <div>
                  <div className="mono text-[12px]">{c.name} <span className="text-[#8a98a6]">{c.protocol}</span></div>
                  <div className="text-[10.5px] text-[#6b7884] mono">{c.endpoint} · {c.role}</div>
                </div>
              </div>
              <div className="text-right">
                <div className={`text-[11px] ${c.active ? 'text-[#9fd3b0]' : 'text-[#8a98a6]'}`}>{c.active ? 'ACTIVE' : c.state === 'Online' ? 'STANDBY' : c.state.toUpperCase()}</div>
                <div className="text-[10.5px] text-[#6b7884] mono">{c.polls} polls · {c.errors} err</div>
              </div>
            </div>
          ))}
        </div>
      </div>
    </div>
  )
}

export default function App() {
  const initial = (location.hash.replace('#', '') as View) || 'mimic'
  const [view, setView] = useState<View>(VIEWS.some((v) => v.id === initial) ? initial : 'mimic')
  const [snap, setSnap] = useState<Snapshot | null>(null)
  const [connected, setConnected] = useState(false)
  const [alarms, setAlarms] = useState<Alarm[]>([])
  const [events, setEvents] = useState<AuditEvent[]>([])
  const [registers, setRegisters] = useState<RegisterRow[]>([])
  const [selection, setSelection] = useState<Selection>(null)
  const live = useRef<Record<string, { t: number; v: number }[]>>({})
  const [, force] = useState(0)
  const now = useClock()

  useEffect(() => {
    location.hash = view
  }, [view])

  useEffect(() => {
    const conn = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/telemetry')
      .withAutomaticReconnect()
      .build()

    conn.on('telemetry', (s: Snapshot) => {
      setSnap(s)
      const t = Date.now()
      for (const [tag, v] of Object.entries(s.trendTags)) {
        const arr = (live.current[tag] ??= [])
        arr.push({ t, v })
        while (arr.length && arr[0].t < t - 3 * 60000 - 5000) arr.shift()
      }
      force((n) => n + 1)
    })
    conn.onreconnecting(() => setConnected(false))
    conn.onreconnected(() => setConnected(true))
    conn.onclose(() => setConnected(false))
    conn.start().then(() => setConnected(true)).catch(() => setConnected(false))
    return () => { conn.stop() }
  }, [])

  // Seed the live trend buffers from the historian so the chart is not empty after a page reload.
  useEffect(() => {
    const tags = ['LT-101', 'PT-101', 'FT-101', 'TT-101', 'PT-102', 'P-101.SPD', 'P-102.SPD', 'MV-201', 'MV-202']
    api.historian(tags, 4).then((res) => {
      for (const serie of res.series) {
        const hist = serie.points.map((pt) => ({
          t: new Date(pt.timestamp.endsWith('Z') ? pt.timestamp : pt.timestamp + 'Z').getTime(),
          v: pt.value,
        }))
        const existing = live.current[serie.tag] ?? []
        const firstLive = existing.length ? existing[0].t : Infinity
        live.current[serie.tag] = hist.filter((pt) => pt.t < firstLive).concat(existing)
      }
      force((n) => n + 1)
    }).catch(() => {})
  }, [])

  useEffect(() => {
    const load = () => {
      api.alarms().then(setAlarms).catch(() => {})
      api.events(120).then(setEvents).catch(() => {})
      if (view === 'registers') api.registers().then(setRegisters).catch(() => {})
    }
    load()
    const id = setInterval(load, 1000)
    return () => clearInterval(id)
  }, [view])

  const closeDrawer = useCallback(() => setSelection(null), [])

  const latest = alarms
    .filter((a) => a.active || a.needsAck)
    .sort((a, b) => (b.raisedAt ?? '').localeCompare(a.raisedAt ?? ''))[0]

  const bannerClass = !latest ? 'banner-ok' : latest.severity === 'Critical' || latest.severity === 'High' ? 'banner-alarm' : 'banner-warn'

  return (
    <div className="h-full flex flex-col">
      <header className="flex items-stretch h-[46px] bg-[#141b22] border-b border-[#2b3844] shrink-0">
        <div className="flex items-center gap-3 px-4 border-r border-[#2b3844]">
          <svg width="22" height="22" viewBox="0 0 24 24"><rect x="2" y="2" width="20" height="20" rx="2" fill="none" stroke="#5b8fb0" strokeWidth="1.6" /><path d="M6 16 L10 9 L13 13 L18 6" fill="none" stroke="#4f9d69" strokeWidth="1.8" /></svg>
          <div>
            <div className="text-[13px] font-semibold tracking-wide leading-tight">Water Transfer Station 4</div>
            <div className="text-[10.5px] text-[#8a98a6] leading-tight">SCADA / HMI · PLC-04</div>
          </div>
        </div>
        <nav className="flex items-stretch">
          {VIEWS.map((v) => (
            <button key={v.id} className={`tab ${view === v.id ? 'active' : ''}`} onClick={() => setView(v.id)}>
              {v.label}
              {v.id === 'alarms' && snap && snap.unackAlarms > 0 && (
                <span className="ml-2 inline-block px-[5px] rounded-sm bg-[#c8544c] text-white text-[10px] pulse-alarm">{snap.unackAlarms}</span>
              )}
            </button>
          ))}
        </nav>
        <div className="ml-auto flex items-center gap-4 px-4 text-[12px]">
          <span className="flex items-center gap-2"><span className={`led ${connected ? 'led-on' : 'led-alarm'}`} />{connected ? 'HMI online' : 'HMI offline'}</span>
          <span className="text-[#8a98a6]">Mode <span className={`mono ${snap?.autoMode ? 'text-[#9fd3b0]' : 'text-[#e0c27a]'}`}>{snap ? (snap.autoMode ? 'AUTO' : 'MANUAL') : '--'}</span></span>
          <span className="mono text-[#c9d3db]">{now.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })} {now.toLocaleTimeString('en-GB', { hour12: false })}</span>
        </div>
      </header>

      <div className={`flex items-center gap-3 px-4 h-[30px] text-[12px] shrink-0 ${bannerClass}`}>
        {latest ? (
          <>
            <span className={`led ${latest.severity === 'Critical' || latest.severity === 'High' ? 'led-alarm' : 'led-warn'} ${latest.needsAck ? 'pulse-alarm' : ''}`} />
            <span className="mono">{latest.tag} {latest.condition}</span>
            <span>{latest.message}</span>
            <span className="text-[#aab6c0] mono">{latest.value.toFixed(1)} {latest.unit}</span>
            <span className="ml-auto text-[#aab6c0]">{snap?.activeAlarms ?? 0} active · {snap?.unackAlarms ?? 0} unacknowledged</span>
            {latest.needsAck && <button className="btn btn-ack py-[1px] px-2 text-[11px]" onClick={() => api.ack(latest.id)}>Ack</button>}
          </>
        ) : (
          <>
            <span className="led led-on" />
            <span>No active alarms</span>
          </>
        )}
      </div>

      <main className="flex-1 min-h-0 p-3">
        {!snap ? (
          <div className="h-full flex items-center justify-center text-[#8a98a6]">Waiting for telemetry…</div>
        ) : (
          <div key={view} className="view-enter h-full min-h-0">
            {view === 'mimic' && (
              <div className="flex gap-3 h-full min-h-0">
                <div className="flex flex-col gap-3 flex-1 min-w-0">
                  <div className="panel flex shrink-0">
                    <Kpi label="Tank level LT-101" value={snap.level.toFixed(1)} unit="%" sub={`SP ${snap.levelSp.toFixed(1)} %`} tone={snap.level > 85 || snap.level < 25 ? 'warn' : undefined} />
                    <Kpi label="Discharge PT-101" value={snap.dischargePressure.toFixed(2)} unit="bar" sub={`SP ${snap.pressureSp.toFixed(2)} bar`} />
                    <Kpi label="Flow FT-101" value={snap.flow.toFixed(1)} unit="m3/h" sub={`inlet ${snap.inflow.toFixed(1)} m3/h`} />
                    <Kpi label="Temperature TT-101" value={snap.temperature.toFixed(1)} unit="°C" tone={snap.temperature >= 32 ? 'warn' : undefined} />
                    <Kpi label="Suction PT-102" value={snap.suctionPressure.toFixed(2)} unit="bar" />
                    <Kpi label="Active channel" value={snap.activeChannel || '--'} unit="" sub={snap.channels.find((c) => c.active)?.protocol} />
                  </div>
                  <div className="panel flex-1 min-h-0 flex flex-col">
                    <div className="panel-title"><span>P&amp;ID — pumping and storage</span><span className="normal-case tracking-normal mono">{new Date(snap.timestamp).toLocaleTimeString('en-GB', { hour12: false })}</span></div>
                    <div className="flex-1 min-h-0">
                      <Mimic snap={snap} selection={selection} onSelect={setSelection} />
                    </div>
                  </div>
                </div>
                <SidePanel snap={snap} />
              </div>
            )}

            {view === 'trends' && (
              <div className="grid grid-rows-[1fr_250px] gap-3 h-full min-h-0">
                <Trends snap={snap} live={live.current} />
                <AlarmPanel alarms={alarms} compact />
              </div>
            )}

            {view === 'alarms' && (
              <div className="grid grid-cols-[1.25fr_1fr] gap-3 h-full min-h-0">
                <AlarmPanel alarms={alarms} />
                <EventLog events={events} />
              </div>
            )}

            {view === 'registers' && <RegisterInspector rows={registers} />}
          </div>
        )}
      </main>

      <footer className="h-[24px] shrink-0 flex items-center gap-5 px-4 border-t border-[#2b3844] bg-[#141b22] text-[11px] text-[#8a98a6] mono">
        <span>PLC scan {snap?.scanTimeMs ?? '--'} ms</span>
        <span>Modbus TCP :1502</span>
        <span>Modbus UDP :1503</span>
        <span>Unit 1</span>
        <span className="ml-auto">Operator: OPERATOR</span>
      </footer>

      <Faceplate selection={selection} snap={snap!} onClose={closeDrawer} />
    </div>
  )
}
