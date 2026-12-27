namespace ScadaModbusHmi.Api.Modbus;

public enum TagKind { Holding, Input, Coil, Discrete }

public sealed record TagDef(
    string Name,
    TagKind Kind,
    ushort Address,
    string Description,
    string Unit,
    double Scale,
    bool Writable,
    double Min = 0,
    double Max = 65535);

/// <summary>
/// Register and coil layout of the virtual RTU (unit id 1).
/// Holding registers 40001.., input registers 30001.., coils 00001.., discrete inputs 10001..
/// </summary>
public static class RegisterMap
{
    public const byte UnitId = 1;

    // Holding registers (read/write where noted)
    public const ushort HrLevelSp = 0;        // 40001 LT-101 level setpoint, % x10
    public const ushort HrPressureSp = 1;     // 40002 PT-101 discharge pressure setpoint, bar x100
    public const ushort HrP101SpeedSp = 2;    // 40003 P-101 speed setpoint, rpm
    public const ushort HrP102SpeedSp = 3;    // 40004 P-102 speed setpoint, rpm
    public const ushort HrMv201Sp = 4;        // 40005 MV-201 position setpoint, % x10
    public const ushort HrMv202Sp = 5;        // 40006 MV-202 position setpoint, % x10
    public const ushort HrLevelHigh = 6;      // 40007 LT-101 high alarm limit, % x10
    public const ushort HrLevelLow = 7;       // 40008 LT-101 low alarm limit, % x10
    public const ushort HrMode = 8;           // 40009 0 = manual, 1 = auto
    public const ushort HrDutySelect = 9;     // 40010 1 = P-101 duty, 2 = P-102 duty
    public const ushort HrHeartbeat = 10;     // 40011 PLC heartbeat counter

    // Input registers (read only)
    public const ushort IrLevel = 0;          // 30001
    public const ushort IrDischargePressure = 1;
    public const ushort IrSuctionPressure = 2;
    public const ushort IrFlow = 3;
    public const ushort IrTemperature = 4;
    public const ushort IrP101Speed = 5;
    public const ushort IrP102Speed = 6;
    public const ushort IrP101Current = 7;
    public const ushort IrP102Current = 8;
    public const ushort IrMv201Pos = 9;
    public const ushort IrMv202Pos = 10;
    public const ushort IrTankVolume = 11;
    public const ushort IrP101Hours = 12;
    public const ushort IrP102Hours = 13;
    public const ushort IrActiveAlarms = 14;
    public const ushort IrScanTime = 15;
    public const ushort IrChannelAStatus = 16;
    public const ushort IrChannelBStatus = 17;
    public const ushort IrChannelAPolls = 18;
    public const ushort IrChannelBPolls = 19;

    // Coils
    public const ushort CoilP101Start = 0;
    public const ushort CoilP101Stop = 1;
    public const ushort CoilP102Start = 2;
    public const ushort CoilP102Stop = 3;
    public const ushort CoilMv201Open = 4;
    public const ushort CoilMv201Close = 5;
    public const ushort CoilMv202Open = 6;
    public const ushort CoilMv202Close = 7;
    public const ushort CoilAlarmReset = 8;
    public const ushort CoilEStop = 9;

    // Discrete inputs
    public const ushort DiP101Running = 0;
    public const ushort DiP102Running = 1;
    public const ushort DiP101Fault = 2;
    public const ushort DiP102Fault = 3;
    public const ushort DiMv201OpenLs = 4;
    public const ushort DiMv201ClosedLs = 5;
    public const ushort DiMv202OpenLs = 6;
    public const ushort DiMv202ClosedLs = 7;
    public const ushort DiEStop = 8;
    public const ushort DiChannelAHealthy = 9;
    public const ushort DiChannelBHealthy = 10;
    public const ushort DiAutoMode = 11;

    public const int HoldingCount = 16;
    public const int InputCount = 24;
    public const int CoilCount = 16;
    public const int DiscreteCount = 16;

