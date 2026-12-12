using System;
using System.Buffers.Binary;
using System.Linq;
using System.Numerics;
using NUnit.Framework;

namespace SoulsFormats.Tests
{
    public class Fxr2Tests
    {
        [Test]
        public void ReadsTheFullEffectParameterTable()
        {
            byte[] bytes = CreateFixture();
            Assert.That(FXR2.Is(bytes), Is.True);
            var fxr = FXR2.Read(bytes);
            var effect = fxr.FindCalls(FXR2.CallKind.Effect, 2117).Single();

            Assert.That(fxr.EffectId, Is.EqualTo(42u));
            Assert.That(effect.SecondaryParameterCount, Is.EqualTo(2));
            Assert.That(effect.Parameters.Count, Is.EqualTo(7));
            Assert.That(((FXR2.Float32Parameter)effect.Parameters[0]).Value, Is.EqualTo(1.5f));
            Assert.That(effect.GetParameterRole(0), Is.EqualTo(FXR2.ParameterRole.Unknown));
            Assert.That(effect.Parameters[1].NodeType, Is.EqualTo(99u));
            Assert.That(((FXR2.Int32Parameter)effect.Parameters[5]).Value, Is.EqualTo(25));
            Assert.That(((FXR2.Int32Parameter)effect.Parameters[6]).Value, Is.EqualTo(90));
            Assert.That(effect.GetParameterRole(5), Is.EqualTo(FXR2.ParameterRole.DrawDistance));
            Assert.That(effect.GetParameterRole(6), Is.EqualTo(FXR2.ParameterRole.DrawDistance));
        }

        [Test]
        public void ReadsLightCurveValuesAndKeepsRepeatedCalls()
        {
            var fxr = FXR2.Read(CreateFixture());
            var actions = fxr.FindCalls(FXR2.CallKind.Action, 24).ToArray();

            Assert.That(actions, Has.Length.EqualTo(2));
            var firstCurve = (FXR2.Vector4CurveParameter)actions[0].Parameters[0];
            var secondCurve = (FXR2.Vector4CurveParameter)actions[0].Parameters[1];
            Assert.That(actions[0].GetParameterRole(0), Is.EqualTo(FXR2.ParameterRole.LightColorCurve));
            Assert.That(firstCurve.Times, Is.EqualTo(new[] { 0f, 3f }));
            Assert.That(firstCurve.Values, Is.EqualTo(new[]
            {
                new Vector4(1, 0.5f, 0.25f, 0.125f),
                new Vector4(0.5f, 0.25f, 0.125f, 0.0625f),
            }));
            Assert.That(actions[0].GetParameterRole(1), Is.EqualTo(FXR2.ParameterRole.LightColorCurve));
            Assert.That(secondCurve.Values, Is.EqualTo(new[] { new Vector4(0.25f, 0.5f, 1, 0.25f) }));
            Assert.That(actions[0].GetParameterRole(2), Is.EqualTo(FXR2.ParameterRole.Unknown));
            Assert.That(actions[0].Parameters[2], Is.SameAs(secondCurve));
            Assert.That(actions[1].Parameters, Is.Empty);
        }

        [TestCase(133)]
        [TestCase(134)]
        public void WritesUneditedRootTypesByteForByte(int tag)
        {
            byte[] bytes = CreateFixture();
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x28), tag);
            FXR2 fxr = FXR2.Read(bytes);

