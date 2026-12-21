using Amber.Assets.Common;

namespace Amberstar.GameData;

/// <summary>
/// The intro or the outro of the DOS version (INTRO.EXE and ENDGAME.EXE, separate programs of the original which
/// show the pictures of INTRO.VGA and ENDGAME.VGA in 256 colors). The program is simulated like the original
/// (pages, palette and timing) and gives the shown frames.
/// </summary>
public interface IDosCutscene
{
	public const int Width = 320;
	public const int Height = 200;

	/// <summary>
	/// Starts from the beginning.
	/// </summary>
	void Reset();

	/// <summary>
	/// Runs for the given time.
	/// </summary>
	void Advance(long microseconds);

	/// <summary>
	/// A key was pressed (the original checks the keyboard buffer, any key counts).
	/// </summary>
	void KeyPressed();

	bool Finished { get; }

	/// <summary>
	/// The music (<see cref="Music"/>) is played.
	/// </summary>
	bool MusicPlaying { get; }

	ISong? Music { get; }

	/// <summary>
	/// The shown frame (RGBA). <see cref="FrameCounter"/> changes when it changes.
	/// </summary>
	IGraphic Frame { get; }
	int FrameCounter { get; }

	/// <summary>
	/// A text (a page of the credits or a text of the outro) was drawn. The lines are separated by spaces.
	/// </summary>
	event Action<string>? TextShown;
}

/// <summary>
/// The figure of a party member in the throne room of the DOS outro.
/// </summary>
public enum DosOutroFigure
{
	None,
	Armoured,
	Robed,
	SmallHorned
}

public interface IDosOutro : IDosCutscene
{
	/// <summary>
	/// The figures of the 6 party slots (the game writes them when it ends, see <see cref="GetFigure"/>).
	/// The hero stands in the middle (slot 2), so the figures of the first 2 slots are swapped by the game.
	/// </summary>
	void SetPartyFigures(IReadOnlyList<DosOutroFigure> figures);

	/// <summary>
	/// The figure of a party member: robed if it has spell points, else by the class. Overloaded members and members
	/// which fled are not shown (the game checks the byte of the mental conditions).
	/// </summary>
	public static DosOutroFigure GetFigure(Class @class, int maxSpellPoints, MentalCondition mentalConditions)
	{
		if ((byte)mentalConditions >= (byte)MentalCondition.Overloaded)
			return DosOutroFigure.None;

		if (maxSpellPoints != 0)
			return DosOutroFigure.Robed;

		return @class switch
		{
			<= Class.Ranger => DosOutroFigure.Armoured,
			Class.Thief or Class.Monk => DosOutroFigure.SmallHorned,
			<= Class.Monster => DosOutroFigure.Robed,
			_ => DosOutroFigure.None
		};
	}
}
