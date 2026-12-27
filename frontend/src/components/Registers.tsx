import { useMemo, useState } from 'react'
import { api } from '../api'
import type { RegisterRow } from '../types'

const AREAS = ['All', 'Holding Register', 'Input Register', 'Coil', 'Discrete Input']

export function RegisterInspector({ rows }: { rows: RegisterRow[] }) {
  const [area, setArea] = useState('All')
  const [query, setQuery] = useState('')
  const [editing, setEditing] = useState<string | null>(null)
  const [draft, setDraft] = useState('')
  const [flash, setFlash] = useState<Record<string, number>>({})
  const [prev, setPrev] = useState<Record<string, number>>({})

  // highlight cells whose raw value changed since the last poll
  useMemo(() => {
    const next: Record<string, number> = {}
    const changed: Record<string, number> = {}
    for (const r of rows) {
      const key = r.area + r.address
      next[key] = r.raw
      if (prev[key] !== undefined && prev[key] !== r.raw) changed[key] = Date.now()
    }
    if (Object.keys(changed).length) setFlash((f) => ({ ...f, ...changed }))
    setPrev(next)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [rows])

  const filtered = rows.filter((r) => (area === 'All' || r.area === area) &&
    (query === '' || (r.tag + ' ' + r.description + ' ' + r.address).toLowerCase().includes(query.toLowerCase())))

  const write = async (r: RegisterRow) => {
    if (r.area === 'Coil') await api.writeCoil(r.offset, draft === '1' || draft.toLowerCase() === 'on' || draft.toLowerCase() === 'true')
    else await api.writeRegister(r.offset, Number(draft))
    setEditing(null)
  }

  const counts = AREAS.slice(1).map((a) => ({ a, n: rows.filter((r) => r.area === a).length }))

  return (
    <div className="panel flex flex-col min-h-0 h-full">
      <div className="panel-title">
        <span>Modbus register &amp; coil inspector — unit id 1</span>
        <div className="flex items-center gap-3 normal-case tracking-normal">
          <span className="text-[11px] text-[#6b7884]">{counts.map((c) => `${c.a}: ${c.n}`).join('   ·   ')}</span>
          <input type="text" placeholder="Filter tag or address" value={query} onChange={(e) => setQuery(e.target.value)} className="w-[180px]" />
          <div className="seg">
            {AREAS.map((a) => <button key={a} className={area === a ? 'on' : ''} onClick={() => setArea(a)}>{a === 'All' ? 'All' : a.replace(' Register', ' reg.').replace(' Input', ' in.')}</button>)}
          </div>
        </div>
      </div>
      <div className="overflow-auto scroll flex-1">
        <table className="hmi">
          <thead>
            <tr>
              <th style={{ width: 130 }}>Area</th>
              <th style={{ width: 80 }}>Address</th>
              <th style={{ width: 60 }}>Offset</th>
              <th style={{ width: 130 }}>Tag</th>
              <th>Description</th>
              <th style={{ width: 80 }}>Raw</th>
              <th style={{ width: 80 }}>Hex</th>
              <th style={{ width: 110 }}>Value</th>
              <th style={{ width: 60 }}>Unit</th>
              <th style={{ width: 70 }}>Access</th>
              <th style={{ width: 190 }}>Write</th>
            </tr>
          </thead>
          <tbody>
            {filtered.map((r) => {
              const key = r.area + r.address
              const isEditing = editing === key
              const bit = r.area === 'Coil' || r.area === 'Discrete Input'
              const recent = flash[key] && Date.now() - flash[key] < 900
              return (
                <tr key={key}>
                  <td className="text-[#aab6c0]">{r.area}</td>
                  <td className="mono">{r.address}</td>
                  <td className="mono text-[#8a98a6]">{r.offset}</td>
                  <td className="mono text-[#d6dee6]">{r.tag}</td>
                  <td className="text-[#aab6c0]">{r.description}</td>
                  <td className={`mono ${recent ? 'value-flash' : ''}`}>{r.raw}</td>
                  <td className="mono text-[#8a98a6]">{r.hex}</td>
                  <td className="mono">
                    {bit ? (
                      <span className="inline-flex items-center gap-2"><span className={`led ${r.raw ? 'led-on' : 'led-off'}`} />{r.raw ? 'ON' : 'OFF'}</span>
                    ) : (
                      typeof r.value === 'number' ? r.value.toFixed(r.unit === 'bar' ? 2 : r.unit === 'rpm' || r.unit === 'h' || r.unit === '' ? 0 : 1) : String(r.value)
                    )}
                  </td>
                  <td className="text-[#8a98a6]">{r.unit}</td>
                  <td className={`text-[11px] ${r.writable ? 'text-[#c9a24a]' : 'text-[#6b7884]'}`}>{r.writable ? 'R/W' : 'R'}</td>
                  <td>
                    {r.writable && !isEditing && (
                      <button className="btn py-[2px] px-2 text-[11px]" onClick={() => { setEditing(key); setDraft(bit ? String(r.raw ? 0 : 1) : String(r.value)) }}>
                        {bit ? (r.raw ? 'Pulse OFF' : 'Set ON') : 'Write'}
                      </button>
                    )}
                    {r.writable && isEditing && (
                      <span className="flex gap-1 items-center">
                        {bit ? (
                          <select value={draft} onChange={(e) => setDraft(e.target.value)}>
                            <option value="1">ON</option>
                            <option value="0">OFF</option>
                          </select>
                        ) : (
                          <input type="number" value={draft} onChange={(e) => setDraft(e.target.value)} className="w-[80px]" step="any" />
                        )}
                        <button className="btn btn-run py-[2px] px-2 text-[11px]" onClick={() => write(r)}>Send</button>
                        <button className="btn py-[2px] px-2 text-[11px]" onClick={() => setEditing(null)}>Cancel</button>
                      </span>
                    )}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      <div className="px-3 py-[6px] border-t border-[#222d37] text-[11px] text-[#6b7884] flex justify-between">
        <span>Values polled every 1 s. Writes use FC06 / FC05 and are clamped to the tag range by the PLC.</span>
        <span>Changed cells flash briefly</span>
      </div>
    </div>
  )
}
