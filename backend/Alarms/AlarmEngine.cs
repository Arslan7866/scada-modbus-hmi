namespace ScadaModbusHmi.Api.Alarms;

public enum AlarmState
{
    Normal,
    UnackActive,
    AckActive,
    UnackCleared,
}

public enum AlarmSeverity { Low, Medium, High, Critical }

public enum LimitDirection { High, Low }

public sealed record AlarmDefinition(
    string Id,
    string Tag,
    string Condition,
    string Message,
    AlarmSeverity Severity,
    LimitDirection Direction,
    double Limit,
    double Deadband,
    string Unit);

public sealed class AlarmRecord
{
    public required AlarmDefinition Def { get; init; }
    public AlarmState State { get; set; } = AlarmState.Normal;
    public DateTime? RaisedAt { get; set; }
    public DateTime? ClearedAt { get; set; }
    public DateTime? AckedAt { get; set; }
    public string? AckedBy { get; set; }
    public double Value { get; set; }

    public bool IsActive => State is AlarmState.UnackActive or AlarmState.AckActive;
    public bool NeedsAck => State is AlarmState.UnackActive or AlarmState.UnackCleared;
}

public sealed record AlarmEvent(DateTime Timestamp, string Source, string Type, string Message, string? User);

/// <summary>
/// ISA-18.2 style alarm state machine per limit:
/// Normal -> UnackActive on trip, UnackActive -> AckActive on ack,
/// UnackActive -> UnackCleared when the process returns past the deadband,
/// AckActive -> Normal on return, UnackCleared -> Normal on ack.
/// </summary>
public sealed class AlarmEngine
{
    private readonly object _gate = new();
    private readonly Dictionary<string, AlarmRecord> _records = new();
    private readonly LinkedList<AlarmEvent> _events = new();
    private const int MaxEvents = 500;

    public event Action? Changed;

    public AlarmEngine(IEnumerable<AlarmDefinition> definitions)
    {
        foreach (var d in definitions)
            _records[d.Id] = new AlarmRecord { Def = d };
    }

    public static List<AlarmDefinition> DefaultDefinitions() => new()
    {
        new("LT-101.HH", "LT-101", "HH", "T-101 tank level high high", AlarmSeverity.Critical, LimitDirection.High, 92, 1.0, "%"),
        new("LT-101.H", "LT-101", "H", "T-101 tank level high", AlarmSeverity.High, LimitDirection.High, 85, 1.0, "%"),
        new("LT-101.L", "LT-101", "L", "T-101 tank level low", AlarmSeverity.High, LimitDirection.Low, 25, 1.0, "%"),
        new("LT-101.LL", "LT-101", "LL", "T-101 tank level low low, pump dry run risk", AlarmSeverity.Critical, LimitDirection.Low, 15, 1.0, "%"),
        new("PT-101.HH", "PT-101", "HH", "Discharge pressure high high", AlarmSeverity.Critical, LimitDirection.High, 7.6, 0.15, "bar"),
        new("PT-101.H", "PT-101", "H", "Discharge pressure high", AlarmSeverity.Medium, LimitDirection.High, 6.8, 0.15, "bar"),
        new("PT-101.L", "PT-101", "L", "Discharge pressure low", AlarmSeverity.Medium, LimitDirection.Low, 2.0, 0.15, "bar"),
        new("FT-101.L", "FT-101", "L", "Discharge flow low with pump running", AlarmSeverity.Medium, LimitDirection.Low, 20, 3, "m3/h"),
        new("TT-101.H", "TT-101", "H", "Tank temperature high", AlarmSeverity.Low, LimitDirection.High, 32, 0.5, "°C"),
        new("TT-101.HH", "TT-101", "HH", "Tank temperature high high", AlarmSeverity.High, LimitDirection.High, 38, 0.5, "°C"),
        new("P-101.FLT", "P-101", "FLT", "P-101 drive fault", AlarmSeverity.High, LimitDirection.High, 0.5, 0, ""),
        new("P-102.FLT", "P-102", "FLT", "P-102 drive fault", AlarmSeverity.High, LimitDirection.High, 0.5, 0, ""),
        new("COM.B.FAIL", "COM-B", "FAIL", "Modbus channel B not responding", AlarmSeverity.Low, LimitDirection.High, 0.5, 0, ""),
    };

