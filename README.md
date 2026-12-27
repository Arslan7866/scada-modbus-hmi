# SCADA/HMI with virtual Modbus PLC

A small SCADA setup for a water transfer station. The backend is an ASP.NET Core 8 service that runs a virtual PLC, serves it over Modbus TCP and Modbus UDP, logs history to SQLite and pushes live values to the browser over SignalR. The HMI is a React + TypeScript app with a P&ID mimic, trends, alarm handling and a register inspector.

There is no real PLC involved. The process model, the Modbus servers and the polling channels all run inside the backend, so the whole thing starts with one command and behaves like a live station.

![Process mimic](docs/screenshots/hmi-mimic.png)

## What is in the station

- Tank T-101 (50 m3), filled through motorized inlet valve MV-201
- Duty/standby pumps P-101 and P-102 taking suction from the tank
- Outlet valve MV-202 on the discharge to the distribution header
- LT-101 level, PT-101 discharge pressure, PT-102 suction pressure, FT-101 flow, TT-101 temperature

In AUTO the PLC holds the tank level with MV-201 and the discharge pressure with the duty pump speed. The standby pump starts on its own if the duty pump trips or pressure stays low. Below 8 % level the pumps are tripped for dry run protection. In MANUAL the operator sets pump speeds and valve positions directly.

## Architecture

```
                    +------------------------------------------------------+
                    |                 backend (.NET 8)                     |
                    |                                                      |
  Modbus client --->|  Modbus TCP :1502 ---+                               |
  (TCP or UDP)  --->|  Modbus UDP :1503 ---+--> ModbusDataStore <--> PlantSimulator
                    |                              ^                (100 ms scan)
                    |                              |                      |
                    |      +-----------------------+                      v
                    |      |  Channel poller                       AlarmEngine
                    |      |   CH-A  modbus-tcp   (primary)        (HH/H/L/LL,
                    |      |   CH-B  modbus-udp   (standby)         deadband, ack)
                    |      v                                              |
                    |  ProcessImage ----> SnapshotBuilder                 |
                    |      |                    |                         |
                    |      |                    +--> SQLite historian     |
                    +------|--------------------|-------------------------- +
                           |                    |
                     REST /api/*          SignalR /hubs/telemetry
                           |                    |
                    +------v--------------------v--------------------------+
                    |        frontend (React, TypeScript, Vite)            |
                    |  Mimic | Trends | Alarms & Events | Modbus Registers |
                    +------------------------------------------------------+
```

The poller reads the PLC through real Modbus requests on the loopback interface, the same way a SCADA server would talk to a field device. Channel A is primary. If it misses three polls in a row the poller moves to channel B and goes back to A once A answers again.

### Driver interface

Protocol drivers sit behind `IProtocolDriver`:

```csharp
public interface IProtocolDriver : IAsyncDisposable
{
    string Name { get; }
    string Protocol { get; }
    string Endpoint { get; }
    DriverStatus Status { get; }
    Task ConnectAsync(CancellationToken ct);
    Task<TagReadResult> ReadAsync(TagReadRequest request, CancellationToken ct);
    void Disconnect();
}
```

`DriverFactory` maps a protocol name to a driver. `modbus-tcp` and `modbus-udp` are built in, and another protocol can be added without touching the poller:

```csharp
DriverFactory.Register("modbus-rtu", settings => new ModbusRtuDriver(settings));
```

Channels are configured in `backend/appsettings.json` under `Drivers` (name, protocol, host, port, unit id, role, poll interval, timeout).

## Modbus map

Unit id 1. Addresses below use the usual Modbus numbering.

| Address | Tag | Description | Scale | Access |
| --- | --- | --- | --- | --- |
| 40001 | LT-101.SP | Tank level setpoint (10..90 %) | x10 | R/W |
| 40002 | PT-101.SP | Discharge pressure setpoint (1.5..7 bar) | x100 | R/W |
| 40003 | P-101.SPD_SP | P-101 speed setpoint, manual mode | x1 | R/W |
| 40004 | P-102.SPD_SP | P-102 speed setpoint, manual mode | x1 | R/W |
| 40005 | MV-201.SP | MV-201 position setpoint, manual mode | x10 | R/W |
| 40006 | MV-202.SP | MV-202 position setpoint | x10 | R/W |
| 40007 | LT-101.H_LIM | Level high alarm limit | x10 | R/W |
| 40008 | LT-101.L_LIM | Level low alarm limit | x10 | R/W |
| 40009 | PLC.MODE | 0 = manual, 1 = auto | x1 | R/W |
| 40010 | PLC.DUTY | Duty pump, 1 or 2 | x1 | R/W |
| 40011 | PLC.HB | Heartbeat counter | x1 | R |
| 30001 | LT-101.PV | Tank level | x10 | R |
| 30002 | PT-101.PV | Discharge header pressure | x100 | R |
| 30003 | PT-102.PV | Suction header pressure | x100 | R |
| 30004 | FT-101.PV | Discharge flow | x10 | R |
| 30005 | TT-101.PV | Tank water temperature | x10 | R |
| 30006..30009 | P-101/P-102 | Speed and motor current | x1 / x10 | R |
| 30010..30011 | MV-201/MV-202 | Valve position | x10 | R |
| 30012..30020 | various | Volume, running hours, alarm count, scan time, channel status and poll counters | | R |
| 00001..00004 | P-101/P-102 | Start and stop commands (pulse) | | W |
| 00005..00008 | MV-201/MV-202 | Open and close commands (held) | | W |
| 00009 | ALM.RESET | Acknowledge all alarms | | W |
| 00010 | ESD.CMD | Emergency stop | | W |
| 10001..10012 | feedback | Running, fault, limit switches, E-stop, channel health, auto mode | | R |

