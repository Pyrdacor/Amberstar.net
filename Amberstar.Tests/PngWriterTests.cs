using System.Buffers.Binary;
using System.IO.Compression;
using Amberstar.Frontend;

namespace Amberstar.Tests;

public sealed class PngWriterTests
{
	// bit by bit, independent of the table of the writer
	static uint Crc32(ReadOnlySpan<byte> data)
	{
		uint crc = 0xffffffff;

		foreach (var b in data)
		{
			crc ^= b;

			for (int i = 0; i < 8; i++)
				crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320 : crc >> 1;
		}

		return ~crc;
	}

	[Fact]
	public void TheCrcOfTheTestIsTheStandardCrc32() =>
		Assert.Equal(0xcbf43926, Crc32("123456789"u8));

	[Fact]
	public void TheImageIsAValidPngWithTheColorsOfTheRows()
	{
		// 2x2 pixels, OpenGL order: the first row is the bottom one
		byte[] rgba =
		[
			255, 0, 0, 255,    0, 255, 0, 255,
			0, 0, 255, 255,    10, 20, 30, 0,
		];

		var png = PngWriter.Encode(2, 2, rgba, true);

		Assert.Equal([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a], png[..8]);

		var chunks = new List<(string Type, byte[] Data)>();
		int offset = 8;

		while (offset < png.Length)
		{
			int length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset));
			var type = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
			var data = png[(offset + 8)..(offset + 8 + length)];
			uint crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8 + length));

			Assert.Equal(Crc32(png.AsSpan(offset + 4, 4 + length)), crc);
			chunks.Add((type, data));
			offset += 12 + length;
		}

		Assert.Equal(["IHDR", "IDAT", "IEND"], chunks.Select(chunk => chunk.Type));
		var header = chunks[0].Data;
		Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(header));
		Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4)));
		Assert.Equal([8, 2, 0, 0, 0], header[8..]);

		using var zlib = new ZLibStream(new MemoryStream(chunks[1].Data), CompressionMode.Decompress);
		using var rows = new MemoryStream();
		zlib.CopyTo(rows);

		// the top row first, each with the filter byte 0, without alpha
		Assert.Equal([0, 0, 0, 255, 10, 20, 30, 0, 255, 0, 0, 0, 255, 0], rows.ToArray());
	}
}
