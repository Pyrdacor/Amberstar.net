using System.Buffers.Binary;
using System.IO.Compression;

namespace Amberstar.Frontend;

/// <summary>
/// Writes RGB images as PNG files (e.g. screenshots).
/// </summary>
public static class PngWriter
{
	static readonly byte[] Signature = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
	static readonly uint[] CrcTable = CreateCrcTable();

	static uint[] CreateCrcTable()
	{
		var table = new uint[256];

		for (uint n = 0; n < 256; n++)
		{
			uint c = n;

			for (int k = 0; k < 8; k++)
				c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;

			table[n] = c;
		}

		return table;
	}

	static uint Crc(ReadOnlySpan<byte> data, uint crc = 0xffffffff)
	{
		foreach (var b in data)
			crc = CrcTable[(crc ^ b) & 0xff] ^ (crc >> 8);

		return crc;
	}

	/// <summary>
	/// Encodes an image with 4 bytes per pixel (RGBA, the alpha is ignored). OpenGL reads
	/// the rows from bottom to top, so they can be flipped.
	/// </summary>
	public static byte[] Encode(int width, int height, ReadOnlySpan<byte> rgbaData, bool bottomUp)
	{
		if (rgbaData.Length < width * height * 4)
			throw new ArgumentException("Not enough image data.", nameof(rgbaData));

		// each row starts with the filter type 0 (none)
		int rowSize = 1 + width * 3;
		var rows = new byte[rowSize * height];

		for (int y = 0; y < height; y++)
		{
			var source = rgbaData.Slice((bottomUp ? height - 1 - y : y) * width * 4, width * 4);
			var target = rows.AsSpan(y * rowSize + 1, width * 3);

			for (int x = 0; x < width; x++)
			{
				target[x * 3] = source[x * 4];
				target[x * 3 + 1] = source[x * 4 + 1];
				target[x * 3 + 2] = source[x * 4 + 2];
			}
		}

		using var compressed = new MemoryStream();

		using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true))
			zlib.Write(rows);

		using var output = new MemoryStream();
		output.Write(Signature);

		Span<byte> header = stackalloc byte[13];
		BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
		BinaryPrimitives.WriteUInt32BigEndian(header[4..], (uint)height);
		header[8] = 8; // bits per channel
		header[9] = 2; // RGB
		header[10] = 0; // deflate
		header[11] = 0; // standard filters
		header[12] = 0; // no interlace

		WriteChunk(output, "IHDR", header);
		WriteChunk(output, "IDAT", compressed.ToArray());
		WriteChunk(output, "IEND", []);

		return output.ToArray();
	}

	static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
	{
		Span<byte> buffer = stackalloc byte[4];
		Span<byte> typeBytes = [(byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3]];

		BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)data.Length);
		stream.Write(buffer);
		stream.Write(typeBytes);
		stream.Write(data);
		BinaryPrimitives.WriteUInt32BigEndian(buffer, ~Crc(data, Crc(typeBytes)));
		stream.Write(buffer);
	}
}
