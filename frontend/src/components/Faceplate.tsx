import { useEffect, useState } from 'react'
import { api } from '../api'
import type { Snapshot } from '../types'
import type { Selection } from './Mimic'

interface Props {
  selection: Selection
  snap: Snapshot
  onClose: () => void
}

function Row({ label, value, unit }: { label: string; value: string; unit?: string }) {
  return (
    <div className="flex items-baseline justify-between py-[5px] border-b border-[#222d37]">
      <span className="text-[#8a98a6] text-[12px]">{label}</span>
      <span className="mono text-[13px] text-[#e3ebf1]">{value}{unit && <span className="text-[#8a98a6] text-[11px] ml-1">{unit}</span>}</span>
    </div>
  )
}

function SetpointEditor({ label, tag, current, min, max, step, unit, disabled }: { label: string; tag: string; current: number; min: number; max: number; step: number; unit: string; disabled?: boolean }) {
  const [value, setValue] = useState(current)
  const [dirty, setDirty] = useState(false)
  const [sent, setSent] = useState(false)

  useEffect(() => {
    if (!dirty) setValue(current)
  }, [current, dirty])

  const apply = async () => {
    await api.setpoint(tag, value)
    setDirty(false)
    setSent(true)
    setTimeout(() => setSent(false), 1200)
  }

  return (
    <div className="mt-3">
      <div className="flex justify-between text-[12px] mb-1">
        <span className="text-[#8a98a6]">{label}</span>
        <span className="mono text-[#c9d3db]">{min} – {max} {unit}</span>
      </div>
      <div className="flex gap-2 items-center">
        <input
          type="range" min={min} max={max} step={step} value={value} disabled={disabled}
          onChange={(e) => { setValue(Number(e.target.value)); setDirty(true) }}
          className="flex-1"
        />
        <input
          type="number" min={min} max={max} step={step} value={value} disabled={disabled}
          onChange={(e) => { setValue(Number(e.target.value)); setDirty(true) }}
          className="w-[78px]"
        />
        <button className={`btn ${dirty ? 'btn-run' : ''}`} onClick={apply} disabled={disabled || !dirty}>
          {sent ? 'Sent' : 'Write'}
        </button>
      </div>
      {disabled && <div className="text-[11px] text-[#c9a24a] mt-1">Controller is in AUTO, switch to MANUAL to set this value.</div>}
    </div>
  )
}

export function Faceplate({ selection, snap, onClose }: Props) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  if (!selection) return null

  const pump = selection.kind === 'pump' ? snap.pumps.find((p) => p.tag === selection.tag) : undefined
  const valve = selection.kind === 'valve' ? snap.valves.find((v) => v.tag === selection.tag) : undefined

  const title = selection.kind === 'pump' ? 'Pump faceplate' : selection.kind === 'valve' ? 'Motorized valve faceplate' : 'Tank overview'

  return (
    <>
      <div className="drawer-backdrop" onClick={onClose} />
      <aside className="drawer">
        <div className="panel-title">
          <span>{title}</span>
          <button className="text-[#8a98a6] hover:text-white text-[16px] leading-none" onClick={onClose} aria-label="Close">×</button>
        </div>
        <div className="p-4 overflow-auto scroll flex-1">
          <div className="flex items-center justify-between">
            <div className="text-[22px] font-semibold tracking-wide">{selection.tag}</div>
            {pump && (
              <span className={`px-2 py-[2px] text-[11px] rounded-sm border ${pump.running ? 'border-[#3d7553] text-[#9fd3b0] bg-[#1f3328]' : 'border-[#3b4a57] text-[#aab6c0] bg-[#222b33]'}`}>
                {pump.fault ? 'FAULT' : pump.running ? 'RUNNING' : 'STOPPED'}
              </span>
            )}
          </div>

          {pump && (
            <>
              <div className="mt-3">
                <Row label="Motor speed" value={pump.speed.toFixed(0)} unit="rpm" />
                <Row label="Speed setpoint" value={pump.speedSp.toFixed(0)} unit="rpm" />
                <Row label="Motor current" value={pump.current.toFixed(1)} unit="A" />
                <Row label="Running hours" value={pump.hours.toFixed(0)} unit="h" />
                <Row label="Role" value={pump.duty ? 'Duty' : 'Standby'} />
                <Row label="Discharge pressure" value={snap.dischargePressure.toFixed(2)} unit="bar" />
              </div>
              <div className="flex gap-2 mt-4">
                <button className="btn btn-run flex-1" disabled={pump.running || snap.eStop} onClick={() => api.pump(pump.tag, true)}>Start</button>
                <button className="btn btn-stop flex-1" disabled={!pump.running} onClick={() => api.pump(pump.tag, false)}>Stop</button>
                <button className="btn flex-1" onClick={() => api.duty(pump.tag === 'P-101' ? 1 : 2)} disabled={pump.duty}>Set duty</button>
              </div>
              <SetpointEditor
                label="Manual speed setpoint"
                tag={`${pump.tag}.SPD_SP`}
                current={pump.speedSp}
                min={0} max={2950} step={10} unit="rpm"
                disabled={snap.autoMode}
              />
            </>
          )}

          {valve && (
            <>
              <div className="mt-3">
                <Row label="Position feedback" value={valve.position.toFixed(1)} unit="%" />
                <Row label="Position setpoint" value={valve.setpoint.toFixed(1)} unit="%" />
                <Row label="Open limit switch" value={valve.openLimit ? 'ON' : 'OFF'} />
                <Row label="Closed limit switch" value={valve.closedLimit ? 'ON' : 'OFF'} />
              </div>
              <div className="mt-4 h-[10px] bg-[#0f151b] border border-[#2b3844] rounded-sm overflow-hidden">
                <div className="h-full bg-[#5b8fb0]" style={{ width: `${valve.position}%`, transition: 'width 500ms ease' }} />
              </div>
              <SetpointEditor
                label="Position setpoint"
                tag={`${valve.tag}.SP`}
                current={valve.setpoint}
                min={0} max={100} step={1} unit="%"
                disabled={snap.autoMode && valve.tag === 'MV-201'}
              />
            </>
          )}

          {selection.kind === 'tank' && (
            <>
              <div className="mt-3">
                <Row label="Level" value={snap.level.toFixed(1)} unit="%" />
                <Row label="Stored volume" value={snap.tankVolume.toFixed(1)} unit="m3" />
                <Row label="Capacity" value="50.0" unit="m3" />
                <Row label="Inlet flow" value={snap.inflow.toFixed(1)} unit="m3/h" />
                <Row label="Outlet flow" value={snap.flow.toFixed(1)} unit="m3/h" />
                <Row label="Temperature" value={snap.temperature.toFixed(1)} unit="°C" />
              </div>
              <SetpointEditor label="Level setpoint" tag="LT-101.SP" current={snap.levelSp} min={10} max={90} step={0.5} unit="%" />
            </>
          )}
        </div>
      </aside>
    </>
  )
}
