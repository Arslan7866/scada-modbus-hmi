using ScadaModbusHmi.Api.Alarms;
using ScadaModbusHmi.Api.Drivers;
using ScadaModbusHmi.Api.Modbus;
using ScadaModbusHmi.Api.Runtime;
using ScadaModbusHmi.Api.Simulation;

namespace ScadaModbusHmi.Api;

public sealed record PumpDto(string Tag, bool Running, bool Fault, double Speed, double SpeedSp, double Current, double Hours, bool Duty);
public sealed record ValveDto(string Tag, double Position, double Setpoint, bool OpenLimit, bool ClosedLimit);
public sealed record ChannelDto(string Name, string Protocol, string Endpoint, string Role, string State, long Polls, long Errors, double ResponseMs, bool Active);

public sealed class PlantSnapshot
{
    public DateTime Timestamp { get; set; }
    public double Level { get; set; }
    public double LevelSp { get; set; }
    public double DischargePressure { get; set; }
    public double PressureSp { get; set; }
    public double SuctionPressure { get; set; }
    public double Flow { get; set; }
    public double Inflow { get; set; }
    public double Temperature { get; set; }
    public double TankVolume { get; set; }
    public bool AutoMode { get; set; }
    public bool EStop { get; set; }
    public int ScanTimeMs { get; set; }
    public List<PumpDto> Pumps { get; set; } = new();
    public List<ValveDto> Valves { get; set; } = new();
    public List<ChannelDto> Channels { get; set; } = new();
    public string ActiveChannel { get; set; } = "";
    public int ActiveAlarms { get; set; }
    public int UnackAlarms { get; set; }
    public string HighestSeverity { get; set; } = "None";
    public Dictionary<string, double> TrendTags { get; set; } = new();
}

public sealed class RegisterRow
{
    public string Area { get; set; } = "";
    public string Address { get; set; } = "";
    public int Offset { get; set; }
    public string Tag { get; set; } = "";
    public string Description { get; set; } = "";
    public string Unit { get; set; } = "";
    public int Raw { get; set; }
    public string Hex { get; set; } = "";
    public object? Value { get; set; }
    public bool Writable { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
}

public sealed class SnapshotBuilder
{
    private readonly ProcessImage _image;
    private readonly PlantSimulator _plant;
    private readonly AlarmEngine _alarms;
    private readonly ChannelPoller _poller;

    private readonly ModbusDataStore _storeRef;

    public SnapshotBuilder(ProcessImage image, PlantSimulator plant, AlarmEngine alarms, ChannelPoller poller, ModbusDataStore store)
    {
        _storeRef = store;
        _image = image;
        _plant = plant;
        _alarms = alarms;
        _poller = poller;
    }

    private double Ir(ushort addr, double scale)
    {
        var src = _image.Inputs;
        return addr < src.Length ? Scaling.Decode(src[addr], scale) : 0;
    }

    private bool Di(ushort addr) => addr < _image.Discretes.Length && _image.Discretes[addr];

