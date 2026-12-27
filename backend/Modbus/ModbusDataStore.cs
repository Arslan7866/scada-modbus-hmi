namespace ScadaModbusHmi.Api.Modbus;

/// <summary>Raw Modbus tables shared between the simulator, the Modbus servers and the API.</summary>
public sealed class ModbusDataStore
{
    private readonly object _gate = new();
    private readonly ushort[] _holding = new ushort[RegisterMap.HoldingCount];
    private readonly ushort[] _input = new ushort[RegisterMap.InputCount];
    private readonly bool[] _coils = new bool[RegisterMap.CoilCount];
    private readonly bool[] _discrete = new bool[RegisterMap.DiscreteCount];

    public event Action<TagKind, ushort, ushort>? Written;

    public object Gate => _gate;

    public ushort[] ReadRegisters(TagKind kind, ushort start, ushort count)
    {
        var src = kind == TagKind.Input ? _input : _holding;
        if (start + count > src.Length) throw new ArgumentOutOfRangeException(nameof(start));
        lock (_gate)
        {
            var result = new ushort[count];
            Array.Copy(src, start, result, 0, count);
            return result;
        }
    }

    public bool[] ReadBits(TagKind kind, ushort start, ushort count)
    {
        var src = kind == TagKind.Discrete ? _discrete : _coils;
        if (start + count > src.Length) throw new ArgumentOutOfRangeException(nameof(start));
        lock (_gate)
        {
            var result = new bool[count];
            Array.Copy(src, start, result, 0, count);
            return result;
        }
    }

    public ushort GetRegister(TagKind kind, ushort address) => ReadRegisters(kind, address, 1)[0];
    public bool GetBit(TagKind kind, ushort address) => ReadBits(kind, address, 1)[0];

    /// <summary>Simulator side update, does not raise the Written event.</summary>
    public void SetRegister(TagKind kind, ushort address, ushort value)
    {
        var dst = kind == TagKind.Input ? _input : _holding;
        lock (_gate) dst[address] = value;
    }

    public void SetBit(TagKind kind, ushort address, bool value)
    {
        var dst = kind == TagKind.Discrete ? _discrete : _coils;
        lock (_gate) dst[address] = value;
    }

    /// <summary>Master side write (Modbus client or HMI command).</summary>
    public void WriteRegister(ushort address, ushort value)
    {
        lock (_gate) _holding[address] = value;
        Written?.Invoke(TagKind.Holding, address, value);
    }

    public void WriteCoil(ushort address, bool value)
    {
        lock (_gate) _coils[address] = value;
        Written?.Invoke(TagKind.Coil, address, (ushort)(value ? 1 : 0));
    }

    public bool IsValidRange(TagKind kind, ushort start, ushort count)
    {
        if (count == 0) return false;
        int size = kind switch
        {
            TagKind.Holding => _holding.Length,
            TagKind.Input => _input.Length,
            TagKind.Coil => _coils.Length,
            _ => _discrete.Length,
        };
        return start + count <= size;
    }
}
