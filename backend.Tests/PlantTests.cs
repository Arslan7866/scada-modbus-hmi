using ScadaModbusHmi.Api.Alarms;
using ScadaModbusHmi.Api.Drivers;
using ScadaModbusHmi.Api.Historian;
using ScadaModbusHmi.Api.Modbus;
using ScadaModbusHmi.Api.Simulation;

namespace ScadaModbusHmi.Tests;

public class ModbusCodecTests
{
    private static ModbusDataStore StoreWithInputs()
    {
        var store = new ModbusDataStore();
        store.SetRegister(TagKind.Input, 0, 635);
        store.SetRegister(TagKind.Input, 1, 452);
        store.SetRegister(TagKind.Input, 2, 61);
        store.SetBit(TagKind.Discrete, 0, true);
        store.SetBit(TagKind.Discrete, 9, true);
        return store;
    }

    [Fact]
    public void ReadInputRegisters_ReturnsBigEndianValues()
    {
        var store = StoreWithInputs();
        var request = ModbusCodec.BuildReadRequest(0x1234, 0x04, 0, 3);

        var response = ModbusCodec.Process(request, store);

        Assert.Equal(9 + 6, response.Length);
        Assert.Equal(0x12, response[0]);
        Assert.Equal(0x34, response[1]);
        Assert.Equal(9, response[5]);
        Assert.Equal(0x04, response[7]);
        Assert.Equal(6, response[8]);
        Assert.Equal(635, (response[9] << 8) | response[10]);
        Assert.Equal(452, (response[11] << 8) | response[12]);
        Assert.Equal(61, (response[13] << 8) | response[14]);
    }

    [Fact]
    public void ReadDiscreteInputs_PacksBitsLsbFirst()
    {
        var store = StoreWithInputs();
        var response = ModbusCodec.Process(ModbusCodec.BuildReadRequest(1, 0x02, 0, 10), store);

        Assert.Equal(2, response[8]);
        Assert.Equal(0b0000_0001, response[9]);
        Assert.Equal(0b0000_0010, response[10]);
    }

    [Fact]
    public void ReadBeyondTable_ReturnsIllegalDataAddress()
    {
        var store = StoreWithInputs();
        var response = ModbusCodec.Process(ModbusCodec.BuildReadRequest(7, 0x03, 10, 20), store);

        Assert.Equal(0x83, response[7]);
        Assert.Equal(ModbusCodec.IllegalDataAddress, response[8]);
    }

    [Fact]
    public void UnsupportedFunction_ReturnsIllegalFunction()
    {
        var store = StoreWithInputs();
        var response = ModbusCodec.Process(ModbusCodec.BuildReadRequest(7, 0x07, 0, 1), store);

        Assert.Equal(0x87, response[7]);
        Assert.Equal(ModbusCodec.IllegalFunction, response[8]);
    }

    [Fact]
    public void WriteSingleRegister_UpdatesHoldingRegister()
    {
        var store = new ModbusDataStore();
        var response = ModbusCodec.Process(ModbusCodec.BuildWriteSingleRegister(9, RegisterMap.HrP101SpeedSp, 2400), store);

        Assert.Equal(0x06, response[7]);
        Assert.Equal(2400, store.GetRegister(TagKind.Holding, RegisterMap.HrP101SpeedSp));
    }

    [Fact]
    public void WriteSingleCoil_RejectsInvalidValue()
    {
        var store = new ModbusDataStore();
        var request = ModbusCodec.BuildWriteSingleRegister(9, 0, 0x1234);
        request[7] = 0x05;

        var response = ModbusCodec.Process(request, store);

        Assert.Equal(0x85, response[7]);
        Assert.Equal(ModbusCodec.IllegalDataValue, response[8]);
    }