    public static readonly IReadOnlyList<TagDef> Tags = new List<TagDef>
    {
        new("LT-101.SP", TagKind.Holding, HrLevelSp, "Tank level setpoint", "%", 10, true, 10, 90),
        new("PT-101.SP", TagKind.Holding, HrPressureSp, "Discharge pressure setpoint", "bar", 100, true, 1.5, 7.0),
        new("P-101.SPD_SP", TagKind.Holding, HrP101SpeedSp, "P-101 speed setpoint (manual)", "rpm", 1, true, 0, 2950),
        new("P-102.SPD_SP", TagKind.Holding, HrP102SpeedSp, "P-102 speed setpoint (manual)", "rpm", 1, true, 0, 2950),
        new("MV-201.SP", TagKind.Holding, HrMv201Sp, "MV-201 position setpoint (manual)", "%", 10, true, 0, 100),
        new("MV-202.SP", TagKind.Holding, HrMv202Sp, "MV-202 position setpoint (manual)", "%", 10, true, 0, 100),
        new("LT-101.H_LIM", TagKind.Holding, HrLevelHigh, "Tank level high alarm limit", "%", 10, true, 50, 95),
        new("LT-101.L_LIM", TagKind.Holding, HrLevelLow, "Tank level low alarm limit", "%", 10, true, 5, 50),
        new("PLC.MODE", TagKind.Holding, HrMode, "Control mode, 0 = manual, 1 = auto", "", 1, true, 0, 1),
        new("PLC.DUTY", TagKind.Holding, HrDutySelect, "Duty pump selection, 1 or 2", "", 1, true, 1, 2),
        new("PLC.HB", TagKind.Holding, HrHeartbeat, "PLC heartbeat counter", "", 1, false),

        new("LT-101.PV", TagKind.Input, IrLevel, "T-101 tank level", "%", 10, false),
        new("PT-101.PV", TagKind.Input, IrDischargePressure, "Discharge header pressure", "bar", 100, false),
        new("PT-102.PV", TagKind.Input, IrSuctionPressure, "Suction header pressure", "bar", 100, false),
        new("FT-101.PV", TagKind.Input, IrFlow, "Discharge flow", "m3/h", 10, false),
        new("TT-101.PV", TagKind.Input, IrTemperature, "Tank water temperature", "°C", 10, false),
        new("P-101.SPD", TagKind.Input, IrP101Speed, "P-101 motor speed", "rpm", 1, false),
        new("P-102.SPD", TagKind.Input, IrP102Speed, "P-102 motor speed", "rpm", 1, false),
        new("P-101.CUR", TagKind.Input, IrP101Current, "P-101 motor current", "A", 10, false),
        new("P-102.CUR", TagKind.Input, IrP102Current, "P-102 motor current", "A", 10, false),
        new("MV-201.POS", TagKind.Input, IrMv201Pos, "MV-201 inlet valve position", "%", 10, false),
        new("MV-202.POS", TagKind.Input, IrMv202Pos, "MV-202 outlet valve position", "%", 10, false),
        new("T-101.VOL", TagKind.Input, IrTankVolume, "T-101 stored volume", "m3", 10, false),
        new("P-101.HRS", TagKind.Input, IrP101Hours, "P-101 running hours", "h", 1, false),
        new("P-102.HRS", TagKind.Input, IrP102Hours, "P-102 running hours", "h", 1, false),
        new("ALM.ACTIVE", TagKind.Input, IrActiveAlarms, "Active alarm count", "", 1, false),
        new("PLC.SCAN", TagKind.Input, IrScanTime, "PLC scan time", "ms", 1, false),
        new("COM.A.STS", TagKind.Input, IrChannelAStatus, "Channel A status, 1 = online", "", 1, false),
        new("COM.B.STS", TagKind.Input, IrChannelBStatus, "Channel B status, 1 = online, 2 = standby", "", 1, false),
        new("COM.A.POLLS", TagKind.Input, IrChannelAPolls, "Channel A poll counter", "", 1, false),
        new("COM.B.POLLS", TagKind.Input, IrChannelBPolls, "Channel B poll counter", "", 1, false),

        new("P-101.START", TagKind.Coil, CoilP101Start, "P-101 start command (pulse)", "", 1, true),
        new("P-101.STOP", TagKind.Coil, CoilP101Stop, "P-101 stop command (pulse)", "", 1, true),
        new("P-102.START", TagKind.Coil, CoilP102Start, "P-102 start command (pulse)", "", 1, true),
        new("P-102.STOP", TagKind.Coil, CoilP102Stop, "P-102 stop command (pulse)", "", 1, true),
        new("MV-201.OPN_CMD", TagKind.Coil, CoilMv201Open, "MV-201 open command (manual)", "", 1, true),
        new("MV-201.CLS_CMD", TagKind.Coil, CoilMv201Close, "MV-201 close command (manual)", "", 1, true),
        new("MV-202.OPN_CMD", TagKind.Coil, CoilMv202Open, "MV-202 open command (manual)", "", 1, true),
        new("MV-202.CLS_CMD", TagKind.Coil, CoilMv202Close, "MV-202 close command (manual)", "", 1, true),
        new("ALM.RESET", TagKind.Coil, CoilAlarmReset, "Alarm reset / acknowledge all", "", 1, true),
        new("ESD.CMD", TagKind.Coil, CoilEStop, "Emergency stop", "", 1, true),

        new("P-101.RUN", TagKind.Discrete, DiP101Running, "P-101 running feedback", "", 1, false),
        new("P-102.RUN", TagKind.Discrete, DiP102Running, "P-102 running feedback", "", 1, false),
        new("P-101.FLT", TagKind.Discrete, DiP101Fault, "P-101 fault", "", 1, false),
        new("P-102.FLT", TagKind.Discrete, DiP102Fault, "P-102 fault", "", 1, false),
        new("MV-201.ZSO", TagKind.Discrete, DiMv201OpenLs, "MV-201 open limit switch", "", 1, false),
        new("MV-201.ZSC", TagKind.Discrete, DiMv201ClosedLs, "MV-201 closed limit switch", "", 1, false),
        new("MV-202.ZSO", TagKind.Discrete, DiMv202OpenLs, "MV-202 open limit switch", "", 1, false),
        new("MV-202.ZSC", TagKind.Discrete, DiMv202ClosedLs, "MV-202 closed limit switch", "", 1, false),
        new("ESD.STS", TagKind.Discrete, DiEStop, "Emergency stop active", "", 1, false),
        new("COM.A.OK", TagKind.Discrete, DiChannelAHealthy, "Channel A healthy", "", 1, false),
        new("COM.B.OK", TagKind.Discrete, DiChannelBHealthy, "Channel B healthy", "", 1, false),
        new("PLC.AUTO", TagKind.Discrete, DiAutoMode, "Auto mode active", "", 1, false),
    };

    public static TagDef? Find(TagKind kind, ushort address) =>
        Tags.FirstOrDefault(t => t.Kind == kind && t.Address == address);

    public static string ModbusAddress(TagKind kind, ushort address) => kind switch
    {
        TagKind.Coil => (address + 1).ToString("00000"),
        TagKind.Discrete => (10001 + address).ToString(),
        TagKind.Input => (30001 + address).ToString(),
        _ => (40001 + address).ToString(),
    };
}

public static class Scaling
{
    public static ushort Encode(double value, double scale)
    {
        var raw = Math.Round(value * scale, MidpointRounding.AwayFromZero);
        if (raw < 0) raw = 0;
        if (raw > ushort.MaxValue) raw = ushort.MaxValue;
        return (ushort)raw;
    }

    public static double Decode(ushort raw, double scale) => raw / scale;

    /// <summary>Clamp a requested engineering value to the tag range and return the raw register value.</summary>
    public static ushort ClampToRaw(TagDef tag, double value)
    {
        var clamped = Math.Clamp(value, tag.Min, tag.Max);
        return Encode(clamped, tag.Scale);
    }
}