            Assert.That(fxr.RootType, Is.EqualTo((uint)tag));
            Assert.That(fxr.EffectId, Is.EqualTo(42u));
            Assert.That(fxr.Write(), Is.EqualTo(bytes));
        }

        [Test]
        public void WritesEditedValuesFromTheModel()
        {
            byte[] expected = CreateFixture();
            FXR2 fxr = FXR2.Read(expected);
            FXR2.Call effect = fxr.FindCalls(FXR2.CallKind.Effect, 2117).Single();
            fxr.EffectId = 99;
            effect.Id = 2118;
            ((FXR2.Float32Parameter)effect.Parameters[0]).Value = -2.5f;
            ((FXR2.Int32Parameter)effect.Parameters[5]).Value = 250;

            BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(0x30), 99);
            BinaryPrimitives.WriteUInt64LittleEndian(expected.AsSpan(0x48), 2118);
            BinaryPrimitives.WriteSingleLittleEndian(expected.AsSpan(0xC8), -2.5f);
            BinaryPrimitives.WriteInt32LittleEndian(expected.AsSpan(0xA8), 250);

            Assert.That(fxr.Write(), Is.EqualTo(expected));
        }

        [Test]
        public void ResizesACurveAndRelocatesOpaqueRecords()
        {
            FXR2 fxr = FXR2.Read(CreateFixture());
            FXR2.Call action = fxr.FindCalls(FXR2.CallKind.Action, 24).First();
            var curve = (FXR2.Vector4CurveParameter)action.Parameters[0];
            var newValue = new Vector4(0.5f, 1, 0.5f, 1);
            curve.Times.Add(6);
            curve.Values.Add(newValue);

            byte[] bytes = fxr.Write();
            long opaqueOffset = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(0x20));
            Assert.That(opaqueOffset, Is.GreaterThan(0x1F8));
            Assert.That(BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(0xD8)), Is.EqualTo(opaqueOffset));
            Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)opaqueOffset)), Is.EqualTo(0x12345678u));

            FXR2 rebuilt = FXR2.Read(bytes);
            FXR2.Call rebuiltAction = rebuilt.FindCalls(FXR2.CallKind.Action, 24).First();
            var rebuiltCurve = (FXR2.Vector4CurveParameter)rebuiltAction.Parameters[0];
            Assert.That(rebuiltCurve.Times, Is.EqualTo(new[] { 0f, 3f, 6f }));
            Assert.That(rebuiltCurve.Values.Last(), Is.EqualTo(newValue));
            Assert.That(rebuiltAction.Parameters[2], Is.SameAs(rebuiltAction.Parameters[1]));
            Assert.That(rebuilt.Write(), Is.EqualTo(bytes));
        }

        [Test]
        public void RejectsAnUnmatchedCurveKeyBeforeWriting()
        {
            FXR2 fxr = FXR2.Read(CreateFixture());
            var curve = (FXR2.Vector4CurveParameter)fxr.FindCalls(FXR2.CallKind.Action, 24).First().Parameters[0];
            curve.Times.Add(6);

            Assert.That(() => fxr.Write(), Throws.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void RejectsResizingACurveArrayUsedByAnOpaqueRecord()
        {
            byte[] bytes = CreateFixture();
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(0xD8), 0x150);
            FXR2 fxr = FXR2.Read(bytes);
            var curve = (FXR2.Vector4CurveParameter)fxr.FindCalls(FXR2.CallKind.Action, 24).First().Parameters[0];
            curve.Times.Add(6);
            curve.Values.Add(Vector4.One);

            Assert.That(() => fxr.Write(), Throws.TypeOf<InvalidOperationException>());
        }

        [TestCase(1)]
        [TestCase(4)]
        [TestCase(5)]
        public void RejectsOtherFxrVersions(int version)
        {
            byte[] bytes = CreateFixture();
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), (ushort)version);

            Assert.That(FXR2.Is(bytes), Is.False);
            Assert.That(() => FXR2.Read(bytes), Throws.TypeOf<System.IO.InvalidDataException>());
        }

        [Test]
        public void ReadsAFixtureWrappedInDcx()
        {
            var settings = new DCX.DcxDfltCompressionInfo(DCX.DfltCompressionPreset.DCX_DFLT_11000_44_9);
            byte[] compressed = DCX.Compress(CreateFixture(), settings);

            Assert.That(FXR2.Is(compressed), Is.True);
            FXR2 fxr = FXR2.Read(compressed);
            Assert.That(fxr.EffectId, Is.EqualTo(42u));
            Assert.That(DCX.Decompress(fxr.Write(), out _), Is.EqualTo(CreateFixture()));
        }

        [Test]
        public void RejectsAParameterPointerMissingFromTheRelocationTable()
        {
            byte[] bytes = CreateFixture();

            // Move the last relocation entry to a valid unused slot.
            int relocationCount = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0x14));
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(0x200 + (relocationCount - 1) * 8), 0x1F0);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(0x1F0), 0xD0);

            Assert.That(() => FXR2.Read(bytes), Throws.TypeOf<System.IO.InvalidDataException>());
        }

        [Test]
        public void RejectsCurveValuesOutsideTheNodeData()
        {
            byte[] bytes = CreateFixture();
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xE0 + 0x18), int.MaxValue);

            Assert.That(() => FXR2.Read(bytes), Throws.TypeOf<System.IO.InvalidDataException>());
        }

        // Construct a standalone FXR2 fixture without using the reader or any game data.
        private static byte[] CreateFixture()
        {
            const int relocationTable = 0x200;
            long[] slots =
            {
                0x08, 0x38, 0x50, 0x70, 0xD8, 0xE8, 0xF0, 0x108, 0x110, 0x130, 0x140,
                0x1A0, 0x1A8, 0x1B0, 0x1B8, 0x1C0, 0x1C8, 0x1D0,
                0x1D8, 0x1E0, 0x1E8,
            };
            long[] nodes = { 0x28, 0x40, 0x60, 0x80, 0xA0, 0xB0, 0xC0, 0xD0, 0xE0, 0x100 };
            var bytes = new byte[relocationTable + (slots.Length + nodes.Length) * 8];
            "FXR\0"u8.CopyTo(bytes);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 2);
            Write64(8, 0x28);
            Write32(0x10, relocationTable);
            Write32(0x14, slots.Length);
            Write32(0x18, nodes.Length);
            Write32(0x1C, 3);
            Write64(0x20, 0x1F8);

            // One root, one effect call, and two action calls sharing an ID.
            Write32(0x28, 133);
            Write32(0x30, 42);
            Write64(0x38, 0x40);
            WriteCall(0x40, 37, 2117, 0x130);
            WriteCall(0x60, 38, 24, 0x140);
            WriteCall(0x80, 38, 24, 0);

            // Scalar, unknown, and vector-curve nodes.
            Write32(0xA0, 1);
            Write32(0xA8, 25);
            Write32(0xB0, 1);
            Write32(0xB8, 90);
            Write32(0xC0, 7);
            WriteSingle(0xC8, 1.5f);
            Write32(0xD0, 99);
            Write64(0xD8, 0x1F8);
            Write32(0x1F8, 0x12345678);
            WriteCurve(0xE0, 0x150, 0x160, new Vector4(1, 0.5f, 0.25f, 0.125f),
                new Vector4(0.5f, 0.25f, 0.125f, 0.0625f));
            WriteCurve(0x100, 0x158, 0x180, new Vector4(0.25f, 0.5f, 1, 0.25f));

            // Container counts differ so the test exercises the entire parameter list.
            WriteContainer(0x130, 0x1A0, 2, 0xC0, 0xD0, 0xD0, 0xD0, 0xD0, 0xA0, 0xB0);
            WriteContainer(0x140, 0x1D8, 1, 0xE0, 0x100, 0x100);

            // Store relocation slots first, then the separate node offsets.
            for (int i = 0; i < slots.Length; i++)
                Write64(relocationTable + i * 8, slots[i]);
            for (int i = 0; i < nodes.Length; i++)
                Write64(relocationTable + (slots.Length + i) * 8, nodes[i]);
            return bytes;

            void Write32(int offset, int value) =>
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
            void Write64(int offset, long value) =>
                BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(offset), value);
            void WriteSingle(int offset, float value) =>
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset), value);

            void WriteCall(int offset, int type, int id, int container)
            {
                Write32(offset, type);
                Write64(offset + 8, id);
                Write64(offset + 16, container);
            }

            void WriteContainer(int offset, int table, int secondaryCount, params int[] fields)
            {
                Write64(offset, table);
                Write32(offset + 8, fields.Length);
                Write32(offset + 12, secondaryCount);
                for (int i = 0; i < fields.Length; i++)
                    Write64(table + i * 8, fields[i]);
            }

            void WriteCurve(int node, int times, int values, params Vector4[] keys)
            {
                Write32(node, 19);
                Write64(node + 8, times);
                Write64(node + 0x10, values);
                Write32(node + 0x18, keys.Length);
                for (int i = 0; i < keys.Length; i++)
                {
                    WriteSingle(times + i * 4, i * 3);
                    Vector4 key = keys[i];
                    WriteSingle(values, key.X);
                    WriteSingle(values + 4, key.Y);
                    WriteSingle(values + 8, key.Z);
                    WriteSingle(values + 12, key.W);
                    values += 16;
                }
            }
        }
    }
}
