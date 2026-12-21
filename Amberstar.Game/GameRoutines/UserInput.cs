using Amber.Common;
using Amberstar.Game.Screens;
using Amberstar.Game.UI;

namespace Amberstar.Game;

partial class Game
{
    readonly Action<Position> setMousePosition;
    readonly Func<List<Key>> pressedKeyProvider;	
    List<Key>? pressedKeys = null;
    Rect? mouseTrapArea = null;
	Position lastMousePosition = new();

    internal bool InputEnabled { get; private set; } = true;		
	internal bool Paused { get; private set; } = false;

	// The password of the cheat mode of the original (stored encrypted in the program, checked at $1086).
	const string CheatPassword = "TEMPUS FUGIT";
	int cheatPasswordPosition = 0;

	internal bool CheatMode { get; private set; } = false;

	/// <summary>
	/// The cheat mode is activated by typing its password anywhere. A wrong key starts it again.
	/// </summary>
	void CheckCheatPassword(char ch)
	{
		if (CheatMode)
			return;

		ch = char.ToUpperInvariant(ch);

		if (ch != CheatPassword[cheatPasswordPosition])
			cheatPasswordPosition = ch == CheatPassword[0] ? 1 : 0;
		else if (++cheatPasswordPosition == CheatPassword.Length)
		{
			CheatMode = true;

			if (ScreenHandler.ActiveScreen is IMapScreen)
				ShowTextMessage(TextManager.ToGameCharacters(GetProgramText(ProgramText.CheatModeOn)));
		}
	}

	/// <summary>
	/// The key which produced the character of the following key char event.
	/// </summary>
	internal Key LastKeyDown { get; private set; } = Key.Invalid;

	/// <summary>
	/// Chooses the next window mode. This is possible with F11 on every screen.
	/// </summary>
	internal void SelectNextWindowMode()
	{
		Configuration.WindowMode = (WindowMode)(((int)Configuration.WindowMode + 1) % Enum.GetValues<WindowMode>().Length);
		(ScreenHandler.ActiveScreen as SettingsScreen)?.UpdateTexts();
		SettingsChanged();
	}

	public void KeyDown(Key key, KeyModifiers keyModifiers)
	{
		LastKeyDown = key;

		if (ScreenHandler.ScreensAreChanging)
			return;

		if (key == Key.F10)
			PlaySong(1);
		else if (key == Key.F11)
		{
			SelectNextWindowMode();
			return;
		}
		// F1 to F6 open the inventories of the party members like in the original, so quick save and load use F7 and F9
		else if (key == Key.F7 && SavegamePath != null && ScreenHandler.ActiveScreen is IMapScreen)
		{
			// quick save
			SaveGame();
			ShowTextMessage(TextManager.ToGameCharacters(GetProgramText(ProgramText.GameSaved)));
			return;
		}
        // quick load (also between the rounds of a battle)
        else if (key == Key.F9 && HasSavegame && ScreenHandler.ActiveScreen is IMapScreen or BattleScreen { Executing: false, WaitingForClick: false })
        {
            TryLoadGameAndContinue(null);
            return;
        }

        if (!InputEnabled)
			return;

		// [ D ] selects the music in the cheat mode of the original. Here D also moves the party, so it is Ctrl+D.
		if (CheatMode && key == Key.LetterA + 3 && keyModifiers == KeyModifiers.Control && ScreenHandler.ActiveScreen is IMapScreen)
		{
			ScreenHandler.PushScreen(ScreenType.Jukebox);
			return;
		}

		if (ScreenHandler.ActiveScreen?.KeyDown(key, keyModifiers) == true)
			return;
	}

	public void KeyUp(Key key, KeyModifiers keyModifiers)
	{
		if (!InputEnabled || ScreenHandler.ScreensAreChanging)
			return;

		if (ScreenHandler.ActiveScreen?.KeyUp(key, keyModifiers) == true)
			return;
	}

