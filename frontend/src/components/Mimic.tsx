import type { Pump, Snapshot, Valve } from '../types'

export type Selection = { kind: 'pump' | 'valve' | 'tank'; tag: string } | null

interface Props {
  snap: Snapshot
  selection: Selection
  onSelect: (s: Selection) => void
}

const PIPE = '#4a5a68'
const FLOW = '#6fa3bf'

function Pipe({ d, active, speed = '' }: { d: string; active: boolean; speed?: string }) {
  return (
    <g>
      <path d={d} stroke={PIPE} strokeWidth={10} fill="none" strokeLinecap="butt" />
      <path d={d} stroke="#2a353f" strokeWidth={6} fill="none" />
      <path d={d} stroke={FLOW} strokeWidth={3} fill="none" className={`flow-line ${active ? speed : 'idle'}`} />
    </g>
  )
}

function Readout({ x, y, tag, value, unit, w = 92, alarm = false }: { x: number; y: number; tag: string; value: string; unit: string; w?: number; alarm?: boolean }) {
  return (
    <g transform={`translate(${x} ${y})`}>
      <rect width={w} height={38} rx={2} fill="#121920" stroke={alarm ? '#8a4540' : '#33424f'} />
      <rect width={w} height={14} rx={2} fill="#1d2731" />
      <text x={6} y={10.5} fontSize={9.5} fill="#8a98a6" fontFamily="IBM Plex Sans" letterSpacing={0.6}>{tag}</text>
      <text x={6} y={31} fontSize={14} fill={alarm ? '#e08a84' : '#e3ebf1'} fontFamily="IBM Plex Mono">{value}</text>
      <text x={w - 6} y={31} fontSize={9.5} fill="#8a98a6" textAnchor="end" fontFamily="IBM Plex Sans">{unit}</text>
    </g>
  )
}

function PumpSymbol({ p, x, y, selected, onClick }: { p: Pump; x: number; y: number; selected: boolean; onClick: () => void }) {
  const color = p.fault ? '#c8544c' : p.running ? '#4f9d69' : '#6b7884'
  const fill = p.fault ? '#3a2220' : p.running ? '#1f3328' : '#222b33'
  return (
    <g transform={`translate(${x} ${y})`} className="equip" onClick={onClick}>
      {selected && <circle r={34} fill="none" stroke="#5b8fb0" strokeDasharray="4 3" />}
      <circle r={26} fill={fill} stroke={color} strokeWidth={2.5} className="equip-body" />
      <g className={`pump-rotor ${p.running ? 'spinning' : ''} ${p.speed > 2400 ? 'fast' : ''}`}>
        <path d="M -11 -13 L 14 0 L -11 13 Z" fill={color} opacity={0.9} />
        <circle r={3} fill="#0f1419" />
      </g>
      <rect x={-22} y={26} width={44} height={8} fill="#2a353f" stroke="#3b4a57" />
      <text y={52} textAnchor="middle" fontSize={12} fill="#d6dee6" fontFamily="IBM Plex Sans" fontWeight={600}>{p.tag}</text>
      <text y={66} textAnchor="middle" fontSize={10.5} fill={color} fontFamily="IBM Plex Sans">
        {p.fault ? 'FAULT' : p.running ? 'RUNNING' : 'STOPPED'}{p.duty ? '  ·  DUTY' : '  ·  STBY'}
      </text>
    </g>
  )
}

