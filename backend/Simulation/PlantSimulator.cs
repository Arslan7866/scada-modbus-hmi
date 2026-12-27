using ScadaModbusHmi.Api.Alarms;
using ScadaModbusHmi.Api.Modbus;

namespace ScadaModbusHmi.Api.Simulation;

public sealed class PumpState
{
    public required string Tag { get; init; }
    public bool Running { get; set; }
    public bool Fault { get; set; }
    public double Speed { get; set; }          // rpm
    public double ManualSpeedSp { get; set; } = 2200;
    public double Current { get; set; }        // A
    public double RunSeconds { get; set; }
    public double HoursOffset { get; set; }
}

public sealed class ValveState
{
    public required string Tag { get; init; }
    public double Position { get; set; }       // %
    public double ManualSp { get; set; }
    public bool OpenCmd { get; set; }
    public bool CloseCmd { get; set; }
}

/// <summary>
/// Virtual PLC for a water transfer station: inlet valve MV-201 fills tank T-101,
/// duty/standby pumps P-101 and P-102 take suction from the tank and discharge
/// through outlet valve MV-202 to the distribution header.
/// Runs the control logic every scan (100 ms) and maps the process image to Modbus tables.
/// </summary>
public sealed class PlantSimulator
{
    public const double TankCapacityM3 = 50.0;
    private const double ScanSeconds = 0.1;

    private readonly ModbusDataStore _store;
    private readonly AlarmEngine _alarms;
    private readonly Random _rng = new(1017);
    private readonly object _gate = new();

    public PumpState P101 { get; } = new() { Tag = "P-101", HoursOffset = 4218 };
    public PumpState P102 { get; } = new() { Tag = "P-102", HoursOffset = 3975 };
    public ValveState Mv201 { get; } = new() { Tag = "MV-201", Position = 48, ManualSp = 48 };
    public ValveState Mv202 { get; } = new() { Tag = "MV-202", Position = 82, ManualSp = 82 };

    public double Level { get; private set; } = 63.5;
    public double DischargePressure { get; private set; } = 4.2;
    public double SuctionPressure { get; private set; } = 0.62;
    public double Flow { get; private set; } = 58;        // m3/h
    public double Temperature { get; private set; } = 32.6;
    public double InflowRate { get; private set; }

    public double LevelSp { get; private set; } = 65;
    public double PressureSp { get; private set; } = 4.5;
    public bool AutoMode { get; private set; } = true;
    public int DutyPump { get; private set; } = 1;
    public bool EStop { get; private set; }

    public double LevelHighLimit { get; private set; } = 85;
    public double LevelLowLimit { get; private set; } = 25;

    public int ScanTimeMs { get; private set; } = 12;
    public long ScanCount { get; private set; }
    public DateTime StartedUtc { get; } = DateTime.UtcNow;

    private double _levelIntegral;
    private double _pressureIntegral;
    private double _demand = 58;       // downstream demand, m3/h
    private double _demandTarget = 58;
    private double _simTime;
    private bool _standbyAssist;

    public PlantSimulator(ModbusDataStore store, AlarmEngine alarms)
    {
        _store = store;
        _alarms = alarms;
        P101.Running = true;
        P101.Speed = 2150;
        _store.Written += OnMasterWrite;
        SeedRegisters();
    }

    private void SeedRegisters()
    {
        _store.SetRegister(TagKind.Holding, RegisterMap.HrLevelSp, Scaling.Encode(LevelSp, 10));
        _store.SetRegister(TagKind.Holding, RegisterMap.HrPressureSp, Scaling.Encode(PressureSp, 100));
        _store.SetRegister(TagKind.Holding, RegisterMap.HrP101SpeedSp, (ushort)P101.ManualSpeedSp);
        _store.SetRegister(TagKind.Holding, RegisterMap.HrP102SpeedSp, (ushort)P102.ManualSpeedSp);
        _store.SetRegister(TagKind.Holding, RegisterMap.HrMv201Sp, Scaling.Encode(Mv201.ManualSp, 10));
        _store.SetRegister(TagKind.Holding, RegisterMap.HrMv202Sp, Scaling.Encode(Mv202.ManualSp, 10));
        _store.SetRegister(TagKind.Holding, RegisterMap.HrLevelHigh, Scaling.Encode(LevelHighLimit, 10));
        _store.SetRegister(TagKind.Holding, RegisterMap.HrLevelLow, Scaling.Encode(LevelLowLimit, 10));
        _store.SetRegister(TagKind.Holding, RegisterMap.HrMode, 1);
        _store.SetRegister(TagKind.Holding, RegisterMap.HrDutySelect, 1);
    }

