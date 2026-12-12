using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace SoulsFormats
{
    /// <summary>
    /// Bloodborne's FXR version 2 effect format.
    /// </summary>
    public sealed partial class FXR2 : SoulsFile<FXR2>
    {
        private const int HeaderSize = 0x28;
        private Layout layout;
        private readonly List<Vector4CurveParameter> curves = new List<Vector4CurveParameter>();

        /// <summary>
        /// The effect ID in the root record, when the root record type is recognized.
        /// </summary>
        public uint? EffectId { get; set; }

        /// <summary>
        /// The type of the root record.
        /// </summary>
        public uint RootType { get; private set; }

        /// <summary>
        /// Effect and action calls in node table order, including calls that share an ID.
        /// </summary>
        public IReadOnlyList<Call> Calls { get; private set; } = Array.Empty<Call>();

        /// <summary>
        /// Finds calls of the specified kind with the given ID.
        /// </summary>
        public IEnumerable<Call> FindCalls(CallKind kind, ulong id)
        {
            foreach (Call call in Calls)
            {
                if (call.Kind == kind && call.Id == id)
                    yield return call;
            }
        }

        protected override bool Is(BinaryReaderEx br)
        {
            return br.Length >= 8 && br.GetASCII(0, 4) == "FXR\0"
                && br.GetUInt16(4) == 0 && br.GetUInt16(6) == 2;
        }

        protected override void Read(BinaryReaderEx br)
        {
            br.BigEndian = false;
            if (br.Length < HeaderSize || !Is(br))
                throw new InvalidDataException("Expected a little-endian FXR version 2 header.");

            // The relocation table lists pointer slots. A second table lists the nodes.
            br.Position = 8;
            long rootOffset = br.ReadInt64();
            long tableOffset = br.ReadUInt32();
            int relocationCount = br.ReadInt32();
            int nodeCount = br.ReadInt32();
            uint auxiliaryType = br.ReadUInt32();
            long auxiliaryOffset = br.ReadInt64();
            if (relocationCount < 0 || nodeCount <= 0)
                throw new InvalidDataException("Invalid FXR2 table counts.");
            CheckRange(tableOffset, ((long)relocationCount + nodeCount) * 8, HeaderSize, br.Length);

            layout = new Layout(br, tableOffset, rootOffset, auxiliaryType, auxiliaryOffset, relocationCount, nodeCount);
            if (!layout.NodeTypes.TryGetValue(rootOffset, out uint rootType))
                throw new InvalidDataException("The FXR2 root is absent from the node table.");
            RootType = rootType;

            // Both observed constructor types store the effect ID at the same position.
            if (rootType == 133 || rootType == 134)
            {
                layout.CheckDataRange(rootOffset, 12);
                EffectId = br.GetUInt32(rootOffset + 8);
                layout.SetValue(rootOffset + 8, 4, bw => bw.WriteUInt32(EffectId.Value));
            }

            // Resolve shared parameter nodes to the same object across calls.
            var parametersByOffset = new Dictionary<long, Parameter>();
            var calls = new List<Call>();
            foreach (long offset in layout.NodeOffsets)
            {
                uint type = layout.NodeTypes[offset];
                if (type == (uint)CallKind.Effect || type == (uint)CallKind.Action)
                    calls.Add(ReadCall(br, offset, (CallKind)type, parametersByOffset));
            }
            Calls = calls.AsReadOnly();
            layout.ReadOpaqueData(br);
        }

        /// <summary>
        /// Checks that edits can be represented by the loaded FXR2 records.
        /// </summary>
        public override bool Validate(out Exception ex)
        {
            if (layout == null)
            {
                ex = new InvalidOperationException("Read an FXR2 file before writing it.");
                return false;
            }

            if (EffectId.HasValue != (RootType == 133 || RootType == 134))
            {
                ex = new InvalidOperationException("The effect ID must match the FXR2 root record type.");
                return false;
            }

            foreach (Vector4CurveParameter curve in curves)
            {
                if (!curve.HasValidKeyCount)
                {
                    ex = new InvalidOperationException("FXR2 curves need matching time and value counts. "
                        + "Only existing, unshared arrays can be resized, and they must retain at least one key.");
                    return false;
                }
            }

            ex = null;
            return true;
        }

        protected override void Write(BinaryWriterEx bw)
        {
            bw.BigEndian = false;
            layout.Write(bw);
        }

        // Both container counts are retained. The first covers every parameter pointer.
        private Call ReadCall(BinaryReaderEx br, long offset, CallKind kind, Dictionary<long, Parameter> parametersByOffset)
        {
            layout.CheckDataRange(offset, 0x20);
            long container = br.GetInt64(offset + 0x10);
            var call = new Call(kind, br.GetUInt64(offset + 8));
            layout.SetValue(offset + 8, 8, bw => bw.WriteUInt64(call.Id));
            if (container == 0)
                return call;

            layout.CheckDataRange(container, 0x10);
            long parameterTable = br.GetInt64(container);
            int count = br.GetInt32(container + 8);
            int secondaryCount = br.GetInt32(container + 0xC);
            if (secondaryCount < 0 || secondaryCount > count)
                throw new InvalidDataException("Invalid FXR2 parameter counts.");
            if (count == 0)
                return call;

            layout.CheckDataRange(parameterTable, (long)count * 8);
            var parameters = new Parameter[count];
            for (int i = 0; i < count; i++)
            {
                long slot = parameterTable + (long)i * 8;
                if (!layout.TryGetPointer(slot, out long node))
                    throw new InvalidDataException("An FXR2 parameter pointer is missing from the relocation table.");
                if (!layout.NodeTypes.TryGetValue(node, out uint type))
                    throw new InvalidDataException("An FXR2 parameter points outside the node table.");
                if (!parametersByOffset.TryGetValue(node, out Parameter parameter))
                {
                    parameter = ReadParameter(br, node, type);
                    parametersByOffset.Add(node, parameter);
                }
                parameters[i] = parameter;
            }

            call.SecondaryParameterCount = secondaryCount;
            call.Parameters = Array.AsReadOnly(parameters);
            return call;
        }

        // FXR2 scalar and curve nodes have version-specific tags and layouts.
        private Parameter ReadParameter(BinaryReaderEx br, long node, uint type)
        {
            switch (type)
            {
                case 1:
                    layout.CheckDataRange(node, 12);
                    var integer = new Int32Parameter(br.GetInt32(node + 8));
                    layout.SetValue(node + 8, 4, bw => bw.WriteInt32(integer.Value));
                    return integer;
                case 7:
                    layout.CheckDataRange(node, 12);
                    var scalar = new Float32Parameter(br.GetSingle(node + 8));
                    layout.SetValue(node + 8, 4, bw => bw.WriteSingle(scalar.Value));
                    return scalar;
                case 19:
                    return ReadCurve(br, node);
                default:
                    return new Parameter(type);
            }
        }

        // Type 19 stores separate arrays for key times and four-component values.
        private Vector4CurveParameter ReadCurve(BinaryReaderEx br, long node)
        {
            layout.CheckDataRange(node, 0x20);
            long count = br.GetInt64(node + 0x18);
            if (count < 0 || count > int.MaxValue)
                throw new InvalidDataException("Invalid FXR2 curve key count.");

            var times = new List<float>();
            var values = new List<Vector4>();
            bool canResize = false;
            if (count != 0)
            {
                if (!layout.TryGetPointer(node + 8, out long timesOffset)
                    || !layout.TryGetPointer(node + 0x10, out long valuesOffset))
                    throw new InvalidDataException("An FXR2 curve array is missing from the relocation table.");

                int keyCount = (int)count;
                times = layout.ReadArray(timesOffset, 4, keyCount,
                    () => new List<float>(br.GetSingles(timesOffset, keyCount)),
                    (bw, data) => bw.WriteSingles(data));
                values = layout.ReadArray(valuesOffset, 16, keyCount, ReadVectors, WriteVectors);
                canResize = layout.IsUnshared(timesOffset) && layout.IsUnshared(valuesOffset);

                List<Vector4> ReadVectors()
                {
                    var result = new List<Vector4>(keyCount);
                    br.StepIn(valuesOffset);
                    for (int i = 0; i < keyCount; i++)
                        result.Add(br.ReadVector4());
                    br.StepOut();
                    return result;
                }

                static void WriteVectors(BinaryWriterEx bw, List<Vector4> data)
                {
                    foreach (Vector4 value in data)
                        bw.WriteVector4(value);
                }
            }

            var curve = new Vector4CurveParameter(times, values, canResize);
            layout.SetValue(node + 0x18, 8, bw => bw.WriteInt64(curve.Values.Count));
            curves.Add(curve);
            return curve;
        }

        private static void CheckRange(long offset, long size, long minimum, long end)
        {
            if (offset < minimum || size < 0 || offset > end || size > end - offset)
                throw new InvalidDataException($"FXR2 data at offset 0x{offset:X} is outside the expected range.");
        }

        /// <summary>
        /// FXR2 node tags used for effect and action calls.
        /// </summary>
        public enum CallKind : uint
        {
            /// <summary>An effect call.</summary>
            Effect = 37,

            /// <summary>An action call.</summary>
            Action = 38,
        }

        /// <summary>
        /// Observed behavior of identified call parameters.
        /// </summary>
        public enum ParameterRole
        {
            /// <summary>A parameter whose role has not been determined.</summary>
            Unknown,

            /// <summary>A parameter associated with visible draw distance. Its individual role and units are unresolved.</summary>
            DrawDistance,

            /// <summary>A color curve whose RGB components affect emitted brightness.</summary>
            LightColorCurve,
        }

        /// <summary>
        /// One effect or action call in the node table.
        /// </summary>
        public sealed class Call
        {
            /// <summary>The kind of call.</summary>
            public CallKind Kind { get; }

            /// <summary>The call ID within the format.</summary>
            public ulong Id { get; set; }

            /// <summary>The parameter container's secondary count, whose meaning is unresolved.</summary>
            public int SecondaryParameterCount { get; internal set; }

            /// <summary>The parameters in their original order, indexed from zero.</summary>
            public IReadOnlyList<Parameter> Parameters { get; internal set; } = Array.Empty<Parameter>();

            internal Call(CallKind kind, ulong id)
            {
                Kind = kind;
                Id = id;
            }

            /// <summary>
            /// Gets the observed role of the parameter at the specified index for this call.
            /// </summary>
            public ParameterRole GetParameterRole(int index)
            {
                uint type = Parameters[index].NodeType;
                if (Kind == CallKind.Effect && Id == 2117 && type == 1 && (index == 5 || index == 6))
                    return ParameterRole.DrawDistance;
                if (Kind == CallKind.Action && Id == 24 && type == 19 && (index == 0 || index == 1))
                    return ParameterRole.LightColorCurve;
                return ParameterRole.Unknown;
            }
        }

        /// <summary>
        /// A parameter referenced by one or more calls. Unknown parameter types retain their binary records.
        /// </summary>
        public class Parameter
        {
            /// <summary>FXR2 node tag of the parameter.</summary>
            public uint NodeType { get; }

            internal Parameter(uint type)
            {
                NodeType = type;
            }
        }

        /// <summary>
        /// A type-1 integer parameter.
        /// </summary>
        public sealed class Int32Parameter : Parameter
        {
            /// <summary>The stored value.</summary>
            public int Value { get; set; }

            internal Int32Parameter(int value) : base(1)
            {
                Value = value;
            }
        }

        /// <summary>
        /// A type-7 floating-point parameter.
        /// </summary>
        public sealed class Float32Parameter : Parameter
        {
            /// <summary>The stored value.</summary>
            public float Value { get; set; }

            internal Float32Parameter(float value) : base(7)
            {
                Value = value;
            }
        }

        /// <summary>
        /// A type-19 curve with a four-component value per key.
        /// </summary>
        public sealed class Vector4CurveParameter : Parameter
        {
            private readonly int originalCount;
            private readonly bool canResize;

            /// <summary>The time of each key.</summary>
            public List<float> Times { get; }

            /// <summary>The value of each key.</summary>
            public List<Vector4> Values { get; }

            internal bool HasValidKeyCount => Times.Count == Values.Count
                && (Values.Count == originalCount || (canResize && Values.Count > 0));

            internal Vector4CurveParameter(List<float> times, List<Vector4> values, bool canResize) : base(19)
            {
                Times = times;
                Values = values;
                originalCount = values.Count;
                this.canResize = canResize;
            }
        }
    }
}