function ValveSymbol({ v, x, y, selected, onClick, vertical = false }: { v: Valve; x: number; y: number; selected: boolean; onClick: () => void; vertical?: boolean }) {
  const open = v.position > 2
  const color = v.closedLimit || !open ? '#8a98a6' : '#5b8fb0'
  const fillAmt = Math.max(0.12, v.position / 100)
  return (
    <g transform={`translate(${x} ${y}) ${vertical ? 'rotate(90)' : ''}`} className="equip" onClick={onClick}>
      {selected && <rect x={-30} y={-40} width={60} height={62} fill="none" stroke="#5b8fb0" strokeDasharray="4 3" />}
      <path d="M -20 -13 L 0 0 L -20 13 Z" fill="#1b242d" stroke={color} strokeWidth={2} className="equip-body" />
      <path d="M 20 -13 L 0 0 L 20 13 Z" fill="#1b242d" stroke={color} strokeWidth={2} className="equip-body" />
      <path d={`M -20 -13 L 0 0 L -20 13 Z`} fill={color} opacity={0.25 + 0.55 * fillAmt} style={{ transition: 'opacity 400ms ease' }} />
      <path d={`M 20 -13 L 0 0 L 20 13 Z`} fill={color} opacity={0.25 + 0.55 * fillAmt} style={{ transition: 'opacity 400ms ease' }} />
      <line x1={0} y1={0} x2={0} y2={-20} stroke="#8a98a6" strokeWidth={2} />
      <rect x={-11} y={-32} width={22} height={12} rx={1} fill="#26323d" stroke="#5b6b79" />
      <text y={-23.5} textAnchor="middle" fontSize={8} fill="#c9d3db" fontFamily="IBM Plex Mono">M</text>
    </g>
  )
}