    private void OnMasterWrite(TagKind kind, ushort address, ushort value)
    {
        lock (_gate)
        {
            if (kind == TagKind.Holding)
            {
                var tag = RegisterMap.Find(kind, address);
                double eng = tag is null ? value : Scaling.Decode(value, tag.Scale);
                switch (address)
                {
                    case RegisterMap.HrLevelSp: LevelSp = eng; break;
                    case RegisterMap.HrPressureSp: PressureSp = eng; break;
                    case RegisterMap.HrP101SpeedSp: P101.ManualSpeedSp = eng; break;
                    case RegisterMap.HrP102SpeedSp: P102.ManualSpeedSp = eng; break;
                    case RegisterMap.HrMv201Sp: Mv201.ManualSp = eng; break;
                    case RegisterMap.HrMv202Sp: Mv202.ManualSp = eng; break;
                    case RegisterMap.HrLevelHigh: LevelHighLimit = eng; break;
                    case RegisterMap.HrLevelLow: LevelLowLimit = eng; break;
                    case RegisterMap.HrMode:
                        if (AutoMode != (value == 1))
                            _alarms.LogEvent("PLC", "MODE", value == 1 ? "Controller switched to AUTO" : "Controller switched to MANUAL", "MODBUS");
                        AutoMode = value == 1;
                        break;
                    case RegisterMap.HrDutySelect: DutyPump = value == 2 ? 2 : 1; break;
                }
            }
            else if (kind == TagKind.Coil && value == 1)
            {
                HandleCoilPulse(address);
            }
            else if (kind == TagKind.Coil && address == RegisterMap.CoilEStop)
            {
                EStop = false;
            }
        }
    }

    private void HandleCoilPulse(ushort address)
    {
        switch (address)
        {
            case RegisterMap.CoilP101Start: StartPump(P101, "MODBUS"); break;
            case RegisterMap.CoilP101Stop: StopPump(P101, "MODBUS"); break;
            case RegisterMap.CoilP102Start: StartPump(P102, "MODBUS"); break;
            case RegisterMap.CoilP102Stop: StopPump(P102, "MODBUS"); break;
            case RegisterMap.CoilAlarmReset: _alarms.AcknowledgeAll("MODBUS", DateTime.UtcNow); break;
            case RegisterMap.CoilEStop:
                EStop = true;
                P101.Running = P102.Running = false;
                _alarms.LogEvent("ESD", "CMD", "Emergency stop activated from Modbus master", "MODBUS");
                break;
        }

        // momentary commands reset themselves like a PLC pulse bit
        if (address != RegisterMap.CoilEStop && address is not (RegisterMap.CoilMv201Open or RegisterMap.CoilMv201Close or RegisterMap.CoilMv202Open or RegisterMap.CoilMv202Close))
            _store.SetBit(TagKind.Coil, address, false);
    }

    private void StartPump(PumpState p, string user)
    {
        if (EStop || p.Fault || p.Running) return;
        p.Running = true;
        _alarms.LogEvent(p.Tag, "CMD", $"{p.Tag} start command", user);
    }

    private void StopPump(PumpState p, string user)
    {
        if (!p.Running) return;
        p.Running = false;
        _alarms.LogEvent(p.Tag, "CMD", $"{p.Tag} stop command", user);
    }

    // ---- HMI commands (same paths as Modbus writes) ----

    public void PumpCommand(string tag, bool start, string user)
    {
        var p = tag == "P-102" ? P102 : P101;
        lock (_gate)
        {
            if (start) StartPump(p, user); else StopPump(p, user);
        }
    }

    public void WriteSetpoint(string tag, double value, string user)
    {
        ushort addr = tag switch
        {
            "LT-101.SP" => RegisterMap.HrLevelSp,
            "PT-101.SP" => RegisterMap.HrPressureSp,
            "P-101.SPD_SP" => RegisterMap.HrP101SpeedSp,
            "P-102.SPD_SP" => RegisterMap.HrP102SpeedSp,
            "MV-201.SP" => RegisterMap.HrMv201Sp,
            "MV-202.SP" => RegisterMap.HrMv202Sp,
            "LT-101.H_LIM" => RegisterMap.HrLevelHigh,
            "LT-101.L_LIM" => RegisterMap.HrLevelLow,
            _ => throw new ArgumentException($"Unknown setpoint {tag}"),
        };
        var def = RegisterMap.Find(TagKind.Holding, addr)!;
        var raw = Scaling.ClampToRaw(def, value);
        _store.WriteRegister(addr, raw);
        _alarms.LogEvent(def.Name, "SP", $"{def.Description} set to {Scaling.Decode(raw, def.Scale):0.0} {def.Unit}".TrimEnd(), user);
    }

