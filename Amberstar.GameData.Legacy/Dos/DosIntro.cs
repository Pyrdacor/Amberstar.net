namespace Amberstar.GameData.Legacy.Dos;

/// <summary>
/// The intro of the DOS version (INTRO.EXE, the loader starts it before the game). The logo of Thalion and the title
/// picture fade in and out (each is shown for 15 seconds or until a key is pressed). Then the stone background fades
/// in, the music starts and the logo of the game zooms in from 245% to its size while it moves up. Then the credits
/// are shown page by page (4.5 seconds each, every second and third page with a transition line by line) until a key
/// is pressed. A key during the zoom ends the intro without the credits. The mouse is not used.
/// </summary>
internal sealed class DosIntro(DosGameData dos) : DosCutscene(dos, ArchiveName, "TITEL.MDI")
{
	public const string ArchiveName = "INTRO.VGA";
	const int BackgroundPage = 3;
	const int PictureHoldTime = 150; // 100 ms each
	const int PageHoldTime = 45; // 100 ms each
	const int ZoomStartScale = 250;
	const int ZoomScaleStep = 5;
	const int ZoomStartY = 150;
	const int ZoomTicks = 3;
	const int TextY = 70;
	const int TextLineHeight = 24;
	const int MaxPageLines = 6;
	const int TransitionDelay = 10; // ms per line
	const int MaxZoomWidth = 320;
	const int MaxZoomHeight = 200;

	Picture thalionLogo = null!;
	byte[] thalionLogoPalette = null!;
	Picture title = null!;
	byte[] titlePalette = null!;
	Picture stone = null!;
	Picture logo = null!;
	byte[] logoBuffer = null!;
	byte[] logoPalette = null!;
	Font font = null!;
	List<byte[]> lines = null!;

	protected override void Load()
	{
		thalionLogo = ReadPicture("TH_LOGO.PIX");
		thalionLogoPalette = Read("TH_LOGO.DAC");
		title = ReadPicture("TITEL.PIX");
		titlePalette = Read("TITEL.DAC");
		stone = ReadPicture("STEIN.PIX");
		logo = ReadPicture("VORSEQ.PIX");
		logoPalette = Read("VORSEQ.DAC");
		font = new Font(Read("AMBEFONT.FNT"));
		lines = ReadTexts("INTRO.ENC");

		// The logo is loaded into the buffer of the stone picture, which is kept behind it. The scaler reads 1 row
		// and 1 column more than the logo has (from the stone picture).
		logoBuffer = stone.Pixels.ToArray();
		logo.Pixels.CopyTo(logoBuffer, 0);

		// the colors of the font (the same as the first 16 colors of the logo)
		font.Palette.AsSpan(font.FirstColor * 3, font.ColorCount * 3).CopyTo(logoPalette.AsSpan(font.FirstColor * 3));
	}

	protected override IEnumerable<long> Run()
	{
		FlushKeyboard();
		SetBlackPalette();

		foreach (var time in ShowPicture(thalionLogo, thalionLogoPalette))
			yield return time;

		foreach (var time in ShowPicture(title, titlePalette))
			yield return time;

		Blit(0, 0, 0, stone, BlitMode.Opaque);
		LoadPalette(logoPalette);

		foreach (var time in FadeIn())
			yield return time;

		MusicPlaying = true;

		foreach (var time in Zoom())
			yield return time;

		if (!KeyInBuffer)
		{
			foreach (var time in Credits())
				yield return time;
		}

		FlushKeyboard();
	}

	/// <summary>
	/// A picture fades in, it is shown for 15 seconds (or until a key is pressed) and fades out.
	/// </summary>
	IEnumerable<long> ShowPicture(Picture picture, byte[] palette)
	{
		LoadPalette(palette);
		Blit(0, 0, 0, picture, BlitMode.Opaque);

		foreach (var time in FadeIn())
			yield return time;

		foreach (var time in Wait(PictureHoldTime))
			yield return time;

		FlushKeyboard();

		foreach (var time in FadeOut())
			yield return time;
	}

