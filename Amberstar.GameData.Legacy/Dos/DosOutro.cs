namespace Amberstar.GameData.Legacy.Dos;

/// <summary>
/// The outro of the DOS version (ENDGAME.EXE, the loader starts it after the game if the outro event was reached).
/// Each step takes one timer tick (18.2 per second). In the throne room the torches flicker and a bird flies behind
/// the windows. The chancellor speaks to the party, a key lets him stand up and he speaks again. After the next key
/// the picture fades out and the balcony follows: the dragon and the eagle fly by while the 3 people follow them with
/// their heads. When the dragon has passed, the last text is shown, the third moon glows red, the logo appears and a
/// key fades out. The pictures appear without fading. The mouse is not used.
/// </summary>
internal sealed class DosOutro(DosGameData dos) : DosCutscene(dos, ArchiveName, "ENDE.MDI"), IDosOutro
{
	public const string ArchiveName = "ENDGAME.VGA";
	const int SlotCount = 6;
	const int HeroSlot = 2;
	const int BackgroundPage = 3;
	const int ComposedPage = 2;
	const byte TextColor = 0x40;
	const byte TextShadowColor = 0x41;
	const int TextLineHeight = 10;
	const int TextX = 16;
	// the tables of ENDGAME.EXE (DS:0002 to DS:0030)
	static readonly int[] SlotX = [113, 144, 175, 98, 144, 191];
	static readonly int[] FigureY = [106, 112, 123, 130, 136, 147];
	static readonly int[] BodyFrames = [15, 14, 16];
	static readonly int[] HeadFrames = [15, 15, 19, 20, 17, 18];
	static readonly int[] EagleY = [3, 1, 0, 2];
	static readonly int[] DragonY = [3, 1, 0, 2];
	// the 3 people on the balcony: x, y of the head, frame of the body, first frame of the head, head offset
	static readonly (int X, int Y, int Body, int Head, int Offset)[] People =
	[
		(186, 102, 3, 4, 1),
		(129, 94, 8, 9, 2),
		(241, 94, 13, 14, 1)
	];
	static readonly int[] BodyY = [143, 133, 134];

	readonly DosOutroFigure[] figures = new DosOutroFigure[SlotCount];
	readonly Random random = new();
	Picture throneRoom = null!;
	byte[] throneRoomPalette = null!;
	IReadOnlyList<Picture> throneRoomFrames = null!;
	IReadOnlyList<Picture> windowFrames = null!;
	Picture balcony = null!;
	byte[] balconyPalette = null!;
	List<Picture> balconyFrames = null!;
	Font font = null!;
	List<byte[]> texts = null!;
	// the throne room
	int torch;
	bool torchToggle;
	bool rising;
	int birdX;
	int birdFrame;
	int chancellorFrame;
	int heroFrame;
	// the balcony
	readonly int[] heads = new int[People.Length];

	public void SetPartyFigures(IReadOnlyList<DosOutroFigure> figures)
	{
		for (int i = 0; i < SlotCount; i++)
			this.figures[i] = i < figures.Count ? figures[i] : DosOutroFigure.None;
	}

	protected override void Load()
	{
		throneRoom = ReadPicture("ENDSEQ_2.PIX");
		throneRoomPalette = Read("ENDSEQ_2.DAC");
		throneRoomFrames = ReadPictures("ENDANI_7.PIX", 25);
		windowFrames = ReadPictures("ENDANI_8.PIX", 10);
		balcony = ReadPicture("ENDE__2.PIX");
		balconyPalette = Read("ENDE__2.DAC");
		balconyFrames =
		[
			.. ReadPictures("AMB_END.PIX", 2),
			.. ReadPictures("ENDANI_1.PIX", 15),
			.. ReadPictures("ENDANI_2.PIX", 4),
			.. ReadPictures("ENDANI_3.PIX", 4),
			.. ReadPictures("ENDANI_4.PIX", 4),
			.. ReadPictures("ENDANI_6.PIX", 12)
		];
		font = new Font(Read("SPHINX.FNT"));
		texts = ReadTexts("ENDGAME.ENC");
	}

