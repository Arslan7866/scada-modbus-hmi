using System.Buffers.Binary;

namespace ScadaModbusHmi.Api.Modbus;

/// <summary>
/// Modbus TCP/UDP frame handling (MBAP header + PDU). UDP uses the same MBAP framing as TCP.
/// Supported functions: 01, 02, 03, 04, 05, 06, 15, 16.
/// </summary>
public static class ModbusCodec
{
    public const byte IllegalFunction = 0x01;
    public const byte IllegalDataAddress = 0x02;
    public const byte IllegalDataValue = 0x03;

    public const int MbapLength = 7;

    /// <summary>Total frame size from the MBAP length field, or -1 if the header is incomplete.</summary>
    public static int FrameLength(ReadOnlySpan<byte> header)
    {
        if (header.Length < 6) return -1;
        return 6 + BinaryPrimitives.ReadUInt16BigEndian(header[4..]);
    }

    public static byte[] Process(ReadOnlySpan<byte> frame, ModbusDataStore store)
    {
        if (frame.Length < MbapLength + 1)
            return Array.Empty<byte>();

        ushort tid = BinaryPrimitives.ReadUInt16BigEndian(frame);
        ushort protocol = BinaryPrimitives.ReadUInt16BigEndian(frame[2..]);
        byte unit = frame[6];
        var pdu = frame[MbapLength..];
        byte fc = pdu[0];

        if (protocol != 0)
            return Array.Empty<byte>();

        if (unit != RegisterMap.UnitId && unit != 0xFF && unit != 0)
            return Exception(tid, unit, fc, 0x0B); // gateway target failed to respond

        try
        {
            var response = fc switch
            {
                0x01 => ReadBits(pdu, store, TagKind.Coil),
                0x02 => ReadBits(pdu, store, TagKind.Discrete),
                0x03 => ReadRegisters(pdu, store, TagKind.Holding),
                0x04 => ReadRegisters(pdu, store, TagKind.Input),
                0x05 => WriteSingleCoil(pdu, store),
                0x06 => WriteSingleRegister(pdu, store),
                0x0F => WriteMultipleCoils(pdu, store),
                0x10 => WriteMultipleRegisters(pdu, store),
                _ => throw new ModbusException(IllegalFunction),
            };
            return Wrap(tid, unit, response);
        }
        catch (ModbusException ex)
        {
            return Exception(tid, unit, fc, ex.Code);
        }
    }

    private static byte[] ReadBits(ReadOnlySpan<byte> pdu, ModbusDataStore store, TagKind kind)
    {
        var (start, qty) = ReadAddressAndCount(pdu);
        if (qty < 1 || qty > 2000) throw new ModbusException(IllegalDataValue);
        if (!store.IsValidRange(kind, start, qty)) throw new ModbusException(IllegalDataAddress);

        var bits = store.ReadBits(kind, start, qty);
        int byteCount = (qty + 7) / 8;
        var resp = new byte[2 + byteCount];
        resp[0] = pdu[0];
        resp[1] = (byte)byteCount;
        for (int i = 0; i < qty; i++)
            if (bits[i]) resp[2 + i / 8] |= (byte)(1 << (i % 8));
        return resp;
    }