	/// <summary>
	/// Waits the given count of 100 ms or until a key is pressed.
	/// </summary>
	IEnumerable<long> Wait(int count)
	{
		for (int i = 0; i < count; i++)
		{
			yield return Delay(100);

			if (KeyInBuffer)
				break;
		}
	}

	/// <summary>
	/// The logo zooms from 245% to 100% in steps of 5% while it moves up (30 frames of 3 ticks). The last frame
	/// is the background of the credits.
	/// </summary>
	IEnumerable<long> Zoom()
	{
		CopyPage(0, BackgroundPage);
		DrawPage = 1;
		int scale = ZoomStartScale;
		int y = ZoomStartY;

		do
		{
			long resetTime = Now;
			scale -= ZoomScaleStep;
			CopyPage(BackgroundPage, DrawPage);
			var (width, height, pixels) = Scale(scale);

			if (width > 0 && height > 0)
				Blit(DrawPage, Width / 2 - width / 2, y + 10, width, height, pixels, width);

			if (y > 0)
				y -= 5;

			yield return TicksAfter(resetTime, ZoomTicks);

			Flip();
		}
		while (scale > 100 && !KeyInBuffer);

		CopyPage(VisiblePage, BackgroundPage);
	}

	/// <summary>
	/// The scaler of the original (Bresenham). Each source pixel is repeated as often as its entry of a table, but
	/// the tables have one entry more than the logo has rows or columns, so the last row and column of the result
	/// come from behind the logo. If the result is too big, both sides are cropped, but only half of the overshoot
	/// is removed from the first entry.
	/// </summary>
	(int Width, int Height, byte[] Pixels) Scale(int scale)
	{
		int width = RoundScaled(logo.Width, scale);
		int height = RoundScaled(logo.Height, scale);

		if (scale <= 100)
		{
			var rowIndices = ShrinkIndices(logo.Height, height);
			var columnIndices = ShrinkIndices(logo.Width, width);
			var result = new byte[width * height];

			for (int row = 0; row < height; row++)
			{
				for (int column = 0; column < width; column++)
					result[row * width + column] = logoBuffer[rowIndices[row] * logo.Width + columnIndices[column]];
			}

			return (width, height, result);
		}

		var rowRuns = EnlargeRuns(height, logo.Height);
		int firstRow = Crop(rowRuns, ref height, MaxZoomHeight);
		var columnRuns = EnlargeRuns(width, logo.Width);
		int firstColumn = Crop(columnRuns, ref width, MaxZoomWidth);
		var pixels = new byte[width * height];
		int outputRows = 0;
		int sourceRow = firstRow;
		int rowRun = firstRow;

		while (true)
		{
			// one output row from the source row
			int rowStart = outputRows * width;
			int count = 0;
			int sourceColumn = firstColumn;
			int columnRun = firstColumn;

			while (count < width)
			{
				int repeat = columnRuns[columnRun++];
				byte pixel = logoBuffer[sourceRow * logo.Width + sourceColumn++];

				for (int i = 0; i < (repeat == 0 ? 65536 : repeat) && count < width; i++)
					pixels[rowStart + count++] = pixel;
			}

			outputRows++;
			sourceRow++;

			if (outputRows == height)
				break;

			int copies = rowRuns[rowRun++] - 1;

			for (int i = 0; i < copies && outputRows < height; i++)
			{
				Array.Copy(pixels, rowStart, pixels, outputRows * width, width);
				outputRows++;
			}

			if (outputRows == height)
				break;
		}

		return (width, height, pixels);
	}

	/// <summary>
	/// Round of Turbo Pascal (halves away from zero).
	/// </summary>
	static int RoundScaled(int size, int scale) => (size * scale * 2 + 100) / 200;

	/// <summary>
	/// The count of output pixels for each source pixel when enlarging. The table has one entry more than the
	/// source has pixels (the bug of the original).
	/// </summary>
	static int[] EnlargeRuns(int outputSize, int sourceSize)
	{
		int longer = Math.Max(outputSize, sourceSize);
		int shorter = Math.Min(outputSize, sourceSize);
		int error = 2 * shorter - longer;
		var runs = new int[longer + 2];
		int count = 1;

		for (int i = 1; i <= longer; i++)
		{
			runs[count - 1]++;

			if (error >= 0)
			{
				runs[count] = 0;
				count++;
				error -= 2 * longer;
			}

			error += 2 * shorter;
		}

		if (runs[count - 1] == 0)
			count--;

		return runs[..count];
	}

