using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using NUnit.Framework;

namespace SoulsFormats.Tests
{
    public class DcxCompressionTests
    {
        [TestCase(DCX.DfltCompressionPreset.DCX_DFLT_11000_44_8, CompressionLevel.Optimal)]
        [TestCase(DCX.DfltCompressionPreset.DCX_DFLT_11000_44_9, CompressionLevel.SmallestSize)]
        public void DfltPresetUsesExpectedCompressionAndRoundTrips(
            DCX.DfltCompressionPreset preset, CompressionLevel level)
        {
            byte[] payload = CreatePayload();
            byte[] optimal = Deflate(payload, CompressionLevel.Optimal);
            byte[] smallest = Deflate(payload, CompressionLevel.SmallestSize);

            // The generated payload must exercise different output from the two encoders.
            Assert.That(optimal.AsSpan().SequenceEqual(smallest), Is.False);
            byte[] expected = level == CompressionLevel.Optimal ? optimal : smallest;

            var settings = new DCX.DcxDfltCompressionInfo(preset);
            byte[] packed = DCX.Compress(payload, settings);
            byte[] unpacked = DCX.Decompress(packed, out var unpackedSettings);

            // The raw deflate stream follows the DCX and zlib headers and precedes the Adler-32 checksum.
            const int deflateOffset = 0x4C + 2;
            const int checksumLength = 4;
            Assert.Multiple(() =>
            {
                Assert.That(unpacked.AsSpan().SequenceEqual(payload), Is.True, "Decompressed payload changed.");
                Assert.That(unpackedSettings, Is.EqualTo(settings));
                Assert.That(packed.AsSpan(deflateOffset, packed.Length - deflateOffset - checksumLength)
                    .SequenceEqual(expected), Is.True, $"The deflate stream differs from the {level} control.");
            });
        }

        // Generate repeatable data independently of any game asset.
        private static byte[] CreatePayload()
        {
            var text = new StringBuilder();
            var random = new Random(7331);
            for (int index = 0; index < 2_500; index++)
            {
                text.Append(CultureInfo.InvariantCulture,
                    $"record {index % 151}: segment {random.Next(0, 64)}, repeated text in this stream [{index % 11}], value={random.Next(0, 24)}\n");
            }

            return Encoding.UTF8.GetBytes(text.ToString());
        }

        // Produce the reference raw deflate bytes without using the DCX encoder.
        private static byte[] Deflate(byte[] payload, CompressionLevel level)
        {
            using var output = new MemoryStream();
            using (var stream = new DeflateStream(output, level, leaveOpen: true))
                stream.Write(payload);
            return output.ToArray();
        }
    }
}