    [Fact]
    public void WriteMultipleRegisters_WritesEachAddress()
    {
        var store = new ModbusDataStore();
        // FC16, start 2, count 2, bytes 4: 1800, 1900
        var frame = new byte[] { 0, 1, 0, 0, 0, 11, 1, 0x10, 0, 2, 0, 2, 4, 0x07, 0x08, 0x07, 0x6C };

        var response = ModbusCodec.Process(frame, store);

        Assert.Equal(0x10, response[7]);
        Assert.Equal(1800, store.GetRegister(TagKind.Holding, 2));
        Assert.Equal(1900, store.GetRegister(TagKind.Holding, 3));
    }

    [Fact]
    public void DriverParser_DecodesRegisterResponse()
    {
        var store = StoreWithInputs();
        var request = new TagReadRequest(0x04, 0, 3);
        var response = ModbusCodec.Process(ModbusCodec.BuildReadRequest(3, 0x04, 0, 3), store);

        var parsed = ModbusDriverBaseAccessor.Parse(response, request);

        Assert.Equal(new ushort[] { 635, 452, 61 }, parsed.Registers);
    }
}

// ModbusDriverBase is internal, the parser is exercised through the public result path via InternalsVisibleTo.
internal static class ModbusDriverBaseAccessor
{
    public static TagReadResult Parse(byte[] response, TagReadRequest request) =>
        ModbusDriverBase.ParseReadResponse(response, request);
}

public class ScalingTests
{
    [Theory]
    [InlineData(63.5, 10, 635)]
    [InlineData(4.52, 100, 452)]
    [InlineData(21.44, 10, 214)]
    [InlineData(-3, 10, 0)]
    public void Encode_ScalesAndRounds(double value, double scale, ushort expected)
    {
        Assert.Equal(expected, Scaling.Encode(value, scale));
    }

    [Fact]
    public void Decode_ReturnsEngineeringValue()
    {
        Assert.Equal(4.52, Scaling.Decode(452, 100), 3);
    }

    [Fact]
    public void ModbusAddress_UsesConventionalNumbering()
    {
        Assert.Equal("40001", RegisterMap.ModbusAddress(TagKind.Holding, 0));
        Assert.Equal("30005", RegisterMap.ModbusAddress(TagKind.Input, 4));
        Assert.Equal("00001", RegisterMap.ModbusAddress(TagKind.Coil, 0));
        Assert.Equal("10003", RegisterMap.ModbusAddress(TagKind.Discrete, 2));
    }
}

public class SetpointClampTests
{
    [Fact]
    public void LevelSetpoint_IsClampedToRange()
    {
        var tag = RegisterMap.Find(TagKind.Holding, RegisterMap.HrLevelSp)!;
        Assert.Equal(900, Scaling.ClampToRaw(tag, 140));
        Assert.Equal(100, Scaling.ClampToRaw(tag, 2));
        Assert.Equal(655, Scaling.ClampToRaw(tag, 65.5));
    }

    [Fact]
    public void ModbusWrite_AboveRange_IsClampedInRegister()
    {
        var store = new ModbusDataStore();
        // pressure setpoint 12.00 bar, max is 7.00
        ModbusCodec.Process(ModbusCodec.BuildWriteSingleRegister(1, RegisterMap.HrPressureSp, 1200), store);

        Assert.Equal(700, store.GetRegister(TagKind.Holding, RegisterMap.HrPressureSp));
    }

    [Fact]
    public void HmiSetpointWrite_IsClampedAndLogged()
    {
        var store = new ModbusDataStore();
        var alarms = new AlarmEngine(AlarmEngine.DefaultDefinitions());
        var plant = new PlantSimulator(store, alarms);

        plant.WriteSetpoint("LT-101.SP", 97, "TEST");

        Assert.Equal(90, plant.LevelSp);
        Assert.Contains(alarms.Events(10), e => e.Type == "SP" && e.User == "TEST");
    }

    [Fact]
    public void SpeedSetpoint_IsClampedToMotorLimit()
    {
        var store = new ModbusDataStore();
        var plant = new PlantSimulator(store, new AlarmEngine(AlarmEngine.DefaultDefinitions()));

        plant.WriteSetpoint("P-101.SPD_SP", 4000, "TEST");

        Assert.Equal(2950, store.GetRegister(TagKind.Holding, RegisterMap.HrP101SpeedSp));
    }
}

