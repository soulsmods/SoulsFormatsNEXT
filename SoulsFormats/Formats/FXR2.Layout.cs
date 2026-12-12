using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SoulsFormats
{
    public sealed partial class FXR2
    {
        // A decoded value or pointer at a record boundary, followed by any undecoded bytes.
        // Pointers reference parts so the writer can assign fresh offsets to the whole graph.
        private sealed class Part
        {
            public int Length;
            public Action<BinaryWriterEx> WriteValue;
            public object CurveData;
            public Part Target;
            public long SourceOffset;
            public int ReferenceCount;
            public string Reservation;
            public byte[] OpaqueTail = Array.Empty<byte>();
        }

        private sealed class Layout
        {
            private readonly long tableOffset;
            private readonly uint auxiliaryType;
            private readonly Part rootPointer;
            private readonly Part auxiliaryPointer;
            private readonly SortedDictionary<long, Part> parts = new SortedDictionary<long, Part>();
            private readonly List<Part> pointers = new List<Part>();
            private readonly List<Part> relocationSlots;
            private readonly List<Part> nodeRecords;
            private Part[] dataParts;
            private byte[] trailer;

            public long[] NodeOffsets { get; }
            public Dictionary<long, uint> NodeTypes { get; }

            public Layout(BinaryReaderEx br, long tableOffset, long rootOffset, uint auxiliaryType,
                long auxiliaryOffset, int relocationCount, int nodeCount)
            {
                this.tableOffset = tableOffset;
                this.auxiliaryType = auxiliaryType;
                rootPointer = AddPointer(8, rootOffset);
                if (auxiliaryOffset != 0)
                    auxiliaryPointer = AddPointer(0x20, auxiliaryOffset);

                // The root and auxiliary pointers are also represented in the header, regardless
                // of whether they occur in the on-disk relocation list.
                br.Position = tableOffset;
                relocationSlots = new List<Part>(relocationCount);
                var seenSlots = new HashSet<long>();
                for (int i = 0; i < relocationCount; i++)
                {
                    long slot = br.ReadInt64();
                    if (slot != 8 && slot != 0x20)
                        CheckDataRange(slot, 8);
                    if (!seenSlots.Add(slot))
                        throw new InvalidDataException("Duplicate FXR2 relocation slot.");

                    relocationSlots.Add(AddPointer(slot, br.GetInt64(slot)));
                }

                NodeOffsets = new long[nodeCount];
                NodeTypes = new Dictionary<long, uint>(nodeCount);
                nodeRecords = new List<Part>(nodeCount);
                for (int i = 0; i < nodeCount; i++)
                {
                    long offset = br.ReadInt64();
                    CheckDataRange(offset, 4);
                    if (!NodeTypes.TryAdd(offset, br.GetUInt32(offset)))
                        throw new InvalidDataException("Duplicate FXR2 node offset.");

                    NodeOffsets[i] = offset;
                    nodeRecords.Add(GetPart(offset));
                }

                trailer = br.ReadBytes(checked((int)(br.Length - br.Position)));
                GetPart(HeaderSize);
            }

            // Find the referenced node or payload without interpreting an unregistered integer as a pointer.
            public bool TryGetPointer(long slot, out long target)
            {
                if (parts.TryGetValue(slot, out Part part) && part.Target != null)
                {
                    target = part.Target.SourceOffset;
                    return true;
                }
                target = 0;
                return false;
            }

            public void CheckDataRange(long offset, long length)
            {
                CheckRange(offset, length, HeaderSize, tableOffset);
            }

            // Register the span occupied by a decoded value so its source bytes can be discarded.
            public void SetValue(long offset, int length, Action<BinaryWriterEx> write)
            {
                CheckDataRange(offset, length);
                Part part = GetPart(offset);
                if (part.Length != 0)
                    throw new InvalidDataException("Overlapping FXR2 records.");

                part.Length = length;
                part.WriteValue = write;
            }

            public bool IsUnshared(long offset)
            {
                return parts[offset].ReferenceCount == 1;
            }

            // Referenced arrays can be shared, so all typed readers of an array use the same values.
            public List<T> ReadArray<T>(long offset, int itemSize, int count, Func<List<T>> read,
                Action<BinaryWriterEx, List<T>> write)
            {
                long length = (long)count * itemSize;
                CheckDataRange(offset, length);
                Part part = GetPart(offset);
                if (part.CurveData is List<T> shared && part.Length == length)
                    return shared;

                List<T> values = read();
                SetValue(offset, checked((int)length), bw => write(bw, values));
                part.CurveData = values;
                return values;
            }

            // Only bytes outside decoded records and pointers are retained verbatim.
            public void ReadOpaqueData(BinaryReaderEx br)
            {
                var data = parts.Where(entry => entry.Key >= HeaderSize).ToArray();
                dataParts = new Part[data.Length];
                for (int i = 0; i < data.Length; i++)
                {
                    long offset = data[i].Key;
                    Part part = data[i].Value;
                    long end = i + 1 < data.Length ? data[i + 1].Key : tableOffset;
                    long tail = offset + part.Length;
                    CheckRange(tail, 0, offset, end);
                    part.OpaqueTail = br.GetBytes(tail, checked((int)(end - tail)));
                    dataParts[i] = part;
                }
            }

            public void Write(BinaryWriterEx bw)
            {
                var offsets = new Dictionary<Part, long>(dataParts.Length + 2);
                bw.WriteASCII("FXR\0");
                bw.WriteUInt16(0);
                bw.WriteUInt16(2);
                WritePart(rootPointer);
                bw.ReserveUInt32("TableOffset");
                bw.WriteInt32(relocationSlots.Count);
                bw.WriteInt32(nodeRecords.Count);
                bw.WriteUInt32(auxiliaryType);
                if (auxiliaryPointer == null)
                    bw.WriteInt64(0);
                else
                    WritePart(auxiliaryPointer);

                // Emit records and arrays, then resolve pointers and write the two tables.
                foreach (Part part in dataParts)
                    WritePart(part);
                foreach (Part pointer in pointers)
                    bw.FillInt64(pointer.Reservation, offsets[pointer.Target]);

                bw.FillUInt32("TableOffset", checked((uint)bw.Position));
                foreach (Part slot in relocationSlots)
                    bw.WriteInt64(offsets[slot]);
                foreach (Part node in nodeRecords)
                    bw.WriteInt64(offsets[node]);
                bw.WriteBytes(trailer);

                void WritePart(Part part)
                {
                    long start = bw.Position;
                    offsets.Add(part, start);
                    if (part.Target != null)
                    {
                        bw.ReserveInt64(part.Reservation);
                    }
                    else if (part.WriteValue != null)
                    {
                        part.WriteValue(bw);
                        // A resized time array can change the alignment of later records.
                        int padding = (int)((part.Length - (bw.Position - start)) & 15);
                        bw.WritePattern(padding, 0);
                    }
                    bw.WriteBytes(part.OpaqueTail);
                }
            }

            // Anchor relocation targets and later use their written positions, even for opaque records.
            private Part AddPointer(long slot, long target)
            {
                CheckDataRange(target, 1);
                Part part = GetPart(slot);
                if (part.Target == null)
                {
                    part.Target = GetPart(target);
                    part.Target.ReferenceCount++;
                    part.Length = 8;
                    part.Reservation = $"Pointer[{pointers.Count}]";
                    pointers.Add(part);
                }
                return part;
            }

            private Part GetPart(long offset)
            {
                if (!parts.TryGetValue(offset, out Part part))
                {
                    part = new Part { SourceOffset = offset };
                    parts.Add(offset, part);
                }
                return part;
            }
        }
    }
}