export function Mimic({ snap, selection, onSelect }: Props) {
  const p101 = snap.pumps[0]
  const p102 = snap.pumps[1]
  const mv201 = snap.valves[0]
  const mv202 = snap.valves[1]
  const anyPump = p101.running || p102.running
  const inletFlow = mv201.position > 2 && snap.inflow > 1
  const outletFlow = anyPump && mv202.position > 2 && snap.flow > 1

  // tank geometry
  const tx = 300, ty = 90, tw = 170, th = 330
  const levelFrac = Math.max(0, Math.min(1, snap.level / 100))
  const waterH = (th - 6) * levelFrac
  const waterY = ty + 3 + (th - 6) - waterH
  const levelColor = snap.level > 85 || snap.level < 25 ? '#c9a24a' : '#3b6f8c'

  const sel = (kind: 'pump' | 'valve' | 'tank', tag: string) => selection?.tag === tag && selection.kind === kind

  return (
    <svg viewBox="0 0 1180 560" className="w-full h-full" style={{ display: 'block' }}>
      <defs>
        <pattern id="grid" width="20" height="20" patternUnits="userSpaceOnUse">
          <path d="M 20 0 L 0 0 0 20" fill="none" stroke="#182028" strokeWidth="1" />
        </pattern>
        <clipPath id="tankClip">
          <rect x={tx + 3} y={ty + 3} width={tw - 6} height={th - 6} rx={4} />
        </clipPath>
        <linearGradient id="waterGrad" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0" stopColor={levelColor} stopOpacity="0.85" />
          <stop offset="1" stopColor="#1f4256" stopOpacity="0.95" />
        </linearGradient>
      </defs>
      <rect width="1180" height="560" fill="url(#grid)" />

      {/* supply */}
      <text x={30} y={176} fontSize={11} fill="#8a98a6" letterSpacing={0.8}>RAW WATER</text>
      <text x={30} y={190} fontSize={11} fill="#8a98a6" letterSpacing={0.8}>SUPPLY</text>
      <Pipe d="M 30 215 L 300 215" active={inletFlow} speed={mv201.position > 60 ? 'fast' : ''} />
      <ValveSymbol v={mv201} x={180} y={215} selected={sel('valve', 'MV-201')} onClick={() => onSelect({ kind: 'valve', tag: 'MV-201' })} />
      <text x={180} y={262} textAnchor="middle" fontSize={12} fill="#d6dee6" fontWeight={600}>MV-201</text>
      <text x={180} y={276} textAnchor="middle" fontSize={10.5} fill="#8a98a6" fontFamily="IBM Plex Mono">{mv201.position.toFixed(1)} %</text>
      <Readout x={70} y={110} tag="FIT-100 INLET" value={snap.inflow.toFixed(1)} unit="m3/h" w={100} />
      <line x1={120} y1={148} x2={120} y2={208} stroke="#3b4a57" strokeDasharray="3 3" />

      {/* tank */}
      <g className="equip" onClick={() => onSelect({ kind: 'tank', tag: 'T-101' })}>
        {sel('tank', 'T-101') && <rect x={tx - 8} y={ty - 8} width={tw + 16} height={th + 16} fill="none" stroke="#5b8fb0" strokeDasharray="4 3" />}
        <rect x={tx} y={ty} width={tw} height={th} rx={6} fill="#141b22" stroke="#5b6b79" strokeWidth={2.5} className="equip-body" />
        <g clipPath="url(#tankClip)">
          <rect className="tank-water" x={tx + 3} y={waterY} width={tw - 6} height={waterH + 4} fill="url(#waterGrad)" />
          <path
            className="tank-surface"
            d={`M ${tx - 10} ${waterY} q 10 -4 20 0 t 20 0 t 20 0 t 20 0 t 20 0 t 20 0 t 20 0 t 20 0 t 20 0 t 20 0`}
            stroke="#8fc0d8"
            strokeWidth={1.5}
            fill="none"
            style={{ transition: 'transform 900ms ease-out' }}
          />
        </g>
        {/* level graduations */}
        {[0, 25, 50, 75, 100].map((g) => {
          const gy = ty + 3 + (th - 6) * (1 - g / 100)
          return (
            <g key={g}>
              <line x1={tx + tw - 14} y1={gy} x2={tx + tw - 3} y2={gy} stroke="#6b7b89" />
              <text x={tx + tw - 18} y={gy + 3.5} textAnchor="end" fontSize={9} fill="#6b7b89" fontFamily="IBM Plex Mono">{g}</text>
            </g>
          )
        })}
        {/* setpoint marker */}
        {(() => {
          const sy = ty + 3 + (th - 6) * (1 - snap.levelSp / 100)
          return (
            <g style={{ transition: 'transform 400ms ease' }}>
              <line x1={tx + 3} y1={sy} x2={tx + tw - 3} y2={sy} stroke="#c9a24a" strokeDasharray="5 4" strokeWidth={1.2} />
              <text x={tx + 8} y={sy - 4} fontSize={9.5} fill="#c9a24a" fontFamily="IBM Plex Mono">SP {snap.levelSp.toFixed(1)}</text>
            </g>
          )
        })()}
        <text x={tx + tw / 2} y={ty - 18} textAnchor="middle" fontSize={13} fill="#d6dee6" fontWeight={600}>T-101</text>
        <text x={tx + tw / 2} y={ty + th / 2 + 6} textAnchor="middle" fontSize={26} fill="#f0f5f8" fontFamily="IBM Plex Mono">{snap.level.toFixed(1)}<tspan fontSize={13} fill="#c9d3db"> %</tspan></text>
        <text x={tx + tw / 2} y={ty + th / 2 + 26} textAnchor="middle" fontSize={11} fill="#c9d3db" fontFamily="IBM Plex Mono">{snap.tankVolume.toFixed(1)} m3</text>
      </g>

      {/* level and temperature transmitters */}
      <Readout x={490} y={100} tag="LT-101 LEVEL" value={snap.level.toFixed(1)} unit="%" alarm={snap.level > 85 || snap.level < 25} />
      <Readout x={490} y={148} tag="TT-101 TEMP" value={snap.temperature.toFixed(1)} unit="°C" alarm={snap.temperature >= 32} />
      <line x1={470} y1={120} x2={490} y2={120} stroke="#3b4a57" strokeDasharray="3 3" />
      <line x1={470} y1={168} x2={490} y2={168} stroke="#3b4a57" strokeDasharray="3 3" />

      {/* tank outlet to suction header */}
      <Pipe d="M 385 420 L 385 470 L 560 470" active={outletFlow} />
      <Pipe d="M 560 470 L 560 190 L 640 190" active={p101.running} />
      <Pipe d="M 560 470 L 640 470" active={p102.running} />
      <text x={470} y={490} textAnchor="middle" fontSize={10.5} fill="#8a98a6">SUCTION HEADER</text>
      <Readout x={470} y={505} tag="PT-102 SUCTION" value={snap.suctionPressure.toFixed(2)} unit="bar" w={112} />

      <PumpSymbol p={p101} x={672} y={190} selected={sel('pump', 'P-101')} onClick={() => onSelect({ kind: 'pump', tag: 'P-101' })} />
      <PumpSymbol p={p102} x={672} y={470} selected={sel('pump', 'P-102')} onClick={() => onSelect({ kind: 'pump', tag: 'P-102' })} />

      <Readout x={612} y={70} tag="P-101 SPEED" value={p101.speed.toFixed(0)} unit="rpm" w={120} />
      <Readout x={612} y={112} tag="P-101 CURRENT" value={p101.current.toFixed(1)} unit="A" w={120} />
      <Readout x={612} y={300} tag="P-102 SPEED" value={p102.speed.toFixed(0)} unit="rpm" w={120} />
      <Readout x={612} y={342} tag="P-102 CURRENT" value={p102.current.toFixed(1)} unit="A" w={120} />

      {/* discharge header */}
      <Pipe d="M 704 190 L 790 190 L 790 330" active={p101.running} />
      <Pipe d="M 704 470 L 790 470 L 790 330" active={p102.running} />
      <Pipe d="M 790 330 L 1150 330" active={outletFlow} speed={snap.flow > 60 ? 'fast' : ''} />
      <text x={800} y={250} fontSize={10.5} fill="#8a98a6" transform="rotate(-90 800 250)">DISCHARGE</text>

      <Readout x={820} y={215} tag="PT-101 DISCH." value={snap.dischargePressure.toFixed(2)} unit="bar" w={112} alarm={snap.dischargePressure > 6.8} />
      <line x1={876} y1={253} x2={876} y2={324} stroke="#3b4a57" strokeDasharray="3 3" />
      <circle cx={876} cy={330} r={4} fill="#8a98a6" />

      <Readout x={820} y={370} tag="FT-101 FLOW" value={snap.flow.toFixed(1)} unit="m3/h" w={112} alarm={outletFlow && snap.flow < 20} />
      <line x1={876} y1={370} x2={876} y2={336} stroke="#3b4a57" strokeDasharray="3 3" />

      <ValveSymbol v={mv202} x={1010} y={330} selected={sel('valve', 'MV-202')} onClick={() => onSelect({ kind: 'valve', tag: 'MV-202' })} />
      <text x={1010} y={378} textAnchor="middle" fontSize={12} fill="#d6dee6" fontWeight={600}>MV-202</text>
      <text x={1010} y={392} textAnchor="middle" fontSize={10.5} fill="#8a98a6" fontFamily="IBM Plex Mono">{mv202.position.toFixed(1)} %</text>

      <text x={1145} y={300} textAnchor="end" fontSize={11} fill="#8a98a6" letterSpacing={0.8}>TO DISTRIBUTION</text>
      <text x={1145} y={314} textAnchor="end" fontSize={11} fill="#8a98a6" letterSpacing={0.8}>HEADER</text>

      {/* legend */}
      <g transform="translate(30 520)">
        <circle cx={5} cy={0} r={5} fill="#1f3328" stroke="#4f9d69" strokeWidth={1.5} /><text x={16} y={4} fontSize={10.5} fill="#8a98a6">Running</text>
        <circle cx={85} cy={0} r={5} fill="#222b33" stroke="#6b7884" strokeWidth={1.5} /><text x={96} y={4} fontSize={10.5} fill="#8a98a6">Stopped</text>
        <circle cx={160} cy={0} r={5} fill="#3a2220" stroke="#c8544c" strokeWidth={1.5} /><text x={171} y={4} fontSize={10.5} fill="#8a98a6">Fault</text>
        <line x1={220} y1={0} x2={250} y2={0} stroke="#c9a24a" strokeDasharray="5 4" /><text x={256} y={4} fontSize={10.5} fill="#8a98a6">Setpoint</text>
        <text x={330} y={4} fontSize={10.5} fill="#5f6d7a">Click equipment for faceplate</text>
      </g>
    </svg>
  )
}