public class AlarmEngineTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private static AlarmEngine Engine() => new(AlarmEngine.DefaultDefinitions());

    private static AlarmRecord Get(AlarmEngine e, string id) => e.Records.Single(r => r.Def.Id == id);

    [Fact]
    public void HighAlarm_RaisesWhenLimitReached()
    {
        var e = Engine();
        e.Evaluate("LT-101.H", 84.9, T0);
        Assert.Equal(AlarmState.Normal, Get(e, "LT-101.H").State);

        e.Evaluate("LT-101.H", 85.0, T0.AddSeconds(1));
        Assert.Equal(AlarmState.UnackActive, Get(e, "LT-101.H").State);
        Assert.Equal(1, e.UnackCount);
    }

    [Fact]
    public void Acknowledge_MovesToAckActive_ThenNormalOnReturn()
    {
        var e = Engine();
        e.Evaluate("PT-101.H", 7.0, T0);
        Assert.True(e.Acknowledge("PT-101.H", "OP1", T0.AddSeconds(5)));
        Assert.Equal(AlarmState.AckActive, Get(e, "PT-101.H").State);

        e.Evaluate("PT-101.H", 6.7, T0.AddSeconds(6)); // inside deadband, stays active
        Assert.Equal(AlarmState.AckActive, Get(e, "PT-101.H").State);

        e.Evaluate("PT-101.H", 6.6, T0.AddSeconds(7)); // below 6.8 - 0.15
        Assert.Equal(AlarmState.Normal, Get(e, "PT-101.H").State);
    }

    [Fact]
    public void ReturnBeforeAck_StaysUnackClearedUntilAcknowledged()
    {
        var e = Engine();
        e.Evaluate("LT-101.L", 20, T0);
        e.Evaluate("LT-101.L", 27, T0.AddSeconds(10));
        Assert.Equal(AlarmState.UnackCleared, Get(e, "LT-101.L").State);
        Assert.True(Get(e, "LT-101.L").NeedsAck);

        e.Acknowledge("LT-101.L", "OP1", T0.AddSeconds(20));
        Assert.Equal(AlarmState.Normal, Get(e, "LT-101.L").State);
    }

    [Fact]
    public void Deadband_PreventsChatterAroundLimit()
    {
        var e = Engine();
        e.Evaluate("TT-101.H", 32.2, T0);
        e.Evaluate("TT-101.H", 31.8, T0.AddSeconds(1)); // above 32 - 0.5
        Assert.Equal(AlarmState.UnackActive, Get(e, "TT-101.H").State);

        e.Evaluate("TT-101.H", 31.4, T0.AddSeconds(2));
        Assert.Equal(AlarmState.UnackCleared, Get(e, "TT-101.H").State);
    }

    [Fact]
    public void Retrigger_FromUnackCleared_GoesBackToUnackActive()
    {
        var e = Engine();
        e.Evaluate("LT-101.HH", 93, T0);
        e.Evaluate("LT-101.HH", 90, T0.AddSeconds(1));
        e.Evaluate("LT-101.HH", 92.5, T0.AddSeconds(2));
        Assert.Equal(AlarmState.UnackActive, Get(e, "LT-101.HH").State);
    }

    [Fact]
    public void AcknowledgeAll_AcksOnlyPendingAlarms()
    {
        var e = Engine();
        e.Evaluate("LT-101.H", 86, T0);
        e.Evaluate("PT-101.HH", 7.8, T0);
        e.Acknowledge("PT-101.HH", "OP1", T0);

        Assert.Equal(1, e.AcknowledgeAll("OP2", T0.AddSeconds(3)));
        Assert.Equal(0, e.UnackCount);
        Assert.False(e.Acknowledge("LT-101.L", "OP2", T0));
    }

    [Fact]
    public void DisabledCondition_DoesNotRaise()
    {
        var e = Engine();
        e.Evaluate("FT-101.L", 0, T0, enabled: false);
        Assert.Equal(AlarmState.Normal, Get(e, "FT-101.L").State);
    }

    [Fact]
    public void Events_AreRecordedNewestFirst()
    {
        var e = Engine();
        e.Evaluate("LT-101.H", 86, T0);
        e.Acknowledge("LT-101.H", "OP1", T0.AddSeconds(1));

        var events = e.Events(10);
        Assert.Equal("ACK", events[0].Type);
        Assert.Equal("ALARM", events[1].Type);
    }
}

