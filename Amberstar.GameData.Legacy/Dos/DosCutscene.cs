using Amber.Assets.Common;

namespace Amberstar.GameData.Legacy.Dos;

/// <summary>
/// The base of the intro and the outro of the DOS version (separate programs in Turbo Pascal by ARTS). They draw into
/// 4 pages of the VGA (mode X, 320x200 with 256 colors) and show one of them. The program is a sequence of steps which
/// wait for the timer (18.2 ticks per second), the vertical retrace (70 per second) or a delay. This is written as an
/// iterator which returns the time (in microseconds since the start) when it continues.
/// </summary>
internal abstract class DosCutscene : IDosCutscene
{
	protected const int Width = IDosCutscene.Width;
	protected const int Height = IDosCutscene.Height;
	const int PageSize = Width * Height;
	// the BIOS timer (int 1Ch) and the vertical retrace of mode 13h
	const double TickMicroseconds = 1_000_000 / 18.2065;
	const double RetraceMicroseconds = 1_000_000 / 70.0;
	const int FadeSteps = 16;

	protected readonly DosGameData dos;
	readonly string archive;
	readonly byte[][] pages = [new byte[PageSize], new byte[PageSize], new byte[PageSize], new byte[PageSize]];
	readonly byte[] hardwarePalette = new byte[768];
	bool loaded = false;
	IEnumerator<long>? program;
	long time = 0;
	long continueTime = 0;
	bool keyPressed = false;
	IGraphic? frame;
	int frameCounter = 0;

	protected DosCutscene(DosGameData dos, string archive, string songName)
	{
		this.dos = dos;
		this.archive = archive;
		var song = dos.TryRead(archive, songName);
		Music = song == null ? null : new AdlibSong(song);
	}

	public ISong? Music { get; }
	public bool Finished { get; private set; }
	public bool MusicPlaying { get; protected set; }
	public event Action<string>? TextShown;

	public int FrameCounter => frameCounter;

	public IGraphic Frame => frame ??= CreateFrame();

	/// <summary>
	/// The palette of the program (6 bit components). It is shown by <see cref="SetPalette"/> and the fading.
	/// </summary>
	protected byte[] Palette { get; } = new byte[768];

	protected int VisiblePage { get; private set; }

	protected int DrawPage { get; set; }

	/// <summary>
	/// The time since the start in microseconds.
	/// </summary>
	protected long Now => time;

	public void Reset()
	{
		if (!loaded)
		{
			Load();
			loaded = true;
		}

		foreach (var page in pages)
			Array.Clear(page);

		Array.Clear(hardwarePalette);
		Array.Clear(Palette);
		VisiblePage = 0;
		DrawPage = 0;
		time = 0;
		continueTime = 0;
		keyPressed = false;
		MusicPlaying = false;
		Finished = false;
		program = Run().GetEnumerator();
		FrameChanged();
	}

	public void Advance(long microseconds)
	{
		if (program == null)
			throw new InvalidOperationException("The cutscene was not started.");

		long end = time + microseconds;

		while (!Finished && continueTime <= end)
		{
			time = Math.Max(time, continueTime);

			if (program.MoveNext())
			{
				continueTime = program.Current;
			}
			else
			{
				Finished = true;
				MusicPlaying = false;
			}
		}

		time = end;
	}

	public void KeyPressed() => keyPressed = true;

	/// <summary>
	/// Loads the data (once, at the first start).
	/// </summary>
	protected abstract void Load();

	/// <summary>
	/// The program. It returns the times when it continues.
	/// </summary>
	protected abstract IEnumerable<long> Run();

	#region Input

	/// <summary>
	/// A key is in the keyboard buffer (the key is not removed).
	/// </summary>
	protected bool KeyInBuffer => keyPressed;

	protected void FlushKeyboard() => keyPressed = false;

	#endregion

	#region Timing

	protected long Delay(int milliseconds) => time + milliseconds * 1000L;

	/// <summary>
	/// The time when the tick counter which was reset at the given time reaches the given count.
	/// </summary>
	protected static long TicksAfter(long resetTime, int ticks) =>
		(long)Math.Ceiling((Math.Floor(resetTime / TickMicroseconds) + ticks) * TickMicroseconds);

	long Retraces(int count) => time + (long)Math.Round(count * RetraceMicroseconds);

	#endregion

	#region Data

	protected byte[] Read(string entry) => dos.Read(archive, entry);

	/// <summary>
	/// A picture (PIX) is a word width, a word height and 1 byte per pixel. Animations have several of them.
	/// </summary>
	protected sealed record Picture(int Width, int Height, byte[] Pixels);

	protected IReadOnlyList<Picture> ReadPictures(string entry, int count)
	{
		var data = Read(entry);
		var pictures = new List<Picture>(count);
		int offset = 0;

		for (int i = 0; i < count; i++)
		{
			int width = data[offset] | (data[offset + 1] << 8);
			int height = data[offset + 2] | (data[offset + 3] << 8);
			pictures.Add(new(width, height, data.AsSpan(offset + 4, width * height).ToArray()));
			offset += 4 + width * height;
		}

		return pictures;
	}

