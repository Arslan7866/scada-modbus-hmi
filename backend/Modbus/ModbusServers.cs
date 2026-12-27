using System.Net;
using System.Net.Sockets;

namespace ScadaModbusHmi.Api.Modbus;

public sealed class ModbusServerStats
{
    private long _requests;
    private long _exceptions;
    private int _clients;

    public long Requests => Interlocked.Read(ref _requests);
    public long Exceptions => Interlocked.Read(ref _exceptions);
    public int Clients => _clients;
    public DateTime? LastRequestUtc { get; private set; }

    public void Request(bool exception)
    {
        Interlocked.Increment(ref _requests);
        if (exception) Interlocked.Increment(ref _exceptions);
        LastRequestUtc = DateTime.UtcNow;
    }

    public void ClientConnected() => Interlocked.Increment(ref _clients);
    public void ClientDisconnected() => Interlocked.Decrement(ref _clients);
}

public sealed class ModbusTcpServer : BackgroundService
{
    private readonly ModbusDataStore _store;
    private readonly ILogger<ModbusTcpServer> _log;
    private readonly int _port;
    public ModbusServerStats Stats { get; } = new();

    public ModbusTcpServer(ModbusDataStore store, IConfiguration config, ILogger<ModbusTcpServer> log)
    {
        _store = store;
        _log = log;
        _port = config.GetValue("Modbus:TcpPort", 1502);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var listener = new TcpListener(IPAddress.Any, _port);
        listener.Start();
        _log.LogInformation("Modbus TCP server listening on port {Port}", _port);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stoppingToken);
                _ = Task.Run(() => HandleClient(client, stoppingToken), stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            listener.Stop();
        }
    }

    private async Task HandleClient(TcpClient client, CancellationToken ct)
    {
        Stats.ClientConnected();
        client.NoDelay = true;
        var remote = client.Client.RemoteEndPoint?.ToString();
        _log.LogInformation("Modbus TCP client connected from {Remote}", remote);

        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[260];
                var pending = new List<byte>(512);

                while (!ct.IsCancellationRequested)
                {
                    int n = await stream.ReadAsync(buffer, ct);
                    if (n == 0) break;
                    pending.AddRange(buffer.AsSpan(0, n).ToArray());

                    while (pending.Count >= 6)
                    {
                        int frameLen = ModbusCodec.FrameLength(pending.ToArray().AsSpan(0, 6));
                        if (frameLen < 8 || frameLen > 260)
                        {
                            _log.LogWarning("Bad MBAP length {Length} from {Remote}, closing", frameLen, remote);
                            return;
                        }
                        if (pending.Count < frameLen) break;

                        var frame = pending.GetRange(0, frameLen).ToArray();
                        pending.RemoveRange(0, frameLen);

                        var response = ModbusCodec.Process(frame, _store);
                        if (response.Length == 0) continue;
                        Stats.Request(response.Length > 7 && (response[7] & 0x80) != 0);
                        await stream.WriteAsync(response, ct);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException)
        {
        }
        finally
        {
            Stats.ClientDisconnected();
            _log.LogInformation("Modbus TCP client {Remote} disconnected", remote);
        }
    }
}

public sealed class ModbusUdpServer : BackgroundService
{
    private readonly ModbusDataStore _store;
    private readonly ILogger<ModbusUdpServer> _log;
    private readonly int _port;
    public ModbusServerStats Stats { get; } = new();

    public ModbusUdpServer(ModbusDataStore store, IConfiguration config, ILogger<ModbusUdpServer> log)
    {
        _store = store;
        _log = log;
        _port = config.GetValue("Modbus:UdpPort", 1503);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, _port));
        _log.LogInformation("Modbus UDP server listening on port {Port}", _port);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var datagram = await udp.ReceiveAsync(stoppingToken);
                var response = ModbusCodec.Process(datagram.Buffer, _store);
                if (response.Length == 0) continue;
                Stats.Request(response.Length > 7 && (response[7] & 0x80) != 0);
                await udp.SendAsync(response, datagram.RemoteEndPoint, stoppingToken);
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException ex)
            {
                _log.LogWarning("Modbus UDP socket error: {Message}", ex.Message);
            }
        }
    }
}
