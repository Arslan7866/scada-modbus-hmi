using Microsoft.AspNetCore.SignalR;
using ScadaModbusHmi.Api.Alarms;
using ScadaModbusHmi.Api.Drivers;
using ScadaModbusHmi.Api.Historian;
using ScadaModbusHmi.Api.Hubs;
using ScadaModbusHmi.Api.Modbus;
using ScadaModbusHmi.Api.Simulation;

namespace ScadaModbusHmi.Api.Runtime;

/// <summary>Latest values read back from the PLC through the active polling channel.</summary>
public sealed class ProcessImage
{
    public ushort[] Inputs { get; set; } = new ushort[RegisterMap.InputCount];
    public ushort[] Holdings { get; set; } = new ushort[RegisterMap.HoldingCount];
    public bool[] Discretes { get; set; } = new bool[RegisterMap.DiscreteCount];
    public bool[] Coils { get; set; } = new bool[RegisterMap.CoilCount];
    public string ActiveChannel { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>
/// Redundant polling: channel A (Modbus TCP) is primary, channel B (Modbus UDP) is standby.
/// If the primary fails three polls in a row the standby takes over, and the poller
/// switches back once the primary answers again.
/// </summary>
public sealed class ChannelPoller : BackgroundService
{
    private readonly List<(IProtocolDriver Driver, DriverSettings Settings)> _channels = new();
    private readonly ProcessImage _image;
    private readonly ModbusDataStore _store;
    private readonly AlarmEngine _alarms;
    private readonly ILogger<ChannelPoller> _log;
    private readonly Dictionary<string, int> _failStreak = new();
    private int _active;
    private int _primaryProbe;

    public ChannelPoller(IConfiguration config, ProcessImage image, ModbusDataStore store, AlarmEngine alarms, ILogger<ChannelPoller> log)
    {
        _image = image;
        _store = store;
        _alarms = alarms;
        _log = log;

        var settings = config.GetSection("Drivers").Get<List<DriverSettings>>() ?? new List<DriverSettings>
        {
            new() { Name = "CH-A", Protocol = "modbus-tcp", Port = config.GetValue("Modbus:TcpPort", 1502), Role = "primary", PollIntervalMs = 500 },
            new() { Name = "CH-B", Protocol = "modbus-udp", Port = config.GetValue("Modbus:UdpPort", 1503), Role = "standby", PollIntervalMs = 1000 },
        };
        foreach (var s in settings)
            _channels.Add((DriverFactory.Create(s), s));
    }

    public IReadOnlyList<DriverStatus> Statuses => _channels.Select(c => c.Driver.Status).ToList();
    public string ActiveChannel => _channels.Count == 0 ? "" : _channels[_active].Driver.Name;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // give the Modbus listeners a moment to bind
        await Task.Delay(500, ct);
        var lastStandby = DateTime.MinValue;

        while (!ct.IsCancellationRequested)
        {
            var (driver, settings) = _channels[_active];
            bool ok = await PollOnce(driver, ct);
            if (ok)
            {
                _failStreak[driver.Name] = 0;
                _image.ActiveChannel = driver.Name;
            }
            else
            {
                int streak = _failStreak.GetValueOrDefault(driver.Name) + 1;
                _failStreak[driver.Name] = streak;
                if (streak >= 3 && _channels.Count > 1)
                {
                    int next = (_active + 1) % _channels.Count;
                    _alarms.LogEvent(driver.Name, "COMM", $"{driver.Name} failed {streak} polls, switching to {_channels[next].Driver.Name}");
                    _active = next;
                }
            }

            // standby channel is polled at its own slower rate so its health is known before a switch
            for (int i = 0; i < _channels.Count; i++)
            {
                if (i == _active) continue;
                var (sb, ss) = _channels[i];
                if ((DateTime.UtcNow - lastStandby).TotalMilliseconds >= ss.PollIntervalMs)
                {
                    await PollOnce(sb, ct, updateImage: false);
                    lastStandby = DateTime.UtcNow;
                }
            }

            // when running on standby, probe the primary and fail back when it is healthy
            if (_active != 0 && ++_primaryProbe >= 10)
            {
                _primaryProbe = 0;
                if (await PollOnce(_channels[0].Driver, ct, updateImage: false))
                {
                    _alarms.LogEvent(_channels[0].Driver.Name, "COMM", $"{_channels[0].Driver.Name} is back, switching to primary");
                    _active = 0;
                }
            }

            UpdateChannelRegisters();
            await Task.Delay(settings.PollIntervalMs, ct);
        }
    }

    private async Task<bool> PollOnce(IProtocolDriver driver, CancellationToken ct, bool updateImage = true)
    {
        try
        {
            var inputs = await driver.ReadAsync(new TagReadRequest(0x04, 0, RegisterMap.InputCount), ct);
            var holdings = await driver.ReadAsync(new TagReadRequest(0x03, 0, RegisterMap.HoldingCount), ct);
            var discretes = await driver.ReadAsync(new TagReadRequest(0x02, 0, RegisterMap.DiscreteCount), ct);
            var coils = await driver.ReadAsync(new TagReadRequest(0x01, 0, RegisterMap.CoilCount), ct);
            if (updateImage)
            {
                _image.Inputs = inputs.Registers;
                _image.Holdings = holdings.Registers;
                _image.Discretes = discretes.Bits;
                _image.Coils = coils.Bits;
                _image.UpdatedUtc = DateTime.UtcNow;
            }
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.LogDebug("Poll on {Driver} failed: {Message}", driver.Name, ex.Message);
            return false;
        }
    }

    private void UpdateChannelRegisters()
    {
        if (_channels.Count > 0)
        {
            var a = _channels[0].Driver.Status;
            _store.SetRegister(TagKind.Input, RegisterMap.IrChannelAStatus, (ushort)(a.State == DriverState.Online ? 1 : 0));
            _store.SetRegister(TagKind.Input, RegisterMap.IrChannelAPolls, (ushort)(a.Polls % 65536));
            _store.SetBit(TagKind.Discrete, RegisterMap.DiChannelAHealthy, a.State == DriverState.Online);
        }
        if (_channels.Count > 1)
        {
            var b = _channels[1].Driver.Status;
            bool online = b.State == DriverState.Online;
            _store.SetRegister(TagKind.Input, RegisterMap.IrChannelBStatus, (ushort)(!online ? 0 : _active == 1 ? 1 : 2));
            _store.SetRegister(TagKind.Input, RegisterMap.IrChannelBPolls, (ushort)(b.Polls % 65536));
            _store.SetBit(TagKind.Discrete, RegisterMap.DiChannelBHealthy, online);
            _alarms.Evaluate("COM.B.FAIL", online ? 0 : 1, DateTime.UtcNow);
        }
    }
}

/// <summary>Runs the PLC scan at 100 ms.</summary>
public sealed class PlcScanService : BackgroundService
{
    private readonly PlantSimulator _plant;
    public PlcScanService(PlantSimulator plant) => _plant = plant;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        while (await timer.WaitForNextTickAsync(ct))
            _plant.Scan();
    }
}

/// <summary>Logs historian samples every second and pushes telemetry to the HMI clients.</summary>
public sealed class TelemetryBroadcastService : BackgroundService
{
    private readonly ProcessImage _image;
    private readonly HistorianStore _historian;
    private readonly IHubContext<TelemetryHub> _hub;
    private readonly SnapshotBuilder _snapshots;
    private int _seconds;

    public TelemetryBroadcastService(ProcessImage image, HistorianStore historian, IHubContext<TelemetryHub> hub, SnapshotBuilder snapshots)
    {
        _image = image;
        _historian = historian;
        _hub = hub;
        _snapshots = snapshots;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(ct))
        {
            var snapshot = _snapshots.Build();
            await _hub.Clients.All.SendAsync("telemetry", snapshot, ct);

            if (++_seconds % 2 == 0)
            {
                var now = DateTime.UtcNow;
                foreach (var (tag, value) in snapshot.TrendTags)
                    _historian.Add(now, tag, value);
                _historian.Flush();
            }
            if (_seconds % 7200 == 0)
                _historian.Prune(DateTime.UtcNow.AddDays(-2));
        }
    }
}
