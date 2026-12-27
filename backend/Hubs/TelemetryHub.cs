using Microsoft.AspNetCore.SignalR;

namespace ScadaModbusHmi.Api.Hubs;

public sealed class TelemetryHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("hello", new { serverTime = DateTime.UtcNow });
        await base.OnConnectedAsync();
    }
}