    public PlantSnapshot Build()
    {
        var s = new PlantSnapshot
        {
            Timestamp = DateTime.UtcNow,
            Level = Ir(RegisterMap.IrLevel, 10),
            LevelSp = Scaling.Decode(_image.Holdings[RegisterMap.HrLevelSp], 10),
            DischargePressure = Ir(RegisterMap.IrDischargePressure, 100),
            PressureSp = Scaling.Decode(_image.Holdings[RegisterMap.HrPressureSp], 100),
            SuctionPressure = Ir(RegisterMap.IrSuctionPressure, 100),
            Flow = Ir(RegisterMap.IrFlow, 10),
            Inflow = Math.Round(_plant.InflowRate, 1),
            Temperature = Ir(RegisterMap.IrTemperature, 10),
            TankVolume = Ir(RegisterMap.IrTankVolume, 10),
            AutoMode = Di(RegisterMap.DiAutoMode),
            EStop = Di(RegisterMap.DiEStop),
            ScanTimeMs = (int)Ir(RegisterMap.IrScanTime, 1),
            ActiveChannel = _image.ActiveChannel,
            ActiveAlarms = _alarms.ActiveCount,
            UnackAlarms = _alarms.UnackCount,
        };

        int duty = _image.Holdings[RegisterMap.HrDutySelect];
        s.Pumps.Add(new PumpDto("P-101", Di(RegisterMap.DiP101Running), Di(RegisterMap.DiP101Fault),
            Ir(RegisterMap.IrP101Speed, 1), _image.Holdings[RegisterMap.HrP101SpeedSp], Ir(RegisterMap.IrP101Current, 10),
            Ir(RegisterMap.IrP101Hours, 1), duty != 2));
        s.Pumps.Add(new PumpDto("P-102", Di(RegisterMap.DiP102Running), Di(RegisterMap.DiP102Fault),
            Ir(RegisterMap.IrP102Speed, 1), _image.Holdings[RegisterMap.HrP102SpeedSp], Ir(RegisterMap.IrP102Current, 10),
            Ir(RegisterMap.IrP102Hours, 1), duty == 2));

        s.Valves.Add(new ValveDto("MV-201", Ir(RegisterMap.IrMv201Pos, 10), Scaling.Decode(_image.Holdings[RegisterMap.HrMv201Sp], 10),
            Di(RegisterMap.DiMv201OpenLs), Di(RegisterMap.DiMv201ClosedLs)));
        s.Valves.Add(new ValveDto("MV-202", Ir(RegisterMap.IrMv202Pos, 10), Scaling.Decode(_image.Holdings[RegisterMap.HrMv202Sp], 10),
            Di(RegisterMap.DiMv202OpenLs), Di(RegisterMap.DiMv202ClosedLs)));

        foreach (var st in _poller.Statuses)
        {
            s.Channels.Add(new ChannelDto(st.Name, st.Protocol, st.Endpoint, st.Role, st.State.ToString(), st.Polls, st.Errors,
                st.LastResponseMs, st.Name == _image.ActiveChannel));
        }

        var active = _alarms.Records.Where(r => r.IsActive).ToList();
        s.HighestSeverity = active.Count == 0 ? "None" : active.Max(r => r.Def.Severity).ToString();

        s.TrendTags = new Dictionary<string, double>
        {
            ["LT-101"] = s.Level,
            ["PT-101"] = s.DischargePressure,
            ["FT-101"] = s.Flow,
            ["TT-101"] = s.Temperature,
            ["PT-102"] = s.SuctionPressure,
            ["P-101.SPD"] = s.Pumps[0].Speed,
            ["P-102.SPD"] = s.Pumps[1].Speed,
            ["MV-201"] = s.Valves[0].Position,
            ["MV-202"] = s.Valves[1].Position,
        };
        return s;
    }

    public List<RegisterRow> Registers()
    {
        var rows = new List<RegisterRow>();
        foreach (var t in RegisterMap.Tags)
        {
            var row = new RegisterRow
            {
                Area = t.Kind switch
                {
                    TagKind.Coil => "Coil",
                    TagKind.Discrete => "Discrete Input",
                    TagKind.Input => "Input Register",
                    _ => "Holding Register",
                },
                Address = RegisterMap.ModbusAddress(t.Kind, t.Address),
                Offset = t.Address,
                Tag = t.Name,
                Description = t.Description,
                Unit = t.Unit,
                Writable = t.Writable,
                Min = t.Min,
                Max = t.Max,
            };

            if (t.Kind is TagKind.Holding or TagKind.Input)
            {
                ushort raw = _store(t.Kind, t.Address);
                row.Raw = raw;
                row.Hex = "0x" + raw.ToString("X4");
                row.Value = Math.Round(Scaling.Decode(raw, t.Scale), 2);
            }
            else
            {
                bool bit = _storeBit(t.Kind, t.Address);
                row.Raw = bit ? 1 : 0;
                row.Hex = bit ? "0x01" : "0x00";
                row.Value = bit;
            }
            rows.Add(row);
        }
        return rows;
    }

    // The inspector reads the device tables directly, while the mimic shows what the poller last received.
    private ushort _store(TagKind kind, ushort addr) => _storeRef.GetRegister(kind, addr);
    private bool _storeBit(TagKind kind, ushort addr) => _storeRef.GetBit(kind, addr);
}