    public IReadOnlyList<AlarmRecord> Records
    {
        get { lock (_gate) return _records.Values.ToList(); }
    }

    public void Evaluate(string id, double value, DateTime now, bool enabled = true)
    {
        bool changed = false;
        lock (_gate)
        {
            if (!_records.TryGetValue(id, out var rec)) return;
            rec.Value = value;
            var d = rec.Def;

            bool trip = enabled && (d.Direction == LimitDirection.High ? value >= d.Limit : value <= d.Limit);
            bool returned = !enabled || (d.Direction == LimitDirection.High
                ? value < d.Limit - d.Deadband
                : value > d.Limit + d.Deadband);

            switch (rec.State)
            {
                case AlarmState.Normal:
                    if (trip)
                    {
                        rec.State = AlarmState.UnackActive;
                        rec.RaisedAt = now;
                        rec.ClearedAt = null;
                        rec.AckedAt = null;
                        rec.AckedBy = null;
                        AddEvent(now, d.Tag, "ALARM", $"{d.Message} ({Format(value, d)})", null);
                        changed = true;
                    }
                    break;
                case AlarmState.UnackActive:
                    if (returned)
                    {
                        rec.State = AlarmState.UnackCleared;
                        rec.ClearedAt = now;
                        AddEvent(now, d.Tag, "RTN", $"{d.Message} returned to normal", null);
                        changed = true;
                    }
                    break;
                case AlarmState.AckActive:
                    if (returned)
                    {
                        rec.State = AlarmState.Normal;
                        rec.ClearedAt = now;
                        AddEvent(now, d.Tag, "RTN", $"{d.Message} returned to normal", null);
                        changed = true;
                    }
                    break;
                case AlarmState.UnackCleared:
                    if (trip)
                    {
                        rec.State = AlarmState.UnackActive;
                        rec.RaisedAt = now;
                        AddEvent(now, d.Tag, "ALARM", $"{d.Message} ({Format(value, d)})", null);
                        changed = true;
                    }
                    break;
            }
        }
        if (changed) Changed?.Invoke();
    }

    public bool Acknowledge(string id, string user, DateTime now)
    {
        bool changed = false;
        lock (_gate)
        {
            if (!_records.TryGetValue(id, out var rec)) return false;
            changed = AckRecord(rec, user, now);
        }
        if (changed) Changed?.Invoke();
        return changed;
    }

    public int AcknowledgeAll(string user, DateTime now)
    {
        int count = 0;
        lock (_gate)
        {
            foreach (var rec in _records.Values)
                if (AckRecord(rec, user, now)) count++;
        }
        if (count > 0) Changed?.Invoke();
        return count;
    }

    private bool AckRecord(AlarmRecord rec, string user, DateTime now)
    {
        if (rec.State == AlarmState.UnackActive)
        {
            rec.State = AlarmState.AckActive;
        }
        else if (rec.State == AlarmState.UnackCleared)
        {
            rec.State = AlarmState.Normal;
        }
        else
        {
            return false;
        }
        rec.AckedAt = now;
        rec.AckedBy = user;
        AddEvent(now, rec.Def.Tag, "ACK", $"{rec.Def.Message} acknowledged", user);
        return true;
    }

    public void LogEvent(string source, string type, string message, string? user = null)
    {
        lock (_gate) AddEvent(DateTime.UtcNow, source, type, message, user);
    }

    private void AddEvent(DateTime ts, string source, string type, string message, string? user)
    {
        _events.AddFirst(new AlarmEvent(ts, source, type, message, user));
        while (_events.Count > MaxEvents) _events.RemoveLast();
    }

    public IReadOnlyList<AlarmEvent> Events(int limit)
    {
        lock (_gate) return _events.Take(limit).ToList();
    }

    public int ActiveCount
    {
        get { lock (_gate) return _records.Values.Count(r => r.IsActive); }
    }

    public int UnackCount
    {
        get { lock (_gate) return _records.Values.Count(r => r.NeedsAck); }
    }

    private static string Format(double v, AlarmDefinition d) =>
        string.IsNullOrEmpty(d.Unit) ? v.ToString("0") : $"{v:0.0} {d.Unit}";
}
