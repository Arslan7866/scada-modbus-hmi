using ScadaModbusHmi.Api;
using ScadaModbusHmi.Api.Alarms;
using ScadaModbusHmi.Api.Historian;
using ScadaModbusHmi.Api.Hubs;
using ScadaModbusHmi.Api.Modbus;
using ScadaModbusHmi.Api.Runtime;
using ScadaModbusHmi.Api.Simulation;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<ModbusDataStore>();
builder.Services.AddSingleton(new AlarmEngine(AlarmEngine.DefaultDefinitions()));
builder.Services.AddSingleton<PlantSimulator>();
builder.Services.AddSingleton<ProcessImage>();
builder.Services.AddSingleton(sp =>
{
    var path = builder.Configuration.GetValue("Historian:Path", "data/historian.db")!;
    var store = new HistorianStore(path);
    store.Initialize();
    return store;
});
builder.Services.AddSingleton<SnapshotBuilder>();
builder.Services.AddSingleton<ChannelPoller>();
builder.Services.AddHostedService<PlcScanService>();
builder.Services.AddHostedService<ModbusTcpServer>();
builder.Services.AddHostedService<ModbusUdpServer>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ChannelPoller>());
builder.Services.AddHostedService<TelemetryBroadcastService>();
builder.Services.AddSignalR();

var allowedOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>()
    ?? new[] { "http://localhost:5171", "http://127.0.0.1:5171" };
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

var app = builder.Build();
app.UseCors();

var alarms = app.Services.GetRequiredService<AlarmEngine>();
var historian = app.Services.GetRequiredService<HistorianStore>();
alarms.LogEvent("PLC", "SYSTEM", "PLC runtime started, scan cycle 100 ms");
alarms.LogEvent("COM", "SYSTEM", "Modbus TCP listener started on port " + app.Configuration.GetValue("Modbus:TcpPort", 1502));
alarms.LogEvent("COM", "SYSTEM", "Modbus UDP listener started on port " + app.Configuration.GetValue("Modbus:UdpPort", 1503));
alarms.LogEvent("P-101", "CMD", "P-101 started by auto sequence", "PLC");
alarms.Changed += () =>
{
    var last = alarms.Events(1).FirstOrDefault();
    if (last != null) historian.WriteAudit(last.Timestamp, last.Source, last.Type, last.Message, last.User);
};

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", time = DateTime.UtcNow }));

app.MapGet("/api/snapshot", (SnapshotBuilder sb) => sb.Build());

app.MapGet("/api/registers", (SnapshotBuilder sb) => sb.Registers());

app.MapGet("/api/tags", () => RegisterMap.Tags.Select(t => new
{
    t.Name,
    area = t.Kind.ToString(),
    address = RegisterMap.ModbusAddress(t.Kind, t.Address),
    t.Description,
    t.Unit,
    t.Scale,
    t.Writable,
}));

app.MapPost("/api/registers/{address:int}", (int address, WriteRegisterRequest req, ModbusDataStore store, AlarmEngine engine) =>
{
    if (address < 0 || !store.IsValidRange(TagKind.Holding, (ushort)address, 1))
        return Results.NotFound(new { error = "holding register not mapped" });
    var tag = RegisterMap.Find(TagKind.Holding, (ushort)address);
    if (tag is { Writable: false })
        return Results.BadRequest(new { error = $"{tag.Name} is read only" });

    ushort raw = req.Raw ?? (tag != null ? Scaling.ClampToRaw(tag, req.Value ?? 0) : (ushort)Math.Clamp(req.Value ?? 0, 0, 65535));
    if (tag is { Writable: true })
        raw = Scaling.ClampToRaw(tag, Scaling.Decode(raw, tag.Scale));
    store.WriteRegister((ushort)address, raw);
    var user = string.IsNullOrWhiteSpace(req.User) ? "OPERATOR" : req.User;
    engine.LogEvent(tag?.Name ?? $"HR{address}", "WRITE", $"Holding register {40001 + address} written, raw {raw}", user);
    return Results.Ok(new { address, raw });
});

app.MapPost("/api/coils/{address:int}", (int address, WriteCoilRequest req, ModbusDataStore store, AlarmEngine engine) =>
{
    if (address < 0 || !store.IsValidRange(TagKind.Coil, (ushort)address, 1))
        return Results.NotFound(new { error = "coil not mapped" });
    store.WriteCoil((ushort)address, req.Value);
    var tag = RegisterMap.Find(TagKind.Coil, (ushort)address);
    engine.LogEvent(tag?.Name ?? $"C{address}", "WRITE", $"Coil {address + 1:00000} written {(req.Value ? "ON" : "OFF")}", req.User ?? "OPERATOR");
    return Results.Ok(new { address, value = req.Value });
});