Supported function codes: 01, 02, 03, 04, 05, 06, 15 and 16. Writes to setpoint registers are clamped to the tag range, the same as writes from the HMI.

Quick check with pymodbus:

```python
from pymodbus.client import ModbusTcpClient
c = ModbusTcpClient("127.0.0.1", port=1502)
c.connect()
print(c.read_input_registers(0, 5, slave=1).registers)   # level, pressure, suction, flow, temperature
c.write_register(0, 700, slave=1)                        # level setpoint 70.0 %
```

## Alarms

Each limit has its own state: Normal, UnackActive, AckActive and UnackCleared. An alarm that returns to normal before anyone acknowledges it stays in the list as RTN UNACK until it is acknowledged. Deadband stops alarms from chattering around the limit. Every raise, return, acknowledge, command and setpoint change goes to the event audit log.

Limits: LT-101 HH 92 %, H 85 %, L 25 %, LL 15 %. PT-101 HH 7.6 bar, H 6.8 bar, L 2.0 bar (only while a pump runs). FT-101 L 20 m3/h (only while a pump runs). TT-101 H 32 °C, HH 38 °C. Pump faults and channel B failure.

The tank temperature starts a little above 32 °C on purpose, so there is an active alarm to acknowledge when you open the HMI.

## REST API

| Method | Path | Purpose |
| --- | --- | --- |
| GET | /api/snapshot | Latest process image |
| GET | /api/registers | All mapped registers and coils with raw, hex and scaled values |
| POST | /api/registers/{offset} | Write holding register, body `{ "value": 65.0 }` |
| POST | /api/coils/{offset} | Write coil, body `{ "value": true }` |
| POST | /api/commands/pump | `{ "pump": "P-101", "run": true }` |
| POST | /api/commands/valve | `{ "valve": "MV-202", "position": 70 }` |
| POST | /api/commands/setpoint | `{ "tag": "LT-101.SP", "value": 60 }` |
| POST | /api/commands/mode | `{ "auto": false }` |
| POST | /api/commands/duty | `{ "pump": 2 }` |
| POST | /api/commands/estop | `{ "active": true }` |
| GET | /api/alarms | Alarm list with states |
| POST | /api/alarms/{id}/ack, /api/alarms/ack-all | Acknowledge |
| GET | /api/events?limit=100 | Event audit log |
| GET | /api/historian?tags=LT-101,FT-101&minutes=60 | History, downsampled if long |
| GET | /api/channels | Driver status for each polling channel |
| WS | /hubs/telemetry | SignalR hub, sends `telemetry` every 500 ms |

## HMI screens

Trends with the alarm list underneath:

![Trends and alarms](docs/screenshots/trends-alarms.png)

Modbus register and coil inspector:

![Register inspector](docs/screenshots/register-inspector.png)

Clicking a pump, valve or the tank on the mimic opens a faceplate with start/stop, duty selection and setpoint entry. Trends can show the live 3 minute window or 15 minute, 1 hour and 6 hour history from the historian.

## Running locally

Requirements: .NET 8 SDK and Node.js 20 or newer.

```bash
# backend, http://localhost:5101, Modbus TCP 1502, Modbus UDP 1503
cd backend
dotnet run

# frontend, http://localhost:5171
cd frontend
npm install
npm run dev
```

The Vite dev server proxies `/api` and `/hubs` to port 5101. Set `SCADA_BACKEND` if the backend runs somewhere else.

## Tests

```bash
dotnet test backend.Tests
```

The tests cover Modbus frame encoding and decoding, exception responses, register scaling and address numbering, setpoint clamping, alarm state transitions with deadband, historian queries and downsampling, and the simulator mapping values into the Modbus tables.

## Docker

```bash
docker compose up --build
```

Then open http://localhost:5171. The historian database is kept in the `historian` volume.

## Layout

```
backend/
  Modbus/        codec, data store, register map, TCP and UDP servers
  Drivers/       IProtocolDriver, Modbus TCP and UDP drivers, driver factory
  Simulation/    plant model and PLC logic
  Alarms/        alarm state machine and event log
  Historian/     SQLite sample storage
  Runtime/       PLC scan, channel poller, telemetry broadcast
  Hubs/          SignalR hub
backend.Tests/   xUnit tests
frontend/        React HMI
docs/screenshots/
```