    private static byte[] ReadRegisters(ReadOnlySpan<byte> pdu, ModbusDataStore store, TagKind kind)
    {
        var (start, qty) = ReadAddressAndCount(pdu);
        if (qty < 1 || qty > 125) throw new ModbusException(IllegalDataValue);
        if (!store.IsValidRange(kind, start, qty)) throw new ModbusException(IllegalDataAddress);

        var regs = store.ReadRegisters(kind, start, qty);
        var resp = new byte[2 + qty * 2];
        resp[0] = pdu[0];
        resp[1] = (byte)(qty * 2);
        for (int i = 0; i < qty; i++)
            BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(2 + i * 2), regs[i]);
        return resp;
    }

    private static byte[] WriteSingleCoil(ReadOnlySpan<byte> pdu, ModbusDataStore store)
    {
        var (addr, value) = ReadAddressAndCount(pdu);
        if (value != 0xFF00 && value != 0x0000) throw new ModbusException(IllegalDataValue);
        if (!store.IsValidRange(TagKind.Coil, addr, 1)) throw new ModbusException(IllegalDataAddress);
        store.WriteCoil(addr, value == 0xFF00);
        return pdu[..5].ToArray();
    }

    private static byte[] WriteSingleRegister(ReadOnlySpan<byte> pdu, ModbusDataStore store)
    {
        var (addr, value) = ReadAddressAndCount(pdu);
        if (!store.IsValidRange(TagKind.Holding, addr, 1)) throw new ModbusException(IllegalDataAddress);
        store.WriteRegister(addr, ClampRaw(addr, value));
        return pdu[..5].ToArray();
    }

    private static byte[] WriteMultipleCoils(ReadOnlySpan<byte> pdu, ModbusDataStore store)
    {
        var (start, qty) = ReadAddressAndCount(pdu);
        if (pdu.Length < 6) throw new ModbusException(IllegalDataValue);
        int byteCount = pdu[5];
        if (qty < 1 || qty > 1968 || byteCount != (qty + 7) / 8 || pdu.Length < 6 + byteCount)
            throw new ModbusException(IllegalDataValue);
        if (!store.IsValidRange(TagKind.Coil, start, qty)) throw new ModbusException(IllegalDataAddress);

        for (int i = 0; i < qty; i++)
            store.WriteCoil((ushort)(start + i), (pdu[6 + i / 8] & (1 << (i % 8))) != 0);
        return Echo(pdu, start, qty);
    }

    private static byte[] WriteMultipleRegisters(ReadOnlySpan<byte> pdu, ModbusDataStore store)
    {
        var (start, qty) = ReadAddressAndCount(pdu);
        if (pdu.Length < 6) throw new ModbusException(IllegalDataValue);
        int byteCount = pdu[5];
        if (qty < 1 || qty > 123 || byteCount != qty * 2 || pdu.Length < 6 + byteCount)
            throw new ModbusException(IllegalDataValue);
        if (!store.IsValidRange(TagKind.Holding, start, qty)) throw new ModbusException(IllegalDataAddress);

        for (int i = 0; i < qty; i++)
        {
            var addr = (ushort)(start + i);
            var value = BinaryPrimitives.ReadUInt16BigEndian(pdu[(6 + i * 2)..]);
            store.WriteRegister(addr, ClampRaw(addr, value));
        }
        return Echo(pdu, start, qty);
    }

    // Writes from the field side are limited to the engineering range of the tag, same as the HMI.
    private static ushort ClampRaw(ushort address, ushort value)
    {
        var tag = RegisterMap.Find(TagKind.Holding, address);
        if (tag is null || !tag.Writable) return value;
        return Scaling.ClampToRaw(tag, Scaling.Decode(value, tag.Scale));
    }

    private static (ushort Start, ushort Count) ReadAddressAndCount(ReadOnlySpan<byte> pdu)
    {
        if (pdu.Length < 5) throw new ModbusException(IllegalDataValue);
        return (BinaryPrimitives.ReadUInt16BigEndian(pdu[1..]), BinaryPrimitives.ReadUInt16BigEndian(pdu[3..]));
    }

    private static byte[] Echo(ReadOnlySpan<byte> pdu, ushort start, ushort qty)
    {
        var resp = new byte[5];
        resp[0] = pdu[0];
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(1), start);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(3), qty);
        return resp;
    }

    private static byte[] Wrap(ushort tid, byte unit, byte[] pdu)
    {
        var frame = new byte[MbapLength + pdu.Length];
        BinaryPrimitives.WriteUInt16BigEndian(frame, tid);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), (ushort)(pdu.Length + 1));
        frame[6] = unit;
        pdu.CopyTo(frame, MbapLength);
        return frame;
    }

    private static byte[] Exception(ushort tid, byte unit, byte fc, byte code) =>
        Wrap(tid, unit, new[] { (byte)(fc | 0x80), code });

    // Helpers for building requests, used by the channel poller and tests.
    public static byte[] BuildReadRequest(ushort tid, byte fc, ushort start, ushort qty, byte unit = RegisterMap.UnitId)
    {
        var frame = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(frame, tid);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), 6);
        frame[6] = unit;
        frame[7] = fc;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(8), start);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(10), qty);
        return frame;
    }

    public static byte[] BuildWriteSingleRegister(ushort tid, ushort address, ushort value, byte unit = RegisterMap.UnitId)
    {
        var frame = BuildReadRequest(tid, 0x06, address, value, unit);
        return frame;
    }
}

public sealed class ModbusException : Exception
{
    public byte Code { get; }
    public ModbusException(byte code) => Code = code;
}