	public void KeyChar(char ch, KeyModifiers keyModifiers)
	{
		if (!InputEnabled || ScreenHandler.ScreensAreChanging)
			return;

		CheckCheatPassword(ch);

		if (ScreenHandler.ActiveScreen?.KeyChar(ch, keyModifiers) == true)
			return;
	}

	public void MouseDown(Position position, MouseButtons buttons, KeyModifiers keyModifiers)
	{
		if (!InputEnabled || ScreenHandler.ScreensAreChanging)
			return;

		if (ScreenHandler.ActiveScreen?.MouseDown(position, buttons, keyModifiers) == true)
			return;
	}

	public void MouseUp(Position position, MouseButtons buttons, KeyModifiers keyModifiers)
	{
		if (!InputEnabled)
			return;

		if (ScreenHandler.ActiveScreen?.MouseUp(position, buttons, keyModifiers) == true)
			return;
	}

	public void MouseMove(Position position, MouseButtons buttons)
	{
        if (mouseTrapArea != null)
		{
			var newPosition = new Position
			(
				MathUtil.Limit(mouseTrapArea.Value.Left, position.X, mouseTrapArea.Value.Right - 1),
				MathUtil.Limit(mouseTrapArea.Value.Top, position.Y, mouseTrapArea.Value.Bottom - 1)
			);

			if (position != newPosition)
			{
				position = newPosition;
				setMousePosition(position);
			}
        }
		else
		{
			// The mouse may leave the window, the cursor stays at the border then.
            position = new Position
            (
                MathUtil.Limit(0, position.X, VirtualScreenWidth - 1),
                MathUtil.Limit(0, position.Y, VirtualScreenHeight - 1)
            );
        }

        lastMousePosition = position;
        Cursor.Position = position;

		if (!InputEnabled)
			return;

		ScreenHandler.ActiveScreen?.MouseMove(position, buttons);
	}

	public void MouseWheel(Position position, float scrollX, float scrollY, MouseButtons buttons)
	{
		if (!InputEnabled)
			return;

		if (ScreenHandler.ActiveScreen?.MouseWheel(position, scrollX, scrollY, buttons) == true)
			return;
    }

    public void TrapMouse(Rect rect)
    {
		mouseTrapArea = rect;

		var position = lastMousePosition;

		position = new Position(MathUtil.Limit(rect.Left, position.X, rect.Right - 1), MathUtil.Limit(rect.Top, position.Y, rect.Bottom - 1));

		if (position != lastMousePosition)
		{
            setMousePosition(position);
        }
    }

	internal void TrapMouseInPortraitArea() => TrapMouse(PortraitArea);

	public void UntrapMouse()
	{
		mouseTrapArea = null;
		ScreenHandler.ActiveScreen?.MouseMove(lastMousePosition, MouseButtons.None);
    }

	public void SimulateMouseMoveWithoutButton() => MouseMove(lastMousePosition, MouseButtons.None);

    internal bool IsKeyDown(Key key) => InputEnabled && (pressedKeys ??= pressedKeyProvider()).Contains(key);

	internal bool IsKeyDown(char ch) => InputEnabled && (pressedKeys ??= pressedKeyProvider()).Contains(KeyByChar(ch));

	private static Key KeyByChar(char ch)
	{
		if (ch >= '0' && ch <= '9')
			return Key.Number0 + ch - '0';
		else if (ch >= 'A' && ch <= 'Z')
			return Key.LetterA + ch - 'A';
		else if (ch >= 'a' && ch <= 'z')
			return Key.LetterA + ch - 'a';
		else if (ch == '\n')
			return Key.Enter;
		else if (ch == ' ')
			return Key.Space;
		else
			return Key.Invalid;
	}

	internal void Pause()
	{
		Paused = true;
	}

	internal void Resume()
	{
		Paused = false;
	}

	internal void EnableInput(bool enable)
	{
		InputEnabled = enable;
	}
}
