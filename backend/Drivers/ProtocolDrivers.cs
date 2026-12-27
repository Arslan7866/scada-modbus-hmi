using System.Diagnostics;
using System.Net.Sockets;

namespace ScadaModbusHmi.Api.Drivers;

public enum DriverState { Stopped, Connecting, Online, Faulted }

public sealed record DriverStatus(
    string Name,
    string Protocol,
    string Endpoint,
    string Role,
    DriverState State,
    long Polls,
    long Errors,
    double LastResponseMs,
    DateTime? LastPollUtc,
    string? LastError);

public sealed record TagReadRequest(byte Function, ushort Start, ushort Count);

public sealed record TagReadResult(ushort[] Registers, bool[] Bits);

/// <summary>
/// Protocol driver contract. A driver owns one connection to a field device and
/// answers block reads. Add a new protocol by implementing this and registering
/// it with <see cref="DriverFactory"/>.
/// </summary>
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

public sealed class DriverSettings
{
    public string Name { get; set; } = "";
    public string Protocol { get; set; } = "modbus-tcp";
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 1502;
    public byte UnitId { get; set; } = 1;
    public string Role { get; set; } = "primary";
    public int PollIntervalMs { get; set; } = 500;
    public int TimeoutMs { get; set; } = 1000;
}

public static class DriverFactory
{
    private static readonly Dictionary<string, Func<DriverSettings, IProtocolDriver>> Factories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["modbus-tcp"] = s => new ModbusTcpDriver(s),
            ["modbus-udp"] = s => new ModbusUdpDriver(s),
        };

    public static IReadOnlyCollection<string> Protocols => Factories.Keys;

    public static void Register(string protocol, Func<DriverSettings, IProtocolDriver> factory) =>
        Factories[protocol] = factory;

    public static IProtocolDriver Create(DriverSettings settings)
    {
        if (!Factories.TryGetValue(settings.Protocol, out var factory))
            throw new NotSupportedException($"No driver registered for protocol '{settings.Protocol}'");
        return factory(settings);
    }
}

internal abstract class ModbusDriverBase : IProtocolDriver
{
    protected readonly DriverSettings Settings;
    private ushort _tid;
    private long _polls;
    private long _errors;
    private double _lastMs;
    private DateTime? _lastPoll;
    private string? _lastError;
    private DriverState _state = DriverState.Stopped;

    protected ModbusDriverBase(DriverSettings settings) => Settings = settings;

    public string Name => Settings.Name;
    public abstract string Protocol { get; }
    public string Endpoint => $"{Settings.Host}:{Settings.Port}";

    public DriverStatus Status => new(Name, Protocol, Endpoint, Settings.Role, _state, _polls, _errors,
        Math.Round(_lastMs, 1), _lastPoll, _lastError);

    public abstract Task ConnectAsync(CancellationToken ct);
    protected abstract Task<byte[]> TransactAsync(byte[] request, CancellationToken ct);
    public abstract void Disconnect();

    protected void SetState(DriverState state, string? error = null)
    {
        _state = state;
        if (error != null) _lastError = error;
    }

    public async Task<TagReadResult> ReadAsync(TagReadRequest request, CancellationToken ct)
    {
        var tid = unchecked(++_tid);
        var frame = Modbus.ModbusCodec.BuildReadRequest(tid, request.Function, request.Start, request.Count, Settings.UnitId);
        var sw = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Settings.TimeoutMs);
            var response = await TransactAsync(frame, timeout.Token);
            var result = ParseReadResponse(response, request);
            _polls++;
            _lastMs = sw.Elapsed.TotalMilliseconds;
            _lastPoll = DateTime.UtcNow;
            _state = DriverState.Online;
            _lastError = null;
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _errors++;
            _state = DriverState.Faulted;
            _lastError = ex is OperationCanceledException ? "response timeout" : ex.Message;
            Disconnect();
            throw;
        }
    }

    internal static TagReadResult ParseReadResponse(byte[] response, TagReadRequest request)
    {
        if (response.Length < 9) throw new IOException("short Modbus response");
        byte fc = response[7];
        if ((fc & 0x80) != 0) throw new IOException($"Modbus exception 0x{response[8]:X2}");
        if (fc != request.Function) throw new IOException("function code mismatch");
        int byteCount = response[8];
        if (response.Length < 9 + byteCount) throw new IOException("truncated Modbus response");

        if (fc is 0x03 or 0x04)
        {
            var regs = new ushort[byteCount / 2];
            for (int i = 0; i < regs.Length; i++)
                regs[i] = (ushort)((response[9 + i * 2] << 8) | response[10 + i * 2]);
            return new TagReadResult(regs, Array.Empty<bool>());
        }

        var bits = new bool[request.Count];
        for (int i = 0; i < request.Count; i++)
            bits[i] = (response[9 + i / 8] & (1 << (i % 8))) != 0;
        return new TagReadResult(Array.Empty<ushort>(), bits);
    }

    public virtual ValueTask DisposeAsync()
    {
        Disconnect();
        return ValueTask.CompletedTask;
    }
}

internal sealed class ModbusTcpDriver : ModbusDriverBase
{
    private TcpClient? _client;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public ModbusTcpDriver(DriverSettings settings) : base(settings) { }
    public override string Protocol => "modbus-tcp";

    public override async Task ConnectAsync(CancellationToken ct)
    {
        if (_client?.Connected == true) return;
        SetState(DriverState.Connecting);
        var client = new TcpClient { NoDelay = true };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Settings.TimeoutMs);
        await client.ConnectAsync(Settings.Host, Settings.Port, timeout.Token);
        _client = client;
        SetState(DriverState.Online);
    }

    protected override async Task<byte[]> TransactAsync(byte[] request, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await ConnectAsync(ct);
            var stream = _client!.GetStream();
            await stream.WriteAsync(request, ct);

            var header = new byte[6];
            await ReadExact(stream, header, ct);
            int len = Modbus.ModbusCodec.FrameLength(header) - 6;
            var rest = new byte[len];
            await ReadExact(stream, rest, ct);
            return header.Concat(rest).ToArray();
        }
        finally
        {
            _lock.Release();
        }
    }

    private static async Task ReadExact(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset), ct);
            if (n == 0) throw new IOException("connection closed by device");
            offset += n;
        }
    }

    public override void Disconnect()
    {
        _client?.Dispose();
        _client = null;
    }
}

internal sealed class ModbusUdpDriver : ModbusDriverBase
{
    private UdpClient? _udp;

    public ModbusUdpDriver(DriverSettings settings) : base(settings) { }
    public override string Protocol => "modbus-udp";

    public override Task ConnectAsync(CancellationToken ct)
    {
        if (_udp == null)
        {
            _udp = new UdpClient();
            _udp.Connect(Settings.Host, Settings.Port);
            SetState(DriverState.Online);
        }
        return Task.CompletedTask;
    }

    protected override async Task<byte[]> TransactAsync(byte[] request, CancellationToken ct)
    {
        await ConnectAsync(ct);
        await _udp!.SendAsync(request, ct);
        var result = await _udp.ReceiveAsync(ct);
        return result.Buffer;
    }

    public override void Disconnect()
    {
        _udp?.Dispose();
        _udp = null;
    }
}