    public void SetMode(bool auto, string user)
    {
        _store.WriteRegister(RegisterMap.HrMode, (ushort)(auto ? 1 : 0));
        _alarms.LogEvent("PLC", "MODE", auto ? "Controller switched to AUTO" : "Controller switched to MANUAL", user);
    }

    public void SetDuty(int pump, string user)
    {
        _store.WriteRegister(RegisterMap.HrDutySelect, (ushort)(pump == 2 ? 2 : 1));
        _alarms.LogEvent("PLC", "CMD", $"Duty pump selected: P-10{(pump == 2 ? 2 : 1)}", user);
    }

    public void SetEStop(bool active, string user)
    {
        lock (_gate)
        {
            EStop = active;
            _store.SetBit(TagKind.Coil, RegisterMap.CoilEStop, active);
            if (active)
            {
                P101.Running = P102.Running = false;
                _alarms.LogEvent("ESD", "CMD", "Emergency stop activated from HMI", user);
            }
            else
            {
                _alarms.LogEvent("ESD", "CMD", "Emergency stop reset", user);
            }
        }
    }

    public void ValveManualJog(string tag, double position, string user)
    {
        var v = tag == "MV-202" ? Mv202 : Mv201;
        var spTag = tag == "MV-202" ? "MV-202.SP" : "MV-201.SP";
        WriteSetpoint(spTag, position, user);
        v.ManualSp = Math.Clamp(position, 0, 100);
    }

    // ---- scan ----

