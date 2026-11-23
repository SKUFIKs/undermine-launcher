using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UnderMine.Core.Game
{
    /// <summary>
    /// Minimal big-endian NBT reader/writer. Minecraft stores the client server list in
    /// <c>servers.dat</c> as an uncompressed NBT compound, so only the standard tag types are
    /// needed here. Keeping the model generic lets us preserve fields written by the game
    /// (icons, acceptTextures, future additions) when the launcher adds its own server.
    /// </summary>
    internal static class Nbt
    {
        private const int MaxCollectionLength = 1_000_000;
        private const int MaxByteArrayLength = 16 * 1024 * 1024;

        public static NbtCompound Read(Stream stream)
        {
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);

            var type = reader.ReadByte();
            if (type != NbtTag.TCompound)
                throw new InvalidDataException($"Unexpected NBT root tag type {type}.");

            ReadString(reader);
            var root = ReadPayload(NbtTag.TCompound, reader) as NbtCompound
                       ?? throw new InvalidDataException("NBT root is not a compound.");
            return root;
        }

        public static byte[] Write(NbtCompound root)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(NbtTag.TCompound);
                WriteString(writer, string.Empty);
                root.WritePayload(writer);
            }
            return stream.ToArray();
        }

        internal static void WriteString(BinaryWriter writer, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            if (bytes.Length > ushort.MaxValue)
                throw new InvalidDataException("NBT string is too long.");

            Span<byte> length = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)bytes.Length);
            writer.Write(length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            var length = ReadUInt16(reader);
            var bytes = ReadBytes(reader, length);
            return Encoding.UTF8.GetString(bytes);
        }

        private static NbtTag ReadPayload(byte type, BinaryReader reader)
        {
            switch (type)
            {
                case NbtTag.TByte:
                    return new NbtByte(reader.ReadSByte());

                case NbtTag.TShort:
                    return new NbtShort(ReadInt16(reader));

                case NbtTag.TInt:
                    return new NbtInt(ReadInt32(reader));

                case NbtTag.TLong:
                    return new NbtLong(ReadInt64(reader));

                case NbtTag.TFloat:
                    return new NbtFloat(ReadSingle(reader));

                case NbtTag.TDouble:
                    return new NbtDouble(ReadDouble(reader));

                case NbtTag.TByteArray:
                {
                    var length = ReadCollectionLength(reader, MaxByteArrayLength);
                    return new NbtByteArray(ReadBytes(reader, length));
                }

                case NbtTag.TString:
                    return new NbtString(ReadString(reader));

                case NbtTag.TList:
                {
                    var elementType = reader.ReadByte();
                    var length = ReadCollectionLength(reader, MaxCollectionLength);
                    var list = new NbtList(elementType);
                    for (var i = 0; i < length; i++)
                        list.Add(ReadPayload(elementType, reader));
                    return list;
                }

                case NbtTag.TCompound:
                {
                    var compound = new NbtCompound();
                    while (true)
                    {
                        var childType = reader.ReadByte();
                        if (childType == NbtTag.TEnd)
                            break;

                        var name = ReadString(reader);
                        compound.Children.Add(new NbtNamedTag(name, ReadPayload(childType, reader)));
                    }
                    return compound;
                }

                case NbtTag.TIntArray:
                {
                    var length = ReadCollectionLength(reader, MaxCollectionLength);
                    var values = new int[length];
                    for (var i = 0; i < length; i++)
                        values[i] = ReadInt32(reader);
                    return new NbtIntArray(values);
                }

                case NbtTag.TLongArray:
                {
                    var length = ReadCollectionLength(reader, MaxCollectionLength);
                    var values = new long[length];
                    for (var i = 0; i < length; i++)
                        values[i] = ReadInt64(reader);
                    return new NbtLongArray(values);
                }

                default:
                    throw new InvalidDataException($"Unknown NBT tag type {type}.");
            }
        }

        private static int ReadCollectionLength(BinaryReader reader, int max)
        {
            var length = ReadInt32(reader);
            if (length < 0 || length > max)
                throw new InvalidDataException($"Invalid NBT collection length {length}.");
            return length;
        }

        private static byte[] ReadBytes(BinaryReader reader, int count)
        {
            var bytes = reader.ReadBytes(count);
            if (bytes.Length != count)
                throw new EndOfStreamException("Unexpected end of NBT data.");
            return bytes;
        }

        private static ushort ReadUInt16(BinaryReader reader)
            => BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(reader, 2));

        private static short ReadInt16(BinaryReader reader)
            => BinaryPrimitives.ReadInt16BigEndian(ReadBytes(reader, 2));

        private static int ReadInt32(BinaryReader reader)
            => BinaryPrimitives.ReadInt32BigEndian(ReadBytes(reader, 4));

        private static long ReadInt64(BinaryReader reader)
            => BinaryPrimitives.ReadInt64BigEndian(ReadBytes(reader, 8));

        private static float ReadSingle(BinaryReader reader)
            => BinaryPrimitives.ReadSingleBigEndian(ReadBytes(reader, 4));

        private static double ReadDouble(BinaryReader reader)
            => BinaryPrimitives.ReadDoubleBigEndian(ReadBytes(reader, 8));

        internal static void WriteInt16(BinaryWriter writer, short value)
        {
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteInt16BigEndian(buffer, value);
            writer.Write(buffer);
        }

        internal static void WriteInt32(BinaryWriter writer, int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            writer.Write(buffer);
        }

        internal static void WriteInt64(BinaryWriter writer, long value)
        {
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(buffer, value);
            writer.Write(buffer);
        }

        internal static void WriteSingle(BinaryWriter writer, float value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteSingleBigEndian(buffer, value);
            writer.Write(buffer);
        }

        internal static void WriteDouble(BinaryWriter writer, double value)
        {
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteDoubleBigEndian(buffer, value);
            writer.Write(buffer);
        }
    }

    internal abstract class NbtTag
    {
        public const byte TEnd = 0;
        public const byte TByte = 1;
        public const byte TShort = 2;
        public const byte TInt = 3;
        public const byte TLong = 4;
        public const byte TFloat = 5;
        public const byte TDouble = 6;
        public const byte TByteArray = 7;
        public const byte TString = 8;
        public const byte TList = 9;
        public const byte TCompound = 10;
        public const byte TIntArray = 11;
        public const byte TLongArray = 12;

        public abstract byte Type { get; }

        public abstract void WritePayload(BinaryWriter writer);
    }

    internal sealed class NbtNamedTag
    {
        public NbtNamedTag(string name, NbtTag tag)
        {
            Name = name;
            Tag = tag;
        }

        public string Name { get; }
        public NbtTag Tag { get; }
    }

    internal sealed class NbtByte : NbtTag
    {
        public NbtByte(sbyte value) => Value = value;

        public sbyte Value { get; }
        public override byte Type => TByte;

        public override void WritePayload(BinaryWriter writer) => writer.Write(Value);
    }

    internal sealed class NbtShort : NbtTag
    {
        public NbtShort(short value) => Value = value;

        public short Value { get; }
        public override byte Type => TShort;

        public override void WritePayload(BinaryWriter writer) => Nbt.WriteInt16(writer, Value);
    }

    internal sealed class NbtInt : NbtTag
    {
        public NbtInt(int value) => Value = value;

        public int Value { get; }
        public override byte Type => TInt;

        public override void WritePayload(BinaryWriter writer) => Nbt.WriteInt32(writer, Value);
    }

    internal sealed class NbtLong : NbtTag
    {
        public NbtLong(long value) => Value = value;

        public long Value { get; }
        public override byte Type => TLong;

        public override void WritePayload(BinaryWriter writer) => Nbt.WriteInt64(writer, Value);
    }

    internal sealed class NbtFloat : NbtTag
    {
        public NbtFloat(float value) => Value = value;

        public float Value { get; }
        public override byte Type => TFloat;

        public override void WritePayload(BinaryWriter writer) => Nbt.WriteSingle(writer, Value);
    }

    internal sealed class NbtDouble : NbtTag
    {
        public NbtDouble(double value) => Value = value;

        public double Value { get; }
        public override byte Type => TDouble;

        public override void WritePayload(BinaryWriter writer) => Nbt.WriteDouble(writer, Value);
    }

    internal sealed class NbtByteArray : NbtTag
    {
        public NbtByteArray(byte[] value) => Value = value;

        public byte[] Value { get; }
        public override byte Type => TByteArray;

        public override void WritePayload(BinaryWriter writer)
        {
            Nbt.WriteInt32(writer, Value.Length);
            writer.Write(Value);
        }
    }

    internal sealed class NbtString : NbtTag
    {
        public NbtString(string value) => Value = value;

        public string Value { get; }
        public override byte Type => TString;

        public override void WritePayload(BinaryWriter writer) => Nbt.WriteString(writer, Value);
    }

    internal sealed class NbtList : NbtTag
    {
        public NbtList(byte elementType) => ElementType = elementType;

        public byte ElementType { get; }
        public List<NbtTag> Items { get; } = new();
        public override byte Type => TList;

        public void Add(NbtTag tag)
        {
            if (tag.Type != ElementType)
                throw new ArgumentException("NBT list element type mismatch.", nameof(tag));
            Items.Add(tag);
        }

        public override void WritePayload(BinaryWriter writer)
        {
            writer.Write(ElementType);
            Nbt.WriteInt32(writer, Items.Count);
            foreach (var item in Items)
                item.WritePayload(writer);
        }
    }

    internal sealed class NbtCompound : NbtTag
    {
        public List<NbtNamedTag> Children { get; } = new();
        public override byte Type => TCompound;

        public NbtTag? Get(string name)
        {
            foreach (var child in Children)
            {
                if (string.Equals(child.Name, name, StringComparison.Ordinal))
                    return child.Tag;
            }
            return null;
        }

        public void Set(string name, NbtTag tag)
        {
            for (var i = 0; i < Children.Count; i++)
            {
                if (!string.Equals(Children[i].Name, name, StringComparison.Ordinal))
                    continue;

                Children[i] = new NbtNamedTag(name, tag);
                return;
            }
            Children.Add(new NbtNamedTag(name, tag));
        }

        public override void WritePayload(BinaryWriter writer)
        {
            foreach (var child in Children)
            {
                writer.Write(child.Tag.Type);
                Nbt.WriteString(writer, child.Name);
                child.Tag.WritePayload(writer);
            }
            writer.Write(TEnd);
        }
    }

    internal sealed class NbtIntArray : NbtTag
    {
        public NbtIntArray(int[] value) => Value = value;

        public int[] Value { get; }
        public override byte Type => TIntArray;

        public override void WritePayload(BinaryWriter writer)
        {
            Nbt.WriteInt32(writer, Value.Length);
            foreach (var value in Value)
                Nbt.WriteInt32(writer, value);
        }
    }

    internal sealed class NbtLongArray : NbtTag
    {
        public NbtLongArray(long[] value) => Value = value;

        public long[] Value { get; }
        public override byte Type => TLongArray;

        public override void WritePayload(BinaryWriter writer)
        {
            Nbt.WriteInt32(writer, Value.Length);
            foreach (var value in Value)
                Nbt.WriteInt64(writer, value);
        }
    }
}