	protected override IEnumerable<long> Run()
	{
		foreach (var time in ThroneRoom())
			yield return time;

		foreach (var time in Balcony())
			yield return time;
	}

	/// <summary>
	/// Waits for the next timer tick. Each step of the outro starts with a tick.
	/// </summary>
	long NextTick(long stepTime) => TicksAfter(stepTime, 1);

	#region Throne room

	IEnumerable<long> ThroneRoom()
	{
		SetBlackPalette();
		Blit(BackgroundPage, 0, 0, throneRoom, BlitMode.Opaque);
		// the visible page is black, so the palette is set at once
		SetPalette(throneRoomPalette);
		DrawPage = 1;
		FlushKeyboard();
		MusicPlaying = true;

		torch = 0;
		torchToggle = true;
		rising = false;
		birdX = 300;
		birdFrame = 0;
		chancellorFrame = 0;
		heroFrame = 0;
		CopyPage(BackgroundPage, ComposedPage);
		DrawCharacters(ComposedPage);
		DrawText(ComposedPage, 0, 132);

		// any key lets the chancellor stand up
		bool done = false;

		do
		{
			long stepTime = Now;
			CopyPage(rising ? BackgroundPage : ComposedPage, DrawPage);
			DrawTorchesAndBird(DrawPage);

			if (rising)
				DrawCharacters(DrawPage);

			if (chancellorFrame == 6)
				done = true;

			if (KeyInBuffer)
			{
				FlushKeyboard();
				rising = true;
			}

			Flip();
			yield return NextTick(stepTime);
		}
		while (!done);

		FlushKeyboard();
		CopyPage(BackgroundPage, ComposedPage);
		DrawCharacters(ComposedPage);
		DrawText(ComposedPage, 1, 150);

		do
		{
			long stepTime = Now;
			CopyPage(ComposedPage, DrawPage);
			DrawTorchesAndBird(DrawPage);
			Flip();
			yield return NextTick(stepTime);
		}
		while (!KeyInBuffer);

		FlushKeyboard();

		foreach (var time in FadeOut())
			yield return time;

		ClearPage(0);
		ClearPage(1);
	}

	Picture ThroneRoomFrame(int number) => throneRoomFrames[number - 1];

	/// <summary>
	/// The chancellor and the party. The hero stands in the middle, the others look to him.
	/// </summary>
	void DrawCharacters(int page)
	{
		Blit(page, 145, 65, ThroneRoomFrame(chancellorFrame + 7));

		if (rising && chancellorFrame < 6)
			chancellorFrame++;

		for (int slot = 1; slot <= SlotCount; slot++)
		{
			int figure = (int)figures[slot - 1];

			if (figure == 0)
				continue;

			int x = SlotX[slot - 1];
			int y = FigureY[figure - 1 + (slot > 3 ? 3 : 0)];
			Blit(page, x, y, ThroneRoomFrame(slot == HeroSlot ? heroFrame + 21 : BodyFrames[figure - 1]));

			if (slot != HeroSlot && slot != HeroSlot + 3)
				Blit(page, x, y, ThroneRoomFrame(HeadFrames[(figure - 1) * 2 + (slot is 1 or 4 ? 0 : 1)]));
		}

		if (rising && heroFrame < 4)
			heroFrame++;
	}

	/// <summary>
	/// The torches change every 2 steps, the bird flies behind the windows (the pillars are drawn over it).
	/// </summary>
	void DrawTorchesAndBird(int page)
	{
		Blit(page, 115, 59, ThroneRoomFrame(torch + 4));
		Blit(page, 188, 59, ThroneRoomFrame(torch + 1));

		if (torchToggle)
			torch = torch < 2 ? torch + 1 : 0;

		torchToggle = !torchToggle;

		if (birdX > 240 || birdX < 49)
			Blit(page, birdX, 28 + (birdFrame > 3 ? 1 : 0), windowFrames[birdFrame]);

		birdFrame = (birdFrame + 1) & 7;

		if (--birdX == -16)
			birdX = 400;

		Blit(page, 0, 44, windowFrames[8]);
		Blit(page, 240, 44, windowFrames[9]);
	}

	#endregion

	#region Balcony

