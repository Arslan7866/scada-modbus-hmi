export interface Pump {
  tag: string
  running: boolean
  fault: boolean
  speed: number
  speedSp: number
  current: number
  hours: number
  duty: boolean
}

export interface Valve {
  tag: string
  position: number
  setpoint: number
  openLimit: boolean
  closedLimit: boolean
}

export interface Channel {
  name: string
  protocol: string
  endpoint: string
  role: string
  state: string
  polls: number
  errors: number
  responseMs: number
  active: boolean
}

export interface Snapshot {
  timestamp: string
  level: number
  levelSp: number
  dischargePressure: number
  pressureSp: number
  suctionPressure: number
  flow: number
  inflow: number
  temperature: number
  tankVolume: number
  autoMode: boolean
  eStop: boolean
  scanTimeMs: number
  pumps: Pump[]
  valves: Valve[]
  channels: Channel[]
  activeChannel: string
  activeAlarms: number
  unackAlarms: number
  highestSeverity: string
  trendTags: Record<string, number>
}

export interface Alarm {
  id: string
  tag: string
  condition: string
  message: string
  severity: 'Low' | 'Medium' | 'High' | 'Critical'
  limit: number
  unit: string
  state: 'Normal' | 'UnackActive' | 'AckActive' | 'UnackCleared'
  active: boolean
  needsAck: boolean
  value: number
  raisedAt: string | null
  clearedAt: string | null
  ackedAt: string | null
  ackedBy: string | null
}

export interface AuditEvent {
  timestamp: string
  source: string
  type: string
  message: string
  user: string | null
}

export interface RegisterRow {
  area: string
  address: string
  offset: number
  tag: string
  description: string
  unit: string
  raw: number
  hex: string
  value: number | boolean
  writable: boolean
  min: number
  max: number
}

export interface HistorySeries {
  tag: string
  points: { timestamp: string; value: number }[]
}