app.MapPost("/api/commands/pump", (PumpCommandRequest req, PlantSimulator plant) =>
{
    if (req.Pump is not ("P-101" or "P-102"))
        return Results.BadRequest(new { error = "pump must be P-101 or P-102" });
    plant.PumpCommand(req.Pump, req.Run, req.User ?? "OPERATOR");
    return Results.Ok(new { req.Pump, req.Run });
});

app.MapPost("/api/commands/valve", (ValveCommandRequest req, PlantSimulator plant) =>
{
    if (req.Valve is not ("MV-201" or "MV-202"))
        return Results.BadRequest(new { error = "valve must be MV-201 or MV-202" });
    plant.ValveManualJog(req.Valve, req.Position, req.User ?? "OPERATOR");
    return Results.Ok(new { req.Valve, req.Position });
});

app.MapPost("/api/commands/setpoint", (SetpointRequest req, PlantSimulator plant) =>
{
    try
    {
        plant.WriteSetpoint(req.Tag, req.Value, req.User ?? "OPERATOR");
        return Results.Ok(new { req.Tag, req.Value });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapPost("/api/commands/mode", (ModeRequest req, PlantSimulator plant) =>
{
    plant.SetMode(req.Auto, req.User ?? "OPERATOR");
    return Results.Ok(new { req.Auto });
});

app.MapPost("/api/commands/duty", (DutyRequest req, PlantSimulator plant) =>
{
    plant.SetDuty(req.Pump, req.User ?? "OPERATOR");
    return Results.Ok(new { req.Pump });
});

app.MapPost("/api/commands/estop", (EStopRequest req, PlantSimulator plant) =>
{
    plant.SetEStop(req.Active, req.User ?? "OPERATOR");
    return Results.Ok(new { req.Active });
});

app.MapGet("/api/alarms", (AlarmEngine engine) => engine.Records.Select(r => new
{
    id = r.Def.Id,
    tag = r.Def.Tag,
    condition = r.Def.Condition,
    message = r.Def.Message,
    severity = r.Def.Severity.ToString(),
    limit = r.Def.Limit,
    unit = r.Def.Unit,
    state = r.State.ToString(),
    active = r.IsActive,
    needsAck = r.NeedsAck,
    value = Math.Round(r.Value, 2),
    raisedAt = r.RaisedAt,
    clearedAt = r.ClearedAt,
    ackedAt = r.AckedAt,
    ackedBy = r.AckedBy,
}));

app.MapPost("/api/alarms/{id}/ack", (string id, AckRequest? req, AlarmEngine engine) =>
{
    var ok = engine.Acknowledge(id, req?.User ?? "OPERATOR", DateTime.UtcNow);
    return ok ? Results.Ok(new { id, acknowledged = true }) : Results.Conflict(new { id, acknowledged = false });
});

app.MapPost("/api/alarms/ack-all", (AckRequest? req, AlarmEngine engine) =>
{
    var count = engine.AcknowledgeAll(req?.User ?? "OPERATOR", DateTime.UtcNow);
    return Results.Ok(new { acknowledged = count });
});

app.MapGet("/api/events", (int? limit, AlarmEngine engine) => engine.Events(Math.Clamp(limit ?? 100, 1, 500)).Select(e => new
{
    timestamp = e.Timestamp,
    source = e.Source,
    type = e.Type,
    message = e.Message,
    user = e.User,
}));

app.MapGet("/api/historian", (string? tags, int? minutes, DateTime? from, DateTime? to, int? maxPoints, HistorianStore hist) =>
{
    var end = to?.ToUniversalTime() ?? DateTime.UtcNow;
    var start = from?.ToUniversalTime() ?? end.AddMinutes(-Math.Clamp(minutes ?? 15, 1, 24 * 60));
    var tagList = (tags ?? "LT-101,PT-101,FT-101").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var series = tagList.Select(t => hist.Query(t, start, end, Math.Clamp(maxPoints ?? 600, 10, 5000)));
    return Results.Ok(new { from = start, to = end, series });
});

app.MapGet("/api/channels", (ChannelPoller poller) => poller.Statuses);

app.MapHub<TelemetryHub>("/hubs/telemetry");

app.Run();

public sealed record WriteRegisterRequest(double? Value, ushort? Raw, string? User);
public sealed record WriteCoilRequest(bool Value, string? User);
public sealed record PumpCommandRequest(string Pump, bool Run, string? User);
public sealed record ValveCommandRequest(string Valve, double Position, string? User);
public sealed record SetpointRequest(string Tag, double Value, string? User);
public sealed record ModeRequest(bool Auto, string? User);
public sealed record DutyRequest(int Pump, string? User);
public sealed record EStopRequest(bool Active, string? User);
public sealed record AckRequest(string? User);

public partial class Program { }