	protected Picture ReadPicture(string entry) => ReadPictures(entry, 1)[0];

	/// <summary>
	/// The texts (ENC) are lines with a length byte. The characters are xor-coded with a key which starts with $aa and
	/// changes with each character (key xor character) over all lines. Lines starting with ^ are commands
	/// (^N new page or text, ^E end, ^R comment).
	/// </summary>
	protected List<byte[]> ReadTexts(string entry)
	{
		var data = Read(entry);
		var lines = new List<byte[]>();
		int key = 0xaa;
		int offset = 0;

		while (offset < data.Length)
		{
			int length = Math.Min(data[offset++], data.Length - offset);
			var line = new byte[length];

			for (int i = 0; i < length; i++)
			{
				int character = data[offset++] ^ key;
				line[i] = (byte)character;
				key ^= character;
			}

			lines.Add(line);
		}

		return lines;
	}

	protected static bool IsCommand(byte[] line) => line.Length > 1 && line[0] == '^';

	protected static bool IsCommand(byte[] line, char command) => IsCommand(line) && line[1] == command;

	/// <summary>
	/// The texts use code page 437 (control characters like a tab are not drawn).
	/// </summary>
	protected static string ToText(byte[] line) => new([.. line.Select(character => character switch
	{
		< 0x20 => ' ',
		< 0x80 => (char)character,
		0x81 => 'ü',
		0x84 => 'ä',
		0x8e => 'Ä',
		0x94 => 'ö',
		0x99 => 'Ö',
		0x9a => 'Ü',
		0xe1 => 'ß',
		_ => '?'
	})]);

	protected void OnTextShown(IEnumerable<byte[]> lines)
	{
		var text = string.Join(" ", lines.Select(ToText).Select(line => line.Trim()).Where(line => line.Length != 0));

		if (text.Length != 0)
			TextShown?.Invoke(text);
	}

	#endregion

	#region Font

	/// <summary>
	/// A font of ARTS (ARTSFnt): the glyph widths (256 words at $2b), the characters of the glyphs (256 bytes at $22b,
	/// code page 437), the glyph height (word at $1f), whether the glyphs have their own colors (byte at $17, else
	/// they are drawn in one color), whether 1 pixel follows each glyph (byte at $18) and the glyphs from $631
	/// (width x height bytes each, one after the other).
	/// </summary>
	protected sealed class Font
	{
		readonly int[] widths = new int[256];
		readonly byte[] characters;
		readonly int[] offsets = new int[256];
		readonly byte[] glyphs;
		readonly bool ownColors;
		readonly int spacing;

		public Font(byte[] data)
		{
			if (data.Length < 0x631 || !data.AsSpan(1, 7).SequenceEqual("ARTSFnt"u8))
				throw new InvalidDataException("The font is no font of ARTS.");

			ownColors = data[0x17] != 0;
			spacing = data[0x18] != 0 ? 1 : 0;
			Height = data[0x1f] | (data[0x20] << 8);
			characters = data.AsSpan(0x22b, 256).ToArray();
			int offset = 0;

			for (int i = 0; i < 256; i++)
			{
				widths[i] = data[0x2b + i * 2] | (data[0x2c + i * 2] << 8);
				offsets[i] = offset * Height;
				offset += widths[i];
			}

			glyphs = data[0x631..];
			Palette = data.AsSpan(0x32b, 768).ToArray();
			FirstColor = data[0x1b] | (data[0x1c] << 8);
			ColorCount = data[0x19] | (data[0x1a] << 8);
		}

		public int Height { get; }
		public byte[] Palette { get; }
		public int FirstColor { get; }
		public int ColorCount { get; }

		/// <summary>
		/// The first glyph of the character. Characters without a glyph are skipped.
		/// </summary>
		int Find(byte character) => Array.IndexOf(characters, character);

		public int TextWidth(byte[] text) => text.Select(Find).Where(glyph => glyph >= 0).Sum(glyph => widths[glyph] + spacing);

		public void Draw(DosCutscene cutscene, int page, int x, int y, byte color, byte[] text)
		{
			foreach (var character in text)
			{
				int glyph = Find(character);

				if (glyph < 0)
					continue;

				int width = widths[glyph];
				cutscene.Blit(page, x, y, width, Height, glyphs.AsSpan(offsets[glyph], width * Height), width,
					ownColors ? BlitMode.Transparent : BlitMode.Color, color);
				x += width + spacing;
			}
		}
	}

	#endregion

	#region Graphics

	protected enum BlitMode
	{
		/// <summary>
		/// Color 0 is transparent.
		/// </summary>
		Transparent,
		/// <summary>
		/// All pixels except color 0 get the given color.
		/// </summary>
		Color,
		/// <summary>
		/// Color 0 is replaced by the given color.
		/// </summary>
		Opaque
	}

	protected byte[] Page(int page) => pages[page];

