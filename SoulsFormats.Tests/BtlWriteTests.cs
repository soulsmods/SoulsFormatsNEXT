using System;
using System.Buffers.Binary;
using System.Linq;
using NUnit.Framework;

namespace SoulsFormats.Tests
{
    public class BtlWriteTests
    {
        [Test]
        public void BloodborneLightNamesUseEightByteAlignment()
        {
            var btl = new BTL { Version = 2, LongOffsets = true };
            btl.Lights.Add(new BTL.Light { Name = "lamp" });
            btl.Lights.Add(new BTL.Light { Name = "a" });
            btl.Lights.Add(new BTL.Light { Name = "torches" });

            byte[] bytes = btl.Write();

            // The UTF-16 names plus terminators occupy 10, 4, and 16 bytes.
            // Their offsets relative to the name table are 0, 16, and 24.
            int nameTableLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0x0C));
            Assert.That(nameTableLength, Is.EqualTo(40));
            const int headerLength = 0x3C;
            const int lightEntrySize = 0xC8;
            const int nameOffsetField = 0x10;
            long[] nameOffsets = Enumerable.Range(0, btl.Lights.Count)
                .Select(index => BinaryPrimitives.ReadInt64LittleEndian(
                    bytes.AsSpan(headerLength + nameTableLength + index * lightEntrySize + nameOffsetField)))
                .ToArray();

            Assert.That(nameOffsets, Is.EqualTo(new long[] { 0, 16, 24 }));
            var parsed = BTL.Read(bytes);
            Assert.That(parsed.Lights.Select(light => light.Name), Is.EqualTo(new[] { "lamp", "a", "torches" }));
            Assert.That(parsed.Write(), Is.EqualTo(bytes));
        }
    }
}
