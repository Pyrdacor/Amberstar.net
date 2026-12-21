using Amber.Common;
using Amberstar.Game.UI;
using Amberstar.GameData;

namespace Amberstar.Game.Screens;

/// <summary>
/// The intro or the outro of the DOS version (INTRO.EXE and ENDGAME.EXE in the original). They are simulated
/// like the original (see <see cref="IDosCutscene"/>) and their frames are shown. Any key continues like in the
/// original, the mouse button too (the original does not use the mouse). After the intro the game starts, after
/// the outro the game starts again (the original returns to DOS).
/// </summary>
internal sealed class DosCutsceneScreen(ScreenType type) : Screen
{
	const byte DisplayLayer = 200;
	const int HeroSlot = 1;

	IDosCutscene cutscene = null!;
	long microsecondTicks = 0;
	int frameCounter = 0;
	bool musicPlaying = false;
	bool finished = false;
	Image? image;

	public override ScreenType Type { get; } = type;

	public override ScreenFadeType FadeType { get; } = ScreenFadeType.None;
	public override bool CloseOnEscape { get; } = false;
	public override bool AllowInventoryAccess { get; } = false;
	public override bool AllowCharacterSelection { get; } = false;
	public override bool UpdateWhilePaused { get; } = true;

	/// <summary>
	/// The texts which were shown (used by scenario scripts).
	/// </summary>
	internal List<string> ShownTexts { get; } = [];

	public override void Open(Action? closeAction)
	{
		base.Open(closeAction);

		if (Type == ScreenType.Outro)
		{
			var outro = Game.AssetProvider.DosOutro!;
			outro.SetPartyFigures(GetPartyFigures());
			cutscene = outro;
		}
		else
		{
			cutscene = Game.AssetProvider.DosIntro!;
		}

		cutscene.Reset();
		cutscene.TextShown += TextShown;
		microsecondTicks = 0;
		musicPlaying = false;
		finished = false;
		ShownTexts.Clear();
		Game.Cursor.Visible = false;
		image = new Image(Game, new Position(0, 0), new Size(IDosCutscene.Width, IDosCutscene.Height),
			Game.GraphicIndexProvider.GetDosCutsceneIndex(), DisplayLayer, Layer.TrueColor, 0, true);
		ShowFrame();
	}

	public override void Close()
	{
		cutscene.TextShown -= TextShown;
		image?.Destroy();
		image = null;
		Game.Cursor.Visible = true;

		if (musicPlaying)
		{
			musicPlaying = false;
			Game.PlaySong(0);
		}

		base.Close();
	}

	/// <summary>
	/// The game writes the figure of each party member when it ends (the hero is moved to the middle).
	/// </summary>
	List<DosOutroFigure> GetPartyFigures()
	{
		var figures = Enumerable.Repeat(DosOutroFigure.None, Game.MaxPartyMembers).ToList();

		foreach (var (slot, partyMember) in Game.State.PartyMembersWithSlot)
		{
			if (partyMember != null)
			{
				figures[slot] = IDosOutro.GetFigure(partyMember.Class, partyMember.SpellPoints.MaxValue,
					partyMember.MentalConditions);
			}
		}

		(figures[0], figures[HeroSlot]) = (figures[HeroSlot], figures[0]);

		return figures;
	}

	void TextShown(string text)
	{
		ShownTexts.Add(text);
		Game.ScriptTextShown(text);
	}

	public override bool KeyDown(Key key, KeyModifiers keyModifiers)
	{
		cutscene.KeyPressed();

		return true;
	}

	public override bool MouseDown(Position position, MouseButtons buttons, KeyModifiers keyModifiers)
	{
		if (buttons == MouseButtons.Left)
			cutscene.KeyPressed();

		return true;
	}

	public override void Update(long elapsedTicks)
	{
		base.Update(elapsedTicks);

		if (finished)
			return;

		microsecondTicks += elapsedTicks * 1_000_000;
		long microseconds = microsecondTicks / Game.TicksPerSecond;
		microsecondTicks %= Game.TicksPerSecond;
		cutscene.Advance(microseconds);

		if (cutscene.MusicPlaying != musicPlaying)
		{
			musicPlaying = cutscene.MusicPlaying;
			if (cutscene.Music != null)
				Game.PlaySong(musicPlaying ? (Type == ScreenType.Outro ? Game.OutroSong : Game.IntroSong) : 0);
		}

		if (cutscene.FrameCounter != frameCounter)
			ShowFrame();

		if (cutscene.Finished)
		{
			finished = true;

			if (Type == ScreenType.Outro)
			{
				// The restart closes all screens (also the outro).
				Game.RestartGame();
			}
			else
			{
				Game.IntroFinished();
			}
		}
	}

	void ShowFrame()
	{
		frameCounter = cutscene.FrameCounter;
		Game.GetRenderLayer(Layer.TrueColor).Config.Texture!.UpdateGraphic(Game.GraphicIndexProvider.GetDosCutsceneIndex(), cutscene.Frame);
	}
}