	/// <summary>
	/// The source index of each output pixel when shrinking.
	/// </summary>
	static int[] ShrinkIndices(int sourceSize, int outputSize)
	{
		int longer = Math.Max(outputSize, sourceSize);
		int shorter = Math.Min(outputSize, sourceSize);
		int error = 2 * shorter - longer;
		var indices = new List<int>(outputSize);

		for (int i = 1; i <= longer; i++)
		{
			if (error >= 0)
			{
				indices.Add(i - 1);
				error -= 2 * longer;
			}

			error += 2 * shorter;
		}

		return [.. indices];
	}

	/// <summary>
	/// Crops the output if it is bigger than the maximum and gives the first source pixel.
	/// </summary>
	static int Crop(int[] runs, ref int size, int maxSize)
	{
		if (size <= maxSize)
			return 0;

		int skip = (size - maxSize) >> 1;
		int sum = 0;
		int index = 0;

		do
		{
			sum += runs[index++];
		}
		while (sum < skip);

		if (sum > skip)
		{
			index--;
			runs[index] -= (sum - skip) >> 1;
		}

		size = maxSize;

		return index;
	}

	/// <summary>
	/// The credits repeat until a key is pressed. Each page has up to 6 lines (a page ends with ^N, the text with ^E
	/// which gives an empty page). The transitions are none, the even lines from the top and then the odd lines
	/// from the bottom, the odd lines from the bottom and then the even lines from the top.
	/// </summary>
	IEnumerable<long> Credits()
	{
		DrawPage = 1;
		int lineIndex = 1;
		int transition = 0;

		do
		{
			var (pageLines, end, nextLine) = GetPage(lineIndex);
			lineIndex = nextLine;
			CopyPage(BackgroundPage, DrawPage);
			int y = TextY;

			foreach (var line in pageLines)
			{
				if (line.Length != 0)
				{
					font.Draw(this, DrawPage, Width / 2 - (font.TextWidth(line) >> 1), y, 0, line);
					y += TextLineHeight;
				}
			}

			OnTextShown(pageLines);

			foreach (var time in Transition(transition))
				yield return time;

			Flip();
			transition = (transition + 1) % 3;

			foreach (var time in Wait(PageHoldTime))
				yield return time;

			if (end)
				lineIndex = 1;
		}
		while (!KeyInBuffer);

		ClearPage(0);
		ClearPage(1);
		FlushKeyboard();
	}

	(List<byte[]> Lines, bool End, int NextLine) GetPage(int lineIndex)
	{
		var pageLines = new List<byte[]>();

		while (lineIndex < lines.Count)
		{
			var line = lines[lineIndex++];

			// ^R is a comment
			if (IsCommand(line, 'E'))
				return (pageLines, true, lineIndex);
			else if (IsCommand(line, 'N'))
				break;
			else if (!IsCommand(line))
			{
				pageLines.Add(line.Length == 0 ? " "u8.ToArray() : line);

				if (pageLines.Count == MaxPageLines)
					break;
			}
		}

		return (pageLines, lineIndex >= lines.Count, lineIndex);
	}

	IEnumerable<long> Transition(int transition)
	{
		if (transition == 0)
			yield break;

		var evenLines = Enumerable.Range(0, (Height - TextY) / 2).Select(i => TextY + 2 * i);
		var oddLines = transition == 1
			? Enumerable.Range(0, (Height - TextY) / 2).Select(i => Height - 1 - 2 * i)
			: Enumerable.Range(0, (Height - 2) / 2).Select(i => Height - 1 - 2 * i);

		foreach (int y in transition == 1 ? evenLines.Concat(oddLines) : oddLines.Concat(evenLines))
		{
			CopyLineToVisiblePage(y);
			yield return Delay(TransitionDelay);
		}
	}
}
