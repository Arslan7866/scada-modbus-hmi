using Microsoft.Data.Sqlite;

namespace ScadaModbusHmi.Api.Historian;

public sealed record HistoryPoint(DateTime Timestamp, double Value);

public sealed record HistorySeries(string Tag, IReadOnlyList<HistoryPoint> Points);

/// <summary>SQLite historian. Samples are buffered and written once per second in one transaction.</summary>
public sealed class HistorianStore : IDisposable
{
    private readonly string _connectionString;
    private readonly object _gate = new();
    private readonly List<(long Ts, string Tag, double Value)> _buffer = new();
    private SqliteConnection? _conn;

    public HistorianStore(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
    }

    public void Initialize()
    {
        _conn = new SqliteConnection(_connectionString);
        _conn.Open();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS samples (
                ts INTEGER NOT NULL,
                tag TEXT NOT NULL,
                value REAL NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_samples_tag_ts ON samples(tag, ts);
            CREATE TABLE IF NOT EXISTS audit (
                ts INTEGER NOT NULL,
                source TEXT NOT NULL,
                type TEXT NOT NULL,
                message TEXT NOT NULL,
                user TEXT
            );";
        cmd.ExecuteNonQuery();
    }

    public void Add(DateTime ts, string tag, double value)
    {
        lock (_gate) _buffer.Add((new DateTimeOffset(ts).ToUnixTimeMilliseconds(), tag, value));
    }

    public void Flush()
    {
        List<(long, string, double)> batch;
        lock (_gate)
        {
            if (_buffer.Count == 0) return;
            batch = new(_buffer);
            _buffer.Clear();
        }
        if (_conn is null) return;

        lock (_gate)
        {
            using var tx = _conn.BeginTransaction();
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO samples (ts, tag, value) VALUES ($ts, $tag, $value)";
            var pTs = cmd.CreateParameter(); pTs.ParameterName = "$ts"; cmd.Parameters.Add(pTs);
            var pTag = cmd.CreateParameter(); pTag.ParameterName = "$tag"; cmd.Parameters.Add(pTag);
            var pVal = cmd.CreateParameter(); pVal.ParameterName = "$value"; cmd.Parameters.Add(pVal);
            foreach (var (ts, tag, value) in batch)
            {
                pTs.Value = ts;
                pTag.Value = tag;
                pVal.Value = value;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void WriteAudit(DateTime ts, string source, string type, string message, string? user)
    {
        if (_conn is null) return;
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO audit (ts, source, type, message, user) VALUES ($ts, $s, $t, $m, $u)";
            cmd.Parameters.AddWithValue("$ts", new DateTimeOffset(ts).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$s", source);
            cmd.Parameters.AddWithValue("$t", type);
            cmd.Parameters.AddWithValue("$m", message);
            cmd.Parameters.AddWithValue("$u", (object?)user ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public HistorySeries Query(string tag, DateTime from, DateTime to, int maxPoints = 600)
    {
        var raw = new List<HistoryPoint>();
        if (_conn is null) return new HistorySeries(tag, raw);
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT ts, value FROM samples WHERE tag = $tag AND ts >= $from AND ts <= $to ORDER BY ts";
            cmd.Parameters.AddWithValue("$tag", tag);
            cmd.Parameters.AddWithValue("$from", new DateTimeOffset(from).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$to", new DateTimeOffset(to).ToUnixTimeMilliseconds());
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                raw.Add(new HistoryPoint(DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)).UtcDateTime, reader.GetDouble(1)));
            }
        }
        return new HistorySeries(tag, Downsample(raw, maxPoints));
    }

    /// <summary>Bucket average so long ranges stay light for the trend chart.</summary>
    public static List<HistoryPoint> Downsample(List<HistoryPoint> points, int maxPoints)
    {
        if (maxPoints <= 0 || points.Count <= maxPoints) return points;
        var result = new List<HistoryPoint>(maxPoints);
        double bucket = (double)points.Count / maxPoints;
        for (int b = 0; b < maxPoints; b++)
        {
            int start = (int)(b * bucket);
            int end = Math.Min(points.Count, (int)((b + 1) * bucket));
            if (end <= start) end = start + 1;
            double sum = 0;
            for (int i = start; i < end; i++) sum += points[i].Value;
            result.Add(new HistoryPoint(points[start].Timestamp, Math.Round(sum / (end - start), 3)));
        }
        return result;
    }

    public long SampleCount()
    {
        if (_conn is null) return 0;
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM samples";
            return (long)(cmd.ExecuteScalar() ?? 0L);
        }
    }

    /// <summary>Drop samples older than the retention window.</summary>
    public void Prune(DateTime olderThan)
    {
        if (_conn is null) return;
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM samples WHERE ts < $ts";
            cmd.Parameters.AddWithValue("$ts", new DateTimeOffset(olderThan).ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose() => _conn?.Dispose();
}