	/// <summary>
	/// Draws pixels into a page (clipped at the borders).
	/// </summary>
	protected void Blit(int page, int x, int y, int width, int height, ReadOnlySpan<byte> pixels, int stride,
		BlitMode mode = BlitMode.Transparent, byte color = 0)
	{
		var target = pages[page];

		for (int row = 0; row < height; row++)
		{
			int targetY = y + row;

			if (targetY < 0)
				continue;
			if (targetY >= Height)
				break;

			for (int column = 0; column < width; column++)
			{
				int targetX = x + column;

				if (targetX < 0)
					continue;
				if (targetX >= Width)
					break;

				byte pixel = pixels[row * stride + column];

				if (mode == BlitMode.Opaque)
					target[targetY * Width + targetX] = pixel == 0 ? color : pixel;
				else if (pixel != 0)
					target[targetY * Width + targetX] = mode == BlitMode.Color ? color : pixel;
			}
		}

		if (page == VisiblePage)
			FrameChanged();
	}

	protected void Blit(int page, int x, int y, Picture picture, BlitMode mode = BlitMode.Transparent, byte color = 0) =>
		Blit(page, x, y, picture.Width, picture.Height, picture.Pixels, picture.Width, mode, color);

	protected void CopyPage(int source, int target)
	{
		pages[source].CopyTo(pages[target], 0);

		if (target == VisiblePage)
			FrameChanged();
	}

	protected void ClearPage(int page)
	{
		Array.Clear(pages[page]);

		if (page == VisiblePage)
			FrameChanged();
	}

	/// <summary>
	/// Copies a line of the draw page to the visible page.
	/// </summary>
	protected void CopyLineToVisiblePage(int y)
	{
		Array.Copy(pages[DrawPage], y * Width, pages[VisiblePage], y * Width, Width);
		FrameChanged();
	}

	/// <summary>
	/// Shows the draw page, then the other one of the first 2 pages is the draw page.
	/// </summary>
	protected void Flip()
	{
		VisiblePage = DrawPage;
		DrawPage ^= 1;
		FrameChanged();
	}

	protected void ShowPage(int page)
	{
		VisiblePage = page;
		FrameChanged();
	}

	/// <summary>
	/// Sets the palette of the program (DAC: 256 colors with 6 bit components) without showing it.
	/// </summary>
	protected void LoadPalette(ReadOnlySpan<byte> palette) => palette[..768].CopyTo(Palette);

	/// <summary>
	/// Sets the palette of the program and the VGA.
	/// </summary>
	protected void SetPalette(ReadOnlySpan<byte> palette)
	{
		LoadPalette(palette);
		SetHardwarePalette(Palette);
	}

	protected void SetBlackPalette() => SetHardwarePalette(new byte[768]);

	void SetHardwarePalette(ReadOnlySpan<byte> palette)
	{
		palette[..768].CopyTo(hardwarePalette);
		FrameChanged();
	}

	/// <summary>
	/// Setting the palette waits for 4 vertical retraces (64 colors each).
	/// </summary>
	long SetPaletteAndWait(ReadOnlySpan<byte> palette)
	{
		SetHardwarePalette(palette);

		return Retraces(4);
	}

	/// <summary>
	/// Fades in from black in 16 steps: the components which are at least 63 - 4 * step and below the palette are
	/// increased by 4 (bright components start first), at the end the palette is set.
	/// </summary>
	protected IEnumerable<long> FadeIn()
	{
		var current = new byte[768];

		for (int step = 0; step < FadeSteps; step++)
		{
			for (int i = 0; i < current.Length; i++)
			{
				if (current[i] < Palette[i] && Palette[i] >= 63 - 4 * step)
					current[i] = (byte)Math.Min(63, current[i] + 4);
			}

			yield return SetPaletteAndWait(current);
		}

		yield return SetPaletteAndWait(Palette);
	}

	/// <summary>
	/// Fades out in 16 steps (each component is decreased by 4). The palette of the program is kept.
	/// </summary>
	protected IEnumerable<long> FadeOut()
	{
		var current = Palette.ToArray();

		for (int step = 0; step < FadeSteps; step++)
		{
			for (int i = 0; i < current.Length; i++)
				current[i] = (byte)(current[i] > 3 ? current[i] - 4 : 0);

			yield return SetPaletteAndWait(current);
		}
	}

	void FrameChanged()
	{
		frame = null;
		frameCounter++;
	}

	IGraphic CreateFrame()
	{
		var page = pages[VisiblePage];
		var data = new byte[PageSize * 4];
		Span<byte> colors = stackalloc byte[768];

		for (int i = 0; i < colors.Length; i++)
		{
			int component = hardwarePalette[i] & 0x3f;
			colors[i] = (byte)((component << 2) | (component >> 4));
		}

		for (int i = 0; i < PageSize; i++)
		{
			int color = page[i] * 3;
			data[i * 4] = colors[color];
			data[i * 4 + 1] = colors[color + 1];
			data[i * 4 + 2] = colors[color + 2];
			data[i * 4 + 3] = 0xff;
		}

		return Graphic.FromRGBA(Width, Height, data);
	}

	#endregion
}