public class HistorianTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"hist-{Guid.NewGuid():N}.db");
    private readonly HistorianStore _store;

    public HistorianTests()
    {
        _store = new HistorianStore(_path);
        _store.Initialize();
    }

    [Fact]
    public void Query_ReturnsOnlyRequestedTagAndRange()
    {
        var t0 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 120; i++)
        {
            _store.Add(t0.AddSeconds(i), "LT-101", 60 + i * 0.1);
            _store.Add(t0.AddSeconds(i), "PT-101", 4.5);
        }
        _store.Flush();

        var series = _store.Query("LT-101", t0.AddSeconds(10), t0.AddSeconds(19));

        Assert.Equal(10, series.Points.Count);
        Assert.Equal(61.0, series.Points[0].Value, 3);
        Assert.Equal(240, _store.SampleCount());
    }

    [Fact]
    public void Query_DownsamplesLongRanges()
    {
        var t0 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 3000; i++)
            _store.Add(t0.AddSeconds(i), "FT-101", 50 + Math.Sin(i / 50.0) * 5);
        _store.Flush();

        var series = _store.Query("FT-101", t0, t0.AddSeconds(3000), maxPoints: 300);

        Assert.Equal(300, series.Points.Count);
        Assert.All(series.Points, p => Assert.InRange(p.Value, 44.5, 55.5));
    }

    [Fact]
    public void Prune_RemovesOldSamples()
    {
        var t0 = DateTime.UtcNow.AddHours(-5);
        _store.Add(t0, "LT-101", 50);
        _store.Add(DateTime.UtcNow, "LT-101", 51);
        _store.Flush();

        _store.Prune(DateTime.UtcNow.AddHours(-1));

        Assert.Equal(1, _store.SampleCount());
    }

    public void Dispose()
    {
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_path)) File.Delete(_path);
    }
}

public class PlantSimulatorTests
{
    [Fact]
    public void Scan_MapsProcessValuesToInputRegisters()
    {
        var store = new ModbusDataStore();
        var plant = new PlantSimulator(store, new AlarmEngine(AlarmEngine.DefaultDefinitions()));

        for (int i = 0; i < 20; i++) plant.Scan();

        var level = Scaling.Decode(store.GetRegister(TagKind.Input, RegisterMap.IrLevel), 10);
        Assert.InRange(level, 40, 90);
        Assert.True(store.GetBit(TagKind.Discrete, RegisterMap.DiP101Running));
        Assert.True(store.GetRegister(TagKind.Input, RegisterMap.IrP101Speed) > 1000);
    }

    [Fact]
    public void PumpStopCoil_StopsPump()
    {
        var store = new ModbusDataStore();
        var plant = new PlantSimulator(store, new AlarmEngine(AlarmEngine.DefaultDefinitions()));
        plant.Scan();

        store.WriteCoil(RegisterMap.CoilP101Stop, true);
        for (int i = 0; i < 60; i++) plant.Scan();

        Assert.False(plant.P101.Running);
        Assert.True(plant.P101.Speed < 100);
        Assert.False(store.GetBit(TagKind.Coil, RegisterMap.CoilP101Stop));
    }

    [Fact]
    public void DriverFactory_KnowsBuiltInProtocols()
    {
        Assert.Contains("modbus-tcp", DriverFactory.Protocols);
        Assert.Contains("modbus-udp", DriverFactory.Protocols);
        var driver = DriverFactory.Create(new DriverSettings { Name = "X", Protocol = "modbus-udp" });
        Assert.Equal("modbus-udp", driver.Protocol);
        Assert.Throws<NotSupportedException>(() => DriverFactory.Create(new DriverSettings { Protocol = "dnp3" }));
    }
}