	IEnumerable<long> Balcony()
	{
		Blit(BackgroundPage, 0, 0, balcony, BlitMode.Opaque);
		SetPalette(balconyPalette);
		FlushKeyboard();

		bool logo = false;
		bool lastText = false;
		int moon = 0;
		int eagleX = 640;
		int eagleFrame = 0;
		int dragonX = 700;
		int dragonFrame = 0;

		for (int i = 0; i < heads.Length; i++)
			heads[i] = random.Next(4);

		CopyPage(BackgroundPage, ComposedPage);

		for (int i = 0; i < People.Length; i++)
			Blit(ComposedPage, People[i].X, BodyY[i], BalconyFrame(People[i].Body));

		CopyPage(ComposedPage, BackgroundPage);
		DrawText(ComposedPage, 2, 164);
		DrawPage = 0;
		FlushKeyboard();

		while (true)
		{
			long stepTime = Now;
			CopyPage(ComposedPage, DrawPage);
			int lookX;

			if (dragonX < 0)
			{
				// the dragon has passed, the people look at the red moon
				lookX = 230;

				if (!lastText)
				{
					lastText = true;
					CopyPage(BackgroundPage, ComposedPage);
					DrawText(ComposedPage, 3, 148);
					CopyPage(ComposedPage, DrawPage);
				}
			}
			else
			{
				lookX = dragonX / 2;
			}

			DrawHeads(lookX);

			// keys are ignored until the last text is shown
			if (lastText)
			{
				Blit(DrawPage, 226, 22, BalconyFrame(moon + 38));
				moon = (moon + 1) % 3;
			}
			else
			{
				FlushKeyboard();
			}

			Blit(DrawPage, dragonX / 2, DragonY[dragonFrame / 3], BalconyFrame(dragonFrame + 18));
			dragonFrame = (dragonFrame + 1) % 12;
			dragonX -= 3;

			Blit(DrawPage, eagleX / 2, EagleY[eagleFrame >> 1] + 20, BalconyFrame(eagleFrame + 30));
			eagleFrame = (eagleFrame + 1) % 8;
			eagleX -= 2;

			if (eagleX < -400)
			{
				// both fly by again
				eagleX = 640;
				dragonX = (random.Next(30) + 320) * 2;
			}

			if (logo || eagleX < 0)
			{
				// "ENDE" in the German version, "END" in the English one
				logo = true;
				var logoFrame = BalconyFrame(dos.German ? 1 : 2);
				Blit(DrawPage, Width / 2 - (logoFrame.Width >> 1), 32, logoFrame);
			}

			Flip();
			yield return NextTick(stepTime);

			if (KeyInBuffer && lastText)
				break;
		}

		foreach (var time in FadeOut())
			yield return time;

		MusicPlaying = false;
	}

	Picture BalconyFrame(int number) => balconyFrames[number - 1];

	/// <summary>
	/// The people turn their heads by one step towards the given x coordinate.
	/// </summary>
	void DrawHeads(int lookX)
	{
		for (int i = 0; i < People.Length; i++)
		{
			var person = People[i];
			int target = (person.X - lookX) / 88 + person.Offset;

			if (heads[i] < target)
				heads[i]++;
			else if (heads[i] > target)
				heads[i]--;

			Blit(DrawPage, person.X, person.Y, BalconyFrame(heads[i] + person.Head));
		}
	}

	#endregion

	#region Texts

	/// <summary>
	/// Draws a text with its shadow. The texts are separated by ^N, the last one ends with ^E.
	/// </summary>
	void DrawText(int page, int index, int y)
	{
		int line = 0;

		for (int count = 0; count < index && line < texts.Count; line++)
		{
			if (IsCommand(texts[line], 'N'))
				count++;
		}

		var lines = new List<byte[]>();

		do
		{
			lines.Add(texts[line++]);
		}
		while (line < texts.Count && !IsCommand(texts[line], 'N') && !IsCommand(texts[line], 'E'));

		foreach (var text in lines)
		{
			font.Draw(this, page, TextX + 1, y + 1, TextShadowColor, text);
			font.Draw(this, page, TextX, y, TextColor, text);
			y += TextLineHeight;
		}

		OnTextShown(lines);
	}

	#endregion
}