    public void Scan()
    {
        lock (_gate)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _simTime += ScanSeconds;
            ScanCount++;

            UpdateDemand();
            RunLevelControl();
            RunPressureControl();
            UpdatePumps();
            UpdateValves();
            UpdateHydraulics();
            EvaluateAlarms();
            MapOutputs();

            ScanTimeMs = 9 + _rng.Next(0, 6) + (int)(sw.Elapsed.TotalMilliseconds);
        }
    }

    private void UpdateDemand()
    {
        // downstream consumption wanders slowly, with a daily-like swing
        if (_rng.NextDouble() < 0.01)
            _demandTarget = 46 + _rng.NextDouble() * 26;
        _demand += (_demandTarget - _demand) * 0.01 + (_rng.NextDouble() - 0.5) * 0.3;
    }

    private void RunLevelControl()
    {
        if (!AutoMode) return;
        // PI on tank level -> inlet valve position
        double error = LevelSp - Level;
        _levelIntegral = Math.Clamp(_levelIntegral + error * ScanSeconds, -60, 60);
        double output = 50 + error * 6.0 + _levelIntegral * 0.08;
        Mv201.ManualSp = Math.Clamp(output, 0, 100);
    }

    private void RunPressureControl()
    {
        var duty = DutyPump == 1 ? P101 : P102;
        var standby = DutyPump == 1 ? P102 : P101;

        if (AutoMode)
        {
            double error = PressureSp - DischargePressure;
            _pressureIntegral = Math.Clamp(_pressureIntegral + error * ScanSeconds, -400, 400);
            double speed = Math.Clamp(2100 + error * 260 + _pressureIntegral * 40, 900, 2950);
            duty.ManualSpeedSp = speed;

            // standby takes over if the duty pump is unavailable, and assists when pressure stays low
            if (!duty.Running && !duty.Fault && !standby.Running && !EStop && ScanCount > 20)
            {
                // only auto-start standby when duty was lost, not when operator stopped everything
            }
            if (_standbyAssist && !standby.Running && !standby.Fault && !EStop)
            {
                standby.Running = true;
                _alarms.LogEvent(standby.Tag, "AUTO", $"{standby.Tag} started by standby assist", "PLC");
            }
            if (_standbyAssist && standby.Running && DischargePressure > PressureSp + 0.4 && duty.Running)
            {
                _standbyAssist = false;
                standby.Running = false;
                _alarms.LogEvent(standby.Tag, "AUTO", $"{standby.Tag} stopped, pressure recovered", "PLC");
            }
            if (duty.Running && DischargePressure < PressureSp - 0.8 && duty.Speed > 2850)
                _standbyAssist = true;
            if (duty.Fault && !standby.Running && !standby.Fault && !EStop)
            {
                standby.Running = true;
                _alarms.LogEvent(standby.Tag, "AUTO", $"{standby.Tag} started, duty pump fault", "PLC");
            }
            standby.ManualSpeedSp = duty.ManualSpeedSp;
        }

        // dry run protection
        foreach (var p in new[] { P101, P102 })
        {
            if (p.Running && Level < 8)
            {
                p.Running = false;
                _alarms.LogEvent(p.Tag, "TRIP", $"{p.Tag} tripped on low tank level (dry run protection)", "PLC");
            }
        }
    }

    private void UpdatePumps()
    {
        foreach (var p in new[] { P101, P102 })
        {
            double target = p.Running && !EStop ? p.ManualSpeedSp : 0;
            double rate = 180 * ScanSeconds * 10; // rpm per scan
            if (p.Speed < target) p.Speed = Math.Min(target, p.Speed + rate);
            else if (p.Speed > target) p.Speed = Math.Max(target, p.Speed - rate * 1.4);

            if (p.Speed > 50) p.RunSeconds += ScanSeconds;

            double load = p.Speed / 2950.0;
            p.Current = p.Speed > 50 ? 4.5 + 31 * load * load * load * (0.55 + 0.45 * Mv202.Position / 100) + (_rng.NextDouble() - 0.5) * 0.3 : 0;
        }
    }

    private void UpdateValves()
    {
        Mv201.OpenCmd = _store.GetBit(TagKind.Coil, RegisterMap.CoilMv201Open);
        Mv201.CloseCmd = _store.GetBit(TagKind.Coil, RegisterMap.CoilMv201Close);
        Mv202.OpenCmd = _store.GetBit(TagKind.Coil, RegisterMap.CoilMv202Open);
        Mv202.CloseCmd = _store.GetBit(TagKind.Coil, RegisterMap.CoilMv202Close);

        MoveValve(Mv201, AutoMode);
        MoveValve(Mv202, false);
    }

    private static void MoveValve(ValveState v, bool modulating)
    {
        const double travel = 2.5 * ScanSeconds * 10; // % per scan at full speed actuator, slowed
        if (v.OpenCmd && !v.CloseCmd)
        {
            v.Position = Math.Min(100, v.Position + travel);
            v.ManualSp = v.Position;
            return;
        }
        if (v.CloseCmd && !v.OpenCmd)
        {
            v.Position = Math.Max(0, v.Position - travel);
            v.ManualSp = v.Position;
            return;
        }
        double target = v.ManualSp;
        if (v.Position < target) v.Position = Math.Min(target, v.Position + (modulating ? 0.6 : 1.2));
        else if (v.Position > target) v.Position = Math.Max(target, v.Position - (modulating ? 0.6 : 1.2));
    }

    private void UpdateHydraulics()
    {
        // supply into tank through MV-201, equal percentage characteristic
        double supplyHead = 1.0;
        InflowRate = 118 * Math.Pow(Mv201.Position / 100.0, 1.4) * supplyHead;

        double pumpFlow = 0;
        foreach (var p in new[] { P101, P102 })
        {
            if (p.Speed < 100) continue;
            double n = p.Speed / 2950.0;
            // pump curve: flow falls as discharge pressure rises
            // affinity laws: flow scales with speed, and drops off as the head approaches shutoff
            double shutoff = 9.6 * n * n;
            double q = 105 * n * Math.Sqrt(Math.Max(0, 1 - 0.55 * DischargePressure / Math.Max(shutoff, 0.1)));
            pumpFlow += q;
        }
        double valveFactor = Math.Pow(Mv202.Position / 100.0, 0.8);
        double delivered = pumpFlow * valveFactor;

        // header pressure follows pump output against demand
        double targetFlow = Math.Min(delivered, _demand + 6);
        Flow += (targetFlow - Flow) * 0.08 + (_rng.NextDouble() - 0.5) * 0.15;
        if (Flow < 0) Flow = 0;

        double running = (P101.Speed + P102.Speed) / 2950.0;
        double pressureTarget;
        if (running < 0.05)
            pressureTarget = 0.3;
        else
        {
            double n = Math.Max(P101.Speed, P102.Speed) / 2950.0;
            if (P101.Speed > 100 && P102.Speed > 100) n *= 1.06;
            pressureTarget = 9.0 * n * n * (0.42 + 0.58 * (1 - Math.Min(1, Flow / 130.0))) + 0.9 * (Mv202.Position < 30 ? 1 : 0);
        }
        DischargePressure += (pressureTarget - DischargePressure) * 0.06 + (_rng.NextDouble() - 0.5) * 0.006;
        if (DischargePressure < 0) DischargePressure = 0;

        SuctionPressure = 0.12 + Level / 100.0 * 0.78 + (_rng.NextDouble() - 0.5) * 0.004;

        double outFlow = Flow;
        double dVol = (InflowRate - outFlow) / 3600.0 * ScanSeconds; // m3
        Level = Math.Clamp(Level + dVol / TankCapacityM3 * 100.0, 0, 100);

        Temperature += (32.7 + 0.6 * Math.Sin(_simTime / 900.0) - Temperature) * 0.002 + (_rng.NextDouble() - 0.5) * 0.004;
    }

    private void EvaluateAlarms()
    {
        var now = DateTime.UtcNow;
        _alarms.Evaluate("LT-101.HH", Level, now);
        _alarms.Evaluate("LT-101.H", Level, now);
        _alarms.Evaluate("LT-101.L", Level, now);
        _alarms.Evaluate("LT-101.LL", Level, now);
        _alarms.Evaluate("PT-101.HH", DischargePressure, now);
        _alarms.Evaluate("PT-101.H", DischargePressure, now);
        bool anyRunning = P101.Speed > 300 || P102.Speed > 300;
        _alarms.Evaluate("PT-101.L", DischargePressure, now, anyRunning);
        _alarms.Evaluate("FT-101.L", Flow, now, anyRunning);
        _alarms.Evaluate("TT-101.H", Temperature, now);
        _alarms.Evaluate("TT-101.HH", Temperature, now);
        _alarms.Evaluate("P-101.FLT", P101.Fault ? 1 : 0, now);
        _alarms.Evaluate("P-102.FLT", P102.Fault ? 1 : 0, now);
    }

    private void MapOutputs()
    {
        void Ir(ushort a, double v, double scale) => _store.SetRegister(TagKind.Input, a, Scaling.Encode(v, scale));
        Ir(RegisterMap.IrLevel, Level, 10);
        Ir(RegisterMap.IrDischargePressure, DischargePressure, 100);
        Ir(RegisterMap.IrSuctionPressure, SuctionPressure, 100);
        Ir(RegisterMap.IrFlow, Flow, 10);
        Ir(RegisterMap.IrTemperature, Temperature, 10);
        Ir(RegisterMap.IrP101Speed, P101.Speed, 1);
        Ir(RegisterMap.IrP102Speed, P102.Speed, 1);
        Ir(RegisterMap.IrP101Current, P101.Current, 10);
        Ir(RegisterMap.IrP102Current, P102.Current, 10);
        Ir(RegisterMap.IrMv201Pos, Mv201.Position, 10);
        Ir(RegisterMap.IrMv202Pos, Mv202.Position, 10);
        Ir(RegisterMap.IrTankVolume, Level / 100.0 * TankCapacityM3, 10);
        Ir(RegisterMap.IrP101Hours, P101.HoursOffset + P101.RunSeconds / 3600.0, 1);
        Ir(RegisterMap.IrP102Hours, P102.HoursOffset + P102.RunSeconds / 3600.0, 1);
        Ir(RegisterMap.IrActiveAlarms, _alarms.ActiveCount, 1);
        Ir(RegisterMap.IrScanTime, ScanTimeMs, 1);
        _store.SetRegister(TagKind.Holding, RegisterMap.HrHeartbeat, (ushort)(ScanCount % 65536));

        void Di(ushort a, bool v) => _store.SetBit(TagKind.Discrete, a, v);
        Di(RegisterMap.DiP101Running, P101.Speed > 100);
        Di(RegisterMap.DiP102Running, P102.Speed > 100);
        Di(RegisterMap.DiP101Fault, P101.Fault);
        Di(RegisterMap.DiP102Fault, P102.Fault);
        Di(RegisterMap.DiMv201OpenLs, Mv201.Position > 98);
        Di(RegisterMap.DiMv201ClosedLs, Mv201.Position < 2);
        Di(RegisterMap.DiMv202OpenLs, Mv202.Position > 98);
        Di(RegisterMap.DiMv202ClosedLs, Mv202.Position < 2);
        Di(RegisterMap.DiEStop, EStop);
        Di(RegisterMap.DiAutoMode, AutoMode);
    }
}
