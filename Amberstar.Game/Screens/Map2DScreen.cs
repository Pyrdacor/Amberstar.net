using Amber.Common;
using Amber.Renderer.Common;
using Amberstar.Game.Events;
using Amberstar.Game.UI;
using Amberstar.GameData;
using Amberstar.GameData.Events;
using Amberstar.GameData.Serialization;

namespace Amberstar.Game.Screens;

internal class Map2DScreen : ButtonGridScreen, IScriptMapScreen
{
	class WorldMap : IMap2D
	{
		IMap2D[] maps = [];
		int[] mapIndices = [];
		readonly Dictionary<int, IMap2D> mapCache = [];
		List<IEvent> events = [];
		Tile2D[] tiles = [];

		IMap IMapEventProvider.Map => this;

		public int Index => maps[0].Index;

        public int Width => WorldMapWidth * 2;

		public int Height => WorldMapHeight * 2;

		public MapType Type => MapType.Map2D;

		public MapFlags Flags => maps[0].Flags;

		public string Name => maps[0].Name;

        public int SongIndex => WorldMapSongs[(int)TravelType.Walk];

        public MapCharacter[] Characters => [];

		public Position[][] CharacterPositions => [];

		public List<IEvent> Events => events;

		public int TilesetIndex => maps[0].TilesetIndex;

		public Tile2D[] Tiles => tiles;

		public int UpperLeftMapIndex { get; private set; }

		public void SetMaps(IMap2D[] maps, int[] mapIndices)
		{
			this.maps = maps;
			this.mapIndices = mapIndices;
			UpperLeftMapIndex = mapIndices[0];

			for (int i = 0; i < 4; i++)
				this.mapCache.TryAdd(mapIndices[i], maps[i]);

			events = maps.SelectMany(map => map.Events).ToList();

			tiles = new Tile2D[Width * Height];

			for (int y = 0; y < WorldMapHeight; y++)
			{
				for (int x = 0; x < WorldMapWidth; x++)
				{
					tiles[x + y * Width] = maps[0].Tiles[x + y * WorldMapWidth];
				}

				for (int x = 0; x < WorldMapWidth; x++)
				{
					tiles[WorldMapWidth + x + y * Width] = maps[1].Tiles[x + y * WorldMapWidth];
				}
			}

			for (int y = 0; y < WorldMapHeight; y++)
			{
				for (int x = 0; x < WorldMapWidth; x++)
				{
					tiles[x + (y + WorldMapHeight) * Width] = maps[2].Tiles[x + y * WorldMapWidth];
				}

				for (int x = 0; x < WorldMapWidth; x++)
				{
					tiles[WorldMapWidth + x + (y + WorldMapHeight) * Width] = maps[3].Tiles[x + y * WorldMapWidth];
				}
			}
		}

		public IMap2D? GetMapByIndex(int index) => mapCache.GetValueOrDefault(index);

		/// <summary>
		/// Gets the 0-based world map position of a 1-based position of a world map part
		/// or null if the part is not shown.
		/// </summary>
		public Position? GetPosition(int mapIndex, int x, int y)
		{
			int part = Array.IndexOf(mapIndices, mapIndex);

			if (part == -1)
				return null;

			return new((part % 2) * WorldMapWidth + x - 1, (part / 2) * WorldMapHeight + y - 1);
		}

		/// <summary>
		/// Gets the world map part at a 0-based position.
		/// </summary>
		public IMap2D GetPartAt(int x, int y) => maps[(x < WorldMapWidth ? 0 : 1) + (y < WorldMapHeight ? 0 : 2)];

		/// <summary>
		/// Changes a tile of a world map part at a 1-based position of that part.
		/// </summary>
		public void ChangeTile(int mapIndex, int x, int y, int tileIndex)
		{
			int part = Array.IndexOf(mapIndices, mapIndex);

			if (part == -1 || maps[part] is not MapInstance2D mapPart)
				return;

			mapPart.ChangeTile(x, y, tileIndex);

			int offsetX = (part % 2) * WorldMapWidth;
			int offsetY = (part / 2) * WorldMapHeight;
			tiles[offsetX + x - 1 + (offsetY + y - 1) * Width] = mapPart.Tiles[x - 1 + (y - 1) * WorldMapWidth];
		}

		public IEvent? GetEvent(Game Game, int x, int y, bool onlyActive = true)
		{
			return GetEventWithIndex(Game, x, y, onlyActive)?.Event;
        }

        public (int Index, IEvent Event)? GetEventWithIndex(Game Game, int x, int y, bool onlyActive = true)
        {
            int eventIndex;
            IMap2D map;

            static int AdjustEventIndex(int eventIndex, int offset)
            {
                if (eventIndex == 0)
                    return 0;

                return offset + eventIndex;
            }

            if (x < WorldMapWidth)
            {
                if (y < WorldMapHeight)
                {
                    map = maps[0];
                    eventIndex = maps[0].Tiles[x + y * WorldMapWidth].Event;
                }
                else
                {
                    map = maps[2];
                    eventIndex = AdjustEventIndex(maps[2].Tiles[x + (y - WorldMapHeight) * WorldMapWidth].Event, 2 * IMap.EventCount);
                }
            }
            else
            {
                if (y < WorldMapHeight)
                {
                    map = maps[1];
                    eventIndex = AdjustEventIndex(maps[1].Tiles[x - WorldMapWidth + y * WorldMapWidth].Event, 1 * IMap.EventCount);
                }
                else
                {
                    map = maps[3];
                    eventIndex = AdjustEventIndex(maps[3].Tiles[x - WorldMapWidth + (y - WorldMapHeight) * WorldMapWidth].Event, 3 * IMap.EventCount);
                }
            }

            if (eventIndex == 0)
                return null;

            if (onlyActive && !Game.IsEventActive(map, events[eventIndex - 1]))
                return null;

            return (eventIndex, events[eventIndex - 1]);
        }
    }

    // Note: In original you could only move by mouse or buttons on 2D maps.
    // On world maps the travel types had a delay which was given in number
    // of vertical blanks after each step (After_move): 5, 2, 3, 2, 4, 0, 0.
    // In cities there was no delay, but each step waited for 3 vertical blanks
    // (Do_control_icons, the step and the main loop) and the map was drawn twice.
    // That is about 4 to 6 vertical blanks at 50 Hz, so about 0.1 seconds per step.
    // This felt too fast, so it is 0.2 seconds like walking on the world map.
    const int CityTicksPerStep = 12;
	// A short key press must not cause a second step, also not with fast means of travel.
	const int MinTicksTillFirstRepeat = 12;
	const int WorldMapBaseTicksPerStep = 2;
	const long OuchDisplayTime = Game.TicksPerSecond / 6;
	static readonly Dictionary<TravelType, int> TicksPerStep = new()
	{
		{ TravelType.Walk, 6 * WorldMapBaseTicksPerStep },
		{ TravelType.Horse, 3 * WorldMapBaseTicksPerStep },
		{ TravelType.Raft, 4 * WorldMapBaseTicksPerStep },
		{ TravelType.Ship, 3 * WorldMapBaseTicksPerStep },
		{ TravelType.MagicDisc, 5 * WorldMapBaseTicksPerStep },
		{ TravelType.Eagle, 1 * WorldMapBaseTicksPerStep },
		{ TravelType.SuperChicken, 1 * WorldMapBaseTicksPerStep },
	};

	const int TilesPerRow = 11;
	const int TileRows = 9;
	const int TileWidth = 16;
	const int TileHeight = 16;
	const int MapViewWidth = TilesPerRow * TileWidth;
	const int MapViewHeight = TileRows * TileHeight;
    const int WorldMapWidthInMaps = 8;
	const int WorldMapHeightInMaps = 8;
	const int WorldMapCount = WorldMapWidthInMaps * WorldMapHeightInMaps;
	public const int WorldMapWidth = 50;
	public const int WorldMapHeight = 50;
	const int WorldMapPreloadOffset = 12;
	// the songs of the travel types on the world map (Set_map_music in the original)
	static readonly int[] WorldMapSongs = [5, 3, 2, 2, 4, 4, 4];
	const int OffsetX = 16;
	const int OffsetY = 49;
	const int RenderOrderOffset = TileHeight / 4;
	// The tile of a transport is this 1-based tile index plus the travel type.
	const int TransportTileIndex = 244;
	// The tile of the shadow (Do_shadow in the original)
	const int ShadowTileIndex = 1;
	// A person on this overlay tile sleeps (SleepingIcon in EYE.ASM of the original).
	const int SleepingTile = 148;
	readonly List<ISprite> transportSprites = [];
	const byte DarknessDisplayLayer = 1;
	DarknessOverlay? darkness;
	int lightRadius = -1;
	const int MinScrollX = TilesPerRow / 2;
	const int MinScrollY = TileRows / 2 + 1;
	IMap2D? map;
	WorldMap? worldMap;
	ITileset[]? tilesets;
	bool mapLoaded;
	readonly Dictionary<int, IAnimatedSprite> underlay = [];
	readonly Dictionary<int, IAnimatedSprite> overlay = [];
    readonly List<Characters.MapCharacter> characters = [];

	/// <summary>
	/// The characters which are on the map now (not removed and present at the current date).
	/// </summary>
	internal IEnumerable<Characters.MapCharacter> PresentCharacters =>
		characters.Where(character => character.IsPresent(Game.State) && Game.State.IsMapCharacterActive(map!.Index, 1 + character.Index));

	IEnumerable<Position> IMapScreen.GetCharacterPositions() => PresentCharacters.Select(character => character.Position);
    readonly List<ISprite> mapCharacters = [];
    ISprite? player;
    ISprite? ouchBubble;
	long ouchBubbleDeleteActionIndex = -1;
    int lastScrollX = -1;
	int lastScrollY = -1;
	int tileGraphicOffset = 0;
	int moveX = 0;
	int moveY = 0;
	long moveTickCounter = 0;
	long lastMoveStartTicks = 0;
	long currentTicks = 0;
	TravelType playedTravelType = TravelType.Walk;
	bool additionalMoveRequested = false;
	bool screenPushPlayerWasVisible = false;
	// the party was teleported while a screen covered the map (e.g. a scroll in the inventory)
	bool teleportedWhileCovered = false;
	SpecialItemDisplay? specialItemDisplay;
	byte palette = 0;
	long delayedMoveActionIndex = -1;
	bool mouseDown = false;
    IRenderText? mapNameText;

    public override ScreenType Type { get; } = ScreenType.Map2D;
    public override ScreenFadeType FadeType { get; } = ScreenFadeType.None;
    // the map is the lowest screen, nothing would be shown without it
    public override bool CloseOnEscape { get; } = false;
    public IMap2D Map => map!;

    internal override byte ButtonGridPaletteIndex => palette;

    internal void MapChanged()
	{
		// The teleport might have cleared the delayed action which hides it.
		HideOuchBubble();
		LoadMap(Game.State.MapIndex);
        ShowMapName();
        AfterMove(moved: false);
	}

	public override void Init()
	{
		base.Init();

		tilesets = [Game.AssetProvider.TilesetLoader.LoadTileset(1), Game.AssetProvider.TilesetLoader.LoadTileset(2)];

		specialItemDisplay = new(Game);

		Game.Time.MinuteChanged += () =>
		{
			// e.g. the clock or the day/night display
			if (Game.ScreenHandler.ActiveScreen?.Type == ScreenType.Map2D)
				UpdateSpecialItems();
		};
	}

	public override void ScreenPushed(Screen screen)
	{
		base.ScreenPushed(screen);

		// Don't move any further
		ResetMovement();
		HideOuchBubble();

		if (!screen.Transparent)
		{
			darkness!.Visible = false;
			underlay.Values.ToList().ForEach(tile => tile.Visible = false);
			overlay.Values.ToList().ForEach(tile => tile.Visible = false);
			screenPushPlayerWasVisible = player!.Visible;
			player!.Visible = false;
			transportSprites.ForEach(sprite => sprite.Visible = false);
            mapNameText!.Visible = false;

			mapCharacters.ForEach(c => c.Visible = false);

			if (specialItemDisplay != null)
				specialItemDisplay.Covered = true;
        }

		Game.Pause();
	}

	public override void ScreenPopped(Screen screen)
	{
		if (!screen.Transparent)
		{
			if (specialItemDisplay != null)
				specialItemDisplay.Covered = false;

			SetLayout();
            underlay.Values.ToList().ForEach(tile => tile.Visible = true);
			overlay.Values.ToList().ForEach(tile => tile.Visible = true);
			player!.Visible = screenPushPlayerWasVisible;
            mapNameText!.Visible = true;
            UpdateMap();
			darkness!.Visible = true;
        }

		// e.g. a light spell was cast
		UpdateLight(false);
		// e.g. a special item was used
		UpdateSpecialItems();

		base.ScreenPopped(screen);

		if (teleportedWhileCovered && Game.ScreenHandler.ActiveScreen == this)
		{
			teleportedWhileCovered = false;
			AfterMove();
		}

		Game.Resume();
	}

	public override void Open(Action? closeAction)
	{
		// The buttons are set up by the base class before the new map is loaded. The old map must not be used
		// then, as the party position already belongs to the new map.
		mapLoaded = false;
        base.Open(closeAction);

        moveTickCounter = 0;
		// there was no step yet, so the first one isn't delayed
		lastMoveStartTicks = long.MinValue / 2;
		currentTicks = 0;
		additionalMoveRequested = false;
		mouseDown = false;

        Game.Time.MinuteChanged -= MinuteChanged;
        Game.Time.MinuteChanged += MinuteChanged;

		SetLayout();
		LoadMap(Game.State.MapIndex);
		mapLoaded = true;
		RequestButtonSetup();
        ShowMapName();
        InitPlayer();
		// An event of the first tile can open a screen at once when a fade is running (e.g. when a game is loaded).
		darkness ??= new(Game, new Rect(OffsetX, OffsetY, MapViewWidth, MapViewHeight), DarknessDisplayLayer);
		darkness.Visible = true;
		AfterMove(moved: false);
		UpdateLight(true);
	}

	/// <summary>
	/// Shows the light circle around the party (Display_night_circle in the original).
	/// The radius changes by 2 pixels per update unless the change is immediate.
	/// </summary>
	private void UpdateLight(bool immediately)
	{
		if (darkness == null || player == null)
			return;

		int? targetRadius = Game.GetLightRadius(map!);

		if (targetRadius == null)
		{
			lightRadius = -1;
			darkness.Hide();
			return;
		}

		if (immediately || lightRadius < 0)
			lightRadius = targetRadius.Value;
		else if (lightRadius < targetRadius)
			lightRadius = Math.Min(targetRadius.Value, lightRadius + 2);
		else if (lightRadius > targetRadius)
			lightRadius = Math.Max(targetRadius.Value, lightRadius - 2);

		if (lightRadius > Game.MaxLightRadius)
			darkness.Hide();
		else
			darkness.Show(player.Position + new Position(TileWidth / 2, TileHeight / 2), lightRadius);
	}

	internal int? ScriptLightRadius => darkness?.ScriptShown == true ? lightRadius : null;

    private void MinuteChanged()
    {
        // The handlers of the time run after the step. The map is closed if the last party member died in it.
        if (Game.Paused || player == null)
            return;

        foreach (var character in characters)
        {
            character.Update(Game);
        }

		FillMap(lastScrollX, lastScrollY, true);
    }

    private void SetLayout()
	{
        Game.SetLayout(Layout.Map2D, palette);
    }

    private void ShowMapName()
    {
		mapNameText?.Delete();
        mapNameText = Game.TextManager.Create(map!.Name, 15, TextManager.TransparentPaper, palette);
        mapNameText.ShowInArea(OffsetX, OffsetY - mapNameText.LineHeight - 3, TilesPerRow * TileWidth, TileRows * TileHeight, 100, TextAlignment.Center);
    }

    protected override void ButtonClicked(int index)
	{
		if (Game.ButtonLayout == ButtonLayout.Movement)
		{
			if (index == 4)
			{
				Game.Time.Tick();
				return;
			}

			int moveX = index % 3 - 1;
			int moveY = index / 3 - 1;

			if (moveY < 0)
				Game.State.PartyDirection = Direction.Up;
			else if (moveY > 0)
				Game.State.PartyDirection = Direction.Down;
			else if (moveX < 0)
				Game.State.PartyDirection = Direction.Left;
			else if (moveX > 0)
				Game.State.PartyDirection = Direction.Right;

			if (currentTicks - lastMoveStartTicks >= GetTicksPerStep())
			{
				lastMoveStartTicks = currentTicks;
				if (MovePlayer(moveX, moveY))
					AfterMove();
			}
		}
		else // Actions
		{
			var buttonType = GetButtonType(index);

			Rect CreateActionCursorTrapArea(bool mouth)
			{
                var playerPosition = Game.State.PartyPosition;
                var playerRenderPosition = new Position(OffsetX + (playerPosition.X - lastScrollX) * TileWidth, OffsetY + (playerPosition.Y - lastScrollY) * TileHeight);

				int range = mouth ? 2 : 1;

				var startPosition = new Position
				(
					MathUtil.Limit(OffsetX + 7, playerRenderPosition.X - (range - 1) * TileWidth - TileWidth / 2, OffsetX + MapViewWidth - 1),
					MathUtil.Limit(OffsetY + 7, playerRenderPosition.Y - (range - 1) * TileHeight - TileHeight / 2, OffsetY + MapViewHeight - 1)
				);
				var size = new Size
				(
					Math.Min((range * 2) * TileWidth, OffsetX + MapViewWidth - startPosition.X - 8),
					Math.Min((range * 2) * TileHeight, OffsetY + MapViewHeight - startPosition.Y - 8)
				);

				return new Rect(startPosition, size);
            }

			switch (buttonType)
			{
				case ButtonType.Eye:
					Game.Cursor.CursorType = CursorType.Eye;
					Game.TrapMouse(CreateActionCursorTrapArea(mouth: false));
                    break;
                case ButtonType.Ear:
                    Game.Listen();
                    break;
                case ButtonType.Mouth:
                    Game.Cursor.CursorType = CursorType.Mouth;
                    Game.TrapMouse(CreateActionCursorTrapArea(mouth: true));
                    break;
				case ButtonType.Disk:
					Game.ScreenHandler.PushScreen(ScreenType.Options);
					break;
				case ButtonType.PartyPositions:
					Game.ScreenHandler.PushScreen(ScreenType.CombatPositions);
					break;
				case ButtonType.Camp:
					Game.OpenCamp();
					break;
				case ButtonType.UseMagic:
					Game.CastSpell(Game.GetMapSpellLocation());
					break;
				case ButtonType.UseTransport:
					ChangeTravelType();
					break;
                // TODO
            }
		}
	}

	protected override void SetupButtons(ButtonGrid buttonGrid)
	{
		if (!mapLoaded)
			return;

		if (Game.ButtonLayout == ButtonLayout.Movement)
		{
			// Upper row
			buttonGrid.SetButton(0, ButtonType.ArrowUpLeft);
			buttonGrid.SetButton(1, ButtonType.ArrowUp);
			buttonGrid.SetButton(2, ButtonType.ArrowUpRight);
			// Middle row
			buttonGrid.SetButton(3, ButtonType.ArrowLeft);
			buttonGrid.SetButton(4, ButtonType.Sleep);
			buttonGrid.SetButton(5, ButtonType.ArrowRight);
			// Lower row
			buttonGrid.SetButton(6, ButtonType.ArrowDownLeft);
			buttonGrid.SetButton(7, ButtonType.ArrowDown);
			buttonGrid.SetButton(8, ButtonType.ArrowDownRight);

			bool enableMoveButtons = !Game.PartyOverloaded && (Game.State.ActivePartyMember?.CanMove(inBattle: false) ?? false);

            for (int i = 0; i< 9; i++)
			{
				if (i != 4)
					buttonGrid.EnableButton(i, enableMoveButtons);
			}
		}
		else // Actions
		{
			// Upper row
			buttonGrid.SetButton(0, ButtonType.Eye);
			buttonGrid.SetButton(1, ButtonType.Ear);
			buttonGrid.SetButton(2, ButtonType.Mouth);
			// Middle row
			buttonGrid.SetButton(3, ButtonType.UseTransport);
			buttonGrid.EnableButton(3, CanChangeTravelType());
			buttonGrid.SetButton(4, ButtonType.UseMagic);
			buttonGrid.SetButton(5, ButtonType.Camp);
			buttonGrid.EnableButton(5, CanCamp());
			// Lower row
			buttonGrid.SetButton(6, ButtonType.Map);
			buttonGrid.EnableButton(6, false);
			buttonGrid.SetButton(7, ButtonType.PartyPositions);
			buttonGrid.SetButton(8, ButtonType.Disk);
		}
	}

	public override void Close()
	{
		// Don't move any further
		ResetMovement();

        Game.Time.MinuteChanged -= MinuteChanged;

        ClearMap();
		darkness?.Hide();
		transportSprites.ForEach(sprite => sprite.Visible = false);
		transportSprites.Clear();
		lightRadius = -1;
		player!.Visible = false;
		player = null;
        characters.Clear();

		mapCharacters.ForEach(c => c.Visible = false);
		mapCharacters.Clear();

		HideOuchBubble();

		specialItemDisplay?.Hide();
        mapNameText!.Delete();

        base.Close();
	}

	private void ResetMovement()
	{
		moveX = 0;
		moveY = 0;
		mouseDown = false;
		Game.DeleteDelayedActions(delayedMoveActionIndex);
	}

	public override void Update(long elapsedTicks)
	{
		if (Game.Paused || !Game.InputEnabled || Game.ScreenHandler.ScreenIsOpening)
			ResetMovement();

		if (elapsedTicks == 0)
			return;

        currentTicks += elapsedTicks;
		UpdateHeldButton(elapsedTicks);
		UpdateHeldZzz(elapsedTicks);

		if (worldMap != null && Game.State.TravelType != playedTravelType)
			PlayMapSong();

		UpdateLight(false);
		UpdateAnimations(elapsedTicks);

		if (moveX != 0 || moveY != 0)
		{
			moveTickCounter += elapsedTicks;

			var ticksPerStep = GetTicksPerStep();

			if (ticksPerStep > 0 && moveTickCounter >= ticksPerStep)
			{
				bool moved = false;

				while (moveTickCounter >= ticksPerStep)
				{
					if (MovePlayer(moveX, moveY))
					{
						moved = true;
						moveTickCounter -= ticksPerStep;
					}
					else
					{
						moveTickCounter = 0;
						break;
					}
				}

				if (moved)
					AfterMove();
			}
		}
		else
		{
			moveTickCounter = 0;
		}
	}

	private bool MovePlayer(int x, int y)
	{
		additionalMoveRequested = false;

		if (Game.PartyOverloaded)
			return false;

		var oldPosition = Game.State.PartyPosition;
		int newX = MathUtil.Limit(0, oldPosition.X + x, map!.Width - 1);
		int newY = MathUtil.Limit(0, oldPosition.Y + y, map.Height - 1);

		// the noclip cheat moves through everything
		if (!Game.NoClip && TileBlocksMovement(newX, newY))
		{
			if (newY != oldPosition.Y && !TileBlocksMovement(oldPosition.X, newY))
			{
				// only move in y direction
				Game.State.SetPartyPosition(oldPosition.X, newY);
				return true;
			}
			else if (newX != oldPosition.X && !TileBlocksMovement(newX, oldPosition.Y))
			{
				// only move in x direction
				Game.State.SetPartyPosition(newX, oldPosition.Y);
				return true;
			}
			else
			{
				// stop as we hit an obstacle
				ShowOuchBubble();
				UpdateSpecialItems(); // the direction might have changed
				return false;
			}
		}

		// Can move
		Game.State.SetPartyPosition(newX, newY);
		return true;
	}

	private bool TileBlocksMovement(int x, int y)
	{
		// Some events like teleports seem to allow movement. (TODO: any other events?)
		var @event = GetEvent(x, y);
		// With these transports only the tiles decide (Movement_check_2D in the original).
		bool onTransport = Game.State.TravelType is TravelType.Horse or TravelType.Raft or TravelType.Ship;

		// The tiles already block the entrance of Twinlake like in the original. This also covers exits
		// with passable tiles, as the transport would be lost at the exits to cities, caves and so on.
		// But if the party can't get off here (e.g. in the deep water next to the whirlpool to the realm
		// of Vielauge) only the tiles decide like in the original, otherwise the exit can't be reached.
		if (onTransport && @event?.Type is EventType.MapExit or EventType.TravelExit && CanLeaveTransport())
			return true;

		if (@event != null && !onTransport)
		{
			// TODO: we should check if the event is still active
			if (@event.Type == EventType.MapExit ||
				@event.Type == EventType.Teleporter ||
				@event.Type == EventType.TrapDoor ||
                @event.Type == EventType.Door ||
                @event.Type == EventType.Place ||
                @event.Type == EventType.TravelExit ||
				(@event.Type == EventType.WindGate && Game.State.HasWindChain))
				return false;
		}

		var targetTile = map!.Tiles[x + y * map.Width];
		
		if (targetTile.Overlay != 0)
		{
            var flags = GetTileInfo(targetTile.Overlay).Flags;

			if (!flags.HasFlag(TileFlags.UnderlayHasPriority))
				return BlocksMovement(flags);
        }

		if (targetTile.Underlay == 0)
			return false;

		return BlocksMovement(GetTileInfo(targetTile.Underlay).Flags);
	}

	private bool BlocksMovement(TileFlags flags)
	{
		return flags.HasFlag(TileFlags.BlockAllMovement) || !flags.HasFlag((TileFlags)(1 << (8 + (int)Game.State.TravelType)));
	}

	private void UpdateMap()
	{
        if (worldMap != null)
            UpdateWorldMap();

        var playerPosition = Game.State.PartyPosition;

        FillMap(playerPosition.X - TilesPerRow / 2, playerPosition.Y - TileRows / 2, true);
		UpdateSpecialItems();

        if (Game.Cursor.CursorType != CursorType.Disk)
            Game.SimulateMouseMoveWithoutButton(); // Update cursor (user might move by keys)
    }

	/// <summary>
	/// Shows the used special items. The compass shows the direction of the party (in the
	/// original it always points north on 2D maps) and the coordinates on world maps are global.
	/// </summary>
	private void UpdateSpecialItems()
	{
		if (map == null)
			return;

		var position = Game.State.PartyPosition;
		var coordinates = new Position(position.X + 1, position.Y + 1);

		if (worldMap != null)
		{
			var (mapIndex, x, y) = PartyLocation;
			coordinates = new(x + (mapIndex - 1) % WorldMapWidthInMaps * WorldMapWidth, y + (mapIndex - 1) / WorldMapWidthInMaps * WorldMapHeight);
		}

		specialItemDisplay?.Update(palette, Game.State.PartyDirection, coordinates);
	}

	internal bool ScriptMapShown => player!.Visible;

	internal bool ScriptMapTilesShown => underlay.Values.Any(tile => tile.Visible) || overlay.Values.Any(tile => tile.Visible);

	internal bool? ScriptOverlayShown(int mapIndex, int x, int y)
	{
		if (worldMap?.GetPosition(mapIndex, x, y) is not Position position)
			return null;

		var relativePosition = position - new Position(lastScrollX, lastScrollY);

		return overlay.TryGetValue(relativePosition.X + relativePosition.Y * TilesPerRow, out var sprite) && sprite.Visible;
	}

	internal IEnumerable<string> ScriptSpecialItemDisplay => specialItemDisplay?.ShownItems ?? [];

	private void AfterMove(bool ignoreEvents = false, bool moved = true)
	{
		if (moved)
			Game.XRayVisionStep();

		UpdateMap();

		if (moved)
		{
			// Hunting monsters which see the party follow it.
			if (characters.Count(character => character.PartyMoved(Game)) != 0)
				FillMap(lastScrollX, lastScrollY, true);

			Game.Time.Moved2D();
			// e.g. the party might stand on a transport now
			RequestButtonSetup();

			var (x, y) = Game.State.PartyPosition;
			var tileFlags = GetTileFlags(x, y);
			Game.AfterPartyMoved(tileFlags.HasFlag(TileFlags.Poison), tileFlags.HasFlag(TileFlags.AllowSwim));
		}

        // Check for events. There are none in the sky (Event_handler in the original).
        if (!ignoreEvents && Game.State.TravelType < TravelType.Eagle)
			TryExecuteMapEvent(EventTrigger.Move);
    }

	private bool TryExecuteMapEvent(EventTrigger trigger, int? x = null, int? y = null)
	{
		if (Game.ScreenHandler.ScreenIsOpening)
			return false;

		var position = Game.State.PartyPosition;
        var eventWithIndex = GetEventWithIndex(x ?? position.X, y ?? position.Y);

        if (eventWithIndex != null)
        {
			(int eventIndex, IEvent @event) = eventWithIndex.Value;
            var mapEvent = Event.CreateEvent(@event, eventIndex);

            if (mapEvent is IPlaceEvent ||
				mapEvent is IAltarEvent)
            {
				ResetPartyPosition();
            }

			// On world maps the event belongs to the map part at the position (important for event bits and tile changes).
			IMapEventProvider eventProvider = worldMap?.GetPartAt(x ?? position.X, y ?? position.Y) ?? map!;
			return Game.EventHandler.HandleEvent(trigger, mapEvent, eventProvider);
        }

		return false;
    }

	internal void ResetPartyPosition()
	{
        Game.State.ResetPartyPosition();

        if (worldMap != null)
            UpdateWorldMap();
    }

	private void UpdateMovement()
	{
		bool left = Game.IsKeyDown(Key.Left) || Game.IsKeyDown('A');
		bool right = Game.IsKeyDown(Key.Right) || Game.IsKeyDown('D');
		bool up = Game.IsKeyDown(Key.Up) || Game.IsKeyDown('W');
		bool down = Game.IsKeyDown(Key.Down) || Game.IsKeyDown('S');
		bool upLeft = Game.IsKeyDown('Q');
		bool upRight = Game.IsKeyDown('E');
		bool downLeft = Game.IsKeyDown('Y') || Game.IsKeyDown('Z');
		bool downRight = Game.IsKeyDown('C');

		if (mouseDown && Game.InputEnabled && !Game.Paused)
		{
			switch (Game.Cursor.CursorType)
			{
				case CursorType.ArrowUp2D:
					up = true;
					break;
				case CursorType.ArrowDown2D:
					down = true;
					break;
				case CursorType.ArrowLeft2D:
					left = true;
					break;
				case CursorType.ArrowRight2D:
					right = true;
					break;
				case CursorType.ArrowUpLeft2D:
					up = true;
					left = true;
					break;
				case CursorType.ArrowUpRight2D:
					up = true;
					right = true;
					break;
				case CursorType.ArrowDownLeft2D:
					down = true;
					left = true;
					break;
				case CursorType.ArrowDownRight2D:
					down = true;
					right = true;
					break;
				default:
					// e.g. an arrow button is held
					if (!heldMovementButton)
						return;
					break;
			}
		}

		if (Game.ButtonLayout == ButtonLayout.Movement)
		{
			if (!left)
				left = IsKeypadKeyDown(Key.Keypad4);
			if (!right)
				right = IsKeypadKeyDown(Key.Keypad6);
			if (!up)
				up = IsKeypadKeyDown(Key.Keypad8);
			if (!down)
				down = IsKeypadKeyDown(Key.Keypad2);
			if (!upLeft)
				upLeft = IsKeypadKeyDown(Key.Keypad7);
			if (!upRight)
				upRight = IsKeypadKeyDown(Key.Keypad9);
			if (!downLeft)
				downLeft = IsKeypadKeyDown(Key.Keypad1);
			if (!downRight)
				downRight = IsKeypadKeyDown(Key.Keypad3);
		}

		if (upLeft || downLeft)
			left = true;
		if (upRight || downRight)
			right = true;
		if (upLeft || upRight)
			up = true;
		if (downLeft || downRight)
			down = true;

		if (additionalMoveRequested && !left && !right && !up && !down)
		{
			if (moveX != 0 || moveY != 0)
			{
				long timeTillNextMove = Math.Max(0, GetTicksPerStep() - (currentTicks - lastMoveStartTicks));
				int x = moveX;
				int y = moveY;
				Game.DeleteDelayedActions(delayedMoveActionIndex);
				delayedMoveActionIndex = Game.AddDelayedAction(timeTillNextMove, () =>
				{
					lastMoveStartTicks = currentTicks;
					if (MovePlayer(x, y))
						AfterMove();
					moveTickCounter = 0;
				});
			}

			additionalMoveRequested = false;
		}
		else if (!additionalMoveRequested)
		{
			additionalMoveRequested = (currentTicks - lastMoveStartTicks) < GetTicksPerStep();
		}

		bool wasMovingBefore = moveX != 0 || moveY != 0;

		if (left && !right)
		{
			Game.State.PartyDirection = Direction.Left;
			moveX = -1;
		}
		else if (right && !left)
		{
			Game.State.PartyDirection = Direction.Right;
			moveX = 1;
		}
		else
		{
			moveX = 0;
		}

		if (up && !down)
		{
			Game.State.PartyDirection = Direction.Up;
			moveY = -1;
		}
		else if (down && !up)
		{
			Game.State.PartyDirection = Direction.Down;
			moveY = 1;
		}
		else
		{
			moveY = 0;
		}

		if (!wasMovingBefore && (moveX != 0 || moveY != 0))
		{
			long ticksSinceLastMove = currentTicks - lastMoveStartTicks;

			if (ticksSinceLastMove < GetTicksPerStep())
			{
				// The last step is not over, the next one follows when it is.
				Game.DeleteDelayedActions(delayedMoveActionIndex);
				moveTickCounter = ticksSinceLastMove;
			}
			else if (MovePlayer(moveX, moveY))
			{
				lastMoveStartTicks = currentTicks;
				moveTickCounter = Math.Min(0, GetTicksPerStep() - MinTicksTillFirstRepeat);

				AfterMove();
			}
		}
	}

	public override bool KeyDown(Key key, KeyModifiers keyModifiers)
	{
		if (base.KeyDown(key, keyModifiers))
			return true;

		// like the right click on the buttons (not while an action like eye or ear waits for a target)
		if (key == Key.Enter && keyModifiers == KeyModifiers.None)
		{
			if (!Game.Cursor.CursorType.ForcesMouseTrap())
				ToggleButtonLayout();

			return true;
		}

		if (Game.Cursor.CursorType < CursorType.Eye || Game.Cursor.CursorType > CursorType.Ear)
			UpdateMovement();

		return true;
	}

	protected override bool KeypadMovesParty(Key key) => Game.ButtonLayout == ButtonLayout.Movement && key != Key.Keypad5;

	// Zzz lets the time pass while it is held (with the mouse or key 5 of the numeric keypad)
	protected override bool RepeatsWhileHeld(int index) => Game.ButtonLayout == ButtonLayout.Movement && index == 4;

	bool heldMovementButton = false;

	// the party moves while an arrow button is held like while the key at the same place of the numeric keypad is held
	protected override void HeldButtonChanged()
	{
		heldMovementButton = Game.ButtonLayout == ButtonLayout.Movement && HeldButtonIndex is int index && index != 4;
		UpdateMovement();
	}

	readonly HoldRepeater zzzRepeater = new();

	/// <summary>
	/// The time also passes while the mouse button is held on the party (Zzz cursor).
	/// </summary>
	private void UpdateHeldZzz(long elapsedTicks)
	{
		if (!mouseDown || Game.Cursor.CursorType != CursorType.Zzz || Game.Paused || !Game.InputEnabled)
			zzzRepeater.Reset();
		else if (zzzRepeater.Update(elapsedTicks))
			Game.Time.Tick();
	}

	public override bool KeyUp(Key key, KeyModifiers keyModifiers)
	{
        if (base.KeyUp(key, keyModifiers))
            return true;

        UpdateMovement();

        return true;
    }

	void IMapScreen.ChangeTile(int mapIndex, int x, int y, int tileIndex)
	{
		if (worldMap != null)
			worldMap.ChangeTile(mapIndex, x, y, tileIndex);
		else if (map is MapInstance2D mapInstance && mapInstance.Index == mapIndex)
			mapInstance.ChangeTile(x, y, tileIndex);
		else
			return;

		// A screen like the riddlemouth can cover the map. The map is updated when the screen is closed.
		if (Game.ScreenHandler.ActiveScreen == this || Game.ScreenHandler.ActiveScreen?.Transparent == true)
			UpdateMap();
	}

	/// <summary>
	/// Camping is only possible on some maps and not in the water while walking.
	/// </summary>
	private bool CanCamp()
	{
		if (map == null || !map.Flags.HasFlag(MapFlags.CanCamp))
			return false;

		if (Game.State.TravelType != TravelType.Walk)
			return true;

		var (x, y) = Game.State.PartyPosition;

		return !GetTileFlags(x, y).HasFlag(TileFlags.AllowSwim);
	}

	bool IScriptMapScreen.ScriptMove(int x, int y)
	{
		// Same direction logic as for key movement
		if (x < 0)
			Game.State.PartyDirection = Direction.Left;
		else if (x > 0)
			Game.State.PartyDirection = Direction.Right;
		if (y < 0)
			Game.State.PartyDirection = Direction.Up;
		else if (y > 0)
			Game.State.PartyDirection = Direction.Down;

		if (!MovePlayer(x, y))
		{
			UpdateMap();
			return false;
		}

		lastMoveStartTicks = currentTicks;
		AfterMove();

		return true;
	}

	void IMapScreen.Turn(Direction direction)
	{
		Game.State.PartyDirection = direction;
		UpdateMap();
	}

	bool IMapScreen.TriggerEvent(EventTrigger trigger, int x, int y)
	{
		if (trigger == EventTrigger.Mouth && Talk(x, y))
			return true;

		return TryExecuteMapEvent(trigger, x, y);
	}

	/// <summary>
	/// Talks to the person at a position (Talk in EYE.ASM of the original). A person in the bed which
	/// then shows the sleeping tile only snores. Nobody at the party position means talking to yourself.
	/// Returns false if nobody is there.
	/// </summary>
	bool Talk(int x, int y)
	{
		var character = PresentCharacters.FirstOrDefault(character => character.Position.X == x && character.Position.Y == y);

		if (character != null && character.Type == MapCharacterType.Person)
		{
			var tile = map!.Tiles[x + y * map.Width];
			bool sleeping = IsChairOrBed(tile) && tile.Overlay + 1 == SleepingTile;
			Game.TalkTo(new(character.CharacterIndex, character.Map, character.Index), sleeping);
			return true;
		}

		if (character != null && character.Type == MapCharacterType.Popup)
		{
			var tile = map!.Tiles[x + y * map.Width];

			if (IsChairOrBed(tile) && tile.Overlay + 1 == SleepingTile)
				Game.ShowTextMessage(Message.PersonIsSleeping);
			else
				Game.ShowPopupText(character.Map, character.CharacterIndex);

			return true;
		}

		if (character == null && Game.State.PartyPosition == new Position(x, y))
		{
			Game.TalkToYourself();
			return true;
		}

		return false;
	}

	private Position MousePositionToMapTilePosition(Position mousePosition)
	{
		if (map == null)
			return new();

		int x = lastScrollX + MathUtil.Limit(0, (mousePosition.X - OffsetX) / TileWidth, map.Width - 1);
		int y = lastScrollY + MathUtil.Limit(0, (mousePosition.Y - OffsetY) / TileHeight, map.Height - 1);

		return new(x, y);
    }

	public override bool MouseDown(Position position, MouseButtons buttons, KeyModifiers keyModifiers)
	{
		if (buttons == MouseButtons.Right)
		{
			if (Game.Cursor.CursorType.ForcesMouseTrap())
			{
                Game.Cursor.CursorType = CursorType.Sword;
                Game.UntrapMouse();
				return true;
            }
            else if (ButtonGrid.Area.Contains(position))
			{
				ToggleButtonLayout();
                return true;
            }
			else
			{
				int? characterSlotIndex = Game.TestPartyPortraitHit(position);

				if (characterSlotIndex != null)
				{
					Game.OpenInventory(characterSlotIndex.Value);
					return true;
				}
            }
		}
		else
		{
			mouseDown = true;
			var mapArea = new Rect(OffsetX, OffsetY, TilesPerRow * TileWidth, TileRows * TileHeight);

			if (mapArea.Contains(position))
			{
				if (Game.Cursor.CursorType == CursorType.Zzz)
				{
					Game.Time.Tick();
					return true;
				}
				else if (Game.Cursor.CursorType >= CursorType.Eye && Game.Cursor.CursorType <= CursorType.Ear)
				{
					var eventTrigger = Game.Cursor.CursorType.ToEventTrigger();
					var (x, y) = MousePositionToMapTilePosition(position);

					Game.Cursor.CursorType = CursorType.Sword;
                    Game.UntrapMouse();

					if (eventTrigger == EventTrigger.Mouth && Talk(x, y))
						return true;

                    TryExecuteMapEvent(eventTrigger, x, y);

					return true;
				}
				else if (Game.Cursor.CursorType >= CursorType.ArrowUp2D && Game.Cursor.CursorType <= CursorType.ArrowDownLeft2D)
				{
					UpdateMovement();
					return true;
				}
			}
        }

        return base.MouseDown(position, buttons, keyModifiers);
    }

	public override bool MouseUp(Position position, MouseButtons buttons, KeyModifiers keyModifiers)
	{
		mouseDown = false;
		UpdateMovement();

		return base.MouseUp(position, buttons, keyModifiers);
	}

	public override void MouseMove(Position position, MouseButtons buttons)
	{
		base.MouseMove(position, buttons);

		if (Game.Cursor.CursorType != CursorType.Eye &&
			Game.Cursor.CursorType != CursorType.Ear &&
			Game.Cursor.CursorType != CursorType.Mouth)
		{
			var mapArea = new Rect(OffsetX, OffsetY, TilesPerRow * TileWidth, TileRows * TileHeight);

			if (mapArea.Contains(position))
			{
				bool left = position.X < player!.Position.X;
				bool right = position.X >= player.Position.X + 16;
				bool up = position.Y < player!.Position.Y;
				bool down = position.Y >= player.Position.Y + 16;

				var lastCursor = Game.Cursor.CursorType;

				if (up)
				{
					if (left)
						Game.Cursor.CursorType = CursorType.ArrowUpLeft2D;
					else if (right)
						Game.Cursor.CursorType = CursorType.ArrowUpRight2D;
					else
						Game.Cursor.CursorType = CursorType.ArrowUp2D;
				}
				else if (down)
				{
					if (left)
						Game.Cursor.CursorType = CursorType.ArrowDownLeft2D;
					else if (right)
						Game.Cursor.CursorType = CursorType.ArrowDownRight2D;
					else
						Game.Cursor.CursorType = CursorType.ArrowDown2D;
				}
				else
				{
					if (left)
						Game.Cursor.CursorType = CursorType.ArrowLeft2D;
					else if (right)
						Game.Cursor.CursorType = CursorType.ArrowRight2D;
					else
						Game.Cursor.CursorType = CursorType.Zzz;
				}

				if (buttons == MouseButtons.Left && lastCursor != Game.Cursor.CursorType)
					UpdateMovement();
			}
			else if (Game.Cursor.CursorType.IsArrow())
			{
				Game.Cursor.CursorType = CursorType.Sword;
				UpdateMovement();
			}
		}
	}

	private bool IsChairOrBed(Tile2D tile) =>
		!IsWilderness && tile.Overlay != 0 && GetTileInfo(tile.Overlay).Flags.HasFlag(TileFlags.ChairOrBed);

	private void FillMap(int scrollOffsetX, int scrollOffsetY, bool force = false)
	{
		if (scrollOffsetX < MinScrollX)
			scrollOffsetX = MinScrollX;
		else if (scrollOffsetX + TilesPerRow > map!.Width - MinScrollX)
			scrollOffsetX = map!.Width - TilesPerRow - MinScrollX;
		if (scrollOffsetY < MinScrollY)
			scrollOffsetY = MinScrollY;
		else if (scrollOffsetY + TileRows > map!.Height - MinScrollY)
			scrollOffsetY = map.Height - TileRows - MinScrollY;

		if (!force && scrollOffsetX == lastScrollX && scrollOffsetY == lastScrollY)
			return; // nothing to do

		lastScrollX = scrollOffsetX;
		lastScrollY = scrollOffsetY;
        Rect displayedMapPortion = new(Math.Max(0, scrollOffsetX), Math.Max(0, scrollOffsetY), TilesPerRow, TileRows);
		var shadowedTiles = GetShadowedTiles(displayedMapPortion);

        // Regarding render order. There are only 2 supported scenarios:
        // - Underlay <- Player <- Overlay (default)
        // - Underlay <- Overlay <- Player

		var playerPosition = Game.State.PartyPosition;
		int playerTileIndex = playerPosition.X + playerPosition.Y * map!.Width;
		var playerTile = map.Tiles[playerTileIndex];
		// In cities a chair or bed shows the next tile if someone is on it (the sitting or sleeping party or
		// person) and they are not drawn themselves (C2_DisUpd and TwoD_char_handler in the original).
		bool partyOnChairOrBed = IsChairOrBed(playerTile);
		var occupiedChairsAndBeds = characters
			.Where(character => character.IsPresent(Game.State) && Game.State.IsMapCharacterActive(map.Index, 1 + character.Index))
			.Select(character => character.Position.X + character.Position.Y * map.Width)
			.Where(index => IsChairOrBed(map.Tiles[index]))
			.ToHashSet();

		if (partyOnChairOrBed)
			occupiedChairsAndBeds.Add(playerTileIndex);

        for (int y = 0; y < TileRows; y++)
		{
			for (int x = 0; x < TilesPerRow; x++)
			{
				int gridIndex = x + y * TilesPerRow;
				int index = (x + scrollOffsetX) + (y + scrollOffsetY) * map!.Width;
				var tile = map.Tiles[index];

				// Tiles in the shadow are black and their overlays are not shown.
				if (shadowedTiles.Contains(new Position(x + scrollOffsetX, y + scrollOffsetY)))
				{
					CreateTileSprite(underlay, gridIndex, OffsetX + x * TileWidth, OffsetY + y * TileHeight, ShadowTileIndex);

					if (overlay.TryGetValue(gridIndex, out var shadowedOverlaySprite))
						HideTileSprite(shadowedOverlaySprite);

					continue;
				}

				if (tile.Underlay != 0)
				{
					CreateTileSprite(underlay, gridIndex, OffsetX + x * TileWidth, OffsetY + y * TileHeight, tile.Underlay, 0, index);
				}
				else if (underlay.TryGetValue(gridIndex, out var underlaySprite))
				{
					HideTileSprite(underlaySprite);
				}

				if (tile.Overlay != 0)
				{
					int overlayTile = occupiedChairsAndBeds.Contains(index) ? tile.Overlay + 1 : tile.Overlay;
					CreateTileSprite(overlay, gridIndex, OffsetX + x * TileWidth, OffsetY + y * TileHeight, overlayTile, 2 * RenderOrderOffset, index);
				}
				else if (overlay.TryGetValue(gridIndex, out var overlaySprite))
				{
					HideTileSprite(overlaySprite);
				}
			}
		}

		int GetBaseLineOffset(Tile2D tile, out bool visible)
		{
			int baseLineOffset = 3 * RenderOrderOffset; // By default draw over overlay
			visible = true;

            if (tile.Underlay != 0)
            {
                var flags = GetTileInfo(tile.Underlay).Flags;

                if (flags.HasFlag(TileFlags.PartyInvisible))
                    visible = false;
            }

            if (tile.Overlay != 0)
            {
                var flags = GetTileInfo(tile.Overlay).Flags;

                if (flags.HasFlag(TileFlags.PartyInvisible))
                    visible = false;

                if (flags.HasFlag(TileFlags.Foreground))
                    baseLineOffset = RenderOrderOffset; // draw below overlay
            }

			return baseLineOffset;
        }

		int playerBaseLineOffset = GetBaseLineOffset(playerTile, out bool playerVisible);

		if (partyOnChairOrBed)
			playerVisible = false;

		// The party flies over everything (Display_sky_icons in the original).
		if (Game.State.TravelType >= TravelType.Eagle)
		{
			playerBaseLineOffset = 3 * RenderOrderOffset;
			playerVisible = true;
		}
        var renderLayer = Game.GetRenderLayer(Layer.Map2D);
        var tileset = tilesets![map!.TilesetIndex - 1];

        for (int i = 0; i < characters.Count; i++)
		{
			var character = characters[i];
			var mapCharacter = mapCharacters[i];
            var tile = map.Tiles[character.Position.X + character.Position.Y * map.Width];
			int baseLineOffset = GetBaseLineOffset(tile, out bool visible);

			// Note: This would not work for world maps but there are no characters on world maps.
			if (visible && (!Game.State.IsMapCharacterActive(map.Index, 1 + i) || !character.IsPresent(Game.State) || shadowedTiles.Contains(character.Position) || IsChairOrBed(tile)))
				visible = false;

            mapCharacter.Visible = visible && displayedMapPortion.Contains(character.Position);

			if (mapCharacter.Visible)
			{
				var relativePosition = character.Position - displayedMapPortion.Position;
                mapCharacter.Position = new(OffsetX + relativePosition.X * TileWidth, OffsetY + relativePosition.Y * TileHeight);
				mapCharacter.BaseLineOffset = baseLineOffset;

                var tileInfo = tileset!.Tiles[character.Icon - 1];

                mapCharacter.TextureOffset = renderLayer.Config.Texture!.GetOffset(tileGraphicOffset + tileInfo.ImageIndex +
                    GetAnimationFrame(tileInfo, character.Position.X + character.Position.Y * map.Width));
            }
		}

		// Transports are only placed on world maps (Enter_transport_icons in the original).
		int transportCount = 0;

		if (worldMap != null)
		{
			foreach (var transport in Game.State.PlacedTransports)
			{
				var position = worldMap.GetPosition(transport.MapIndex, transport.X, transport.Y);

				if (position == null || !displayedMapPortion.Contains(position.Value))
					continue;

				if (transportCount == transportSprites.Count)
					transportSprites.Add(renderLayer.SpriteFactory!.Create());

				var sprite = transportSprites[transportCount++];
				var relativePosition = position.Value - displayedMapPortion.Position;
				var tileInfo = tileset!.Tiles[TransportTileIndex + (int)transport.Type - 1];

				// The transport replaces the overlay of its tile (Enter_transport_icons in the original).
				if (overlay.TryGetValue(relativePosition.X + relativePosition.Y * TilesPerRow, out var coveredOverlay))
					coveredOverlay.Visible = false;

				sprite.TextureOffset = renderLayer.Config.Texture!.GetOffset(tileGraphicOffset + tileInfo.ImageIndex);
				sprite.Size = new(TileWidth, TileHeight);
				sprite.PaletteIndex = Game.PaletteIndexProvider.GetTilesetPaletteIndex(map.TilesetIndex);
				sprite.Position = new(OffsetX + relativePosition.X * TileWidth, OffsetY + relativePosition.Y * TileHeight);
				sprite.BaseLineOffset = 2 * RenderOrderOffset;
				sprite.Visible = true;
			}
		}

		for (int i = transportCount; i < transportSprites.Count; i++)
			transportSprites[i].Visible = false;

		if (playerVisible)
		{
			var tileInfo = tileset!.Tiles[tileset.PlayerSpriteIndex - 1];
			player!.BaseLineOffset = playerBaseLineOffset;
			player.TextureOffset = renderLayer.Config.Texture!.GetOffset(tileGraphicOffset + tileInfo.ImageIndex + (int)Game.State.TravelType * 4 + (int)Game.State.PartyDirection);
			player.Position = new(OffsetX + (playerPosition.X - scrollOffsetX) * TileWidth, OffsetY + (playerPosition.Y - scrollOffsetY) * TileHeight);
		}

		player!.Visible = playerVisible;
	}

	private void InitPlayer()
	{
		var renderLayer = Game.GetRenderLayer(Layer.Map2D);
		var tileset = tilesets![map!.TilesetIndex - 1];
		var tileInfo = tileset!.Tiles[tileset.PlayerSpriteIndex - 1];
		var playerPosition = Game.State.PartyPosition;
		player = renderLayer.SpriteFactory!.Create();

		player.TextureOffset = renderLayer.Config.Texture!.GetOffset(tileGraphicOffset + tileInfo.ImageIndex);
		player.Position = new(OffsetX + playerPosition.X * TileWidth, OffsetY + playerPosition.Y * TileHeight);
		player.PaletteIndex = Game.PaletteIndexProvider.GetTilesetPaletteIndex(map.TilesetIndex);
		player.Size = new(TileWidth, TileHeight);
		player.Visible = true;

		moveX = 0;
		moveY = 0;
	}

	private void HideOuchBubble()
	{
		Game.DeleteDelayedActions(ouchBubbleDeleteActionIndex);

		if (ouchBubble != null)
		{
			ouchBubble.Visible = false;
			ouchBubble = null;
		}
	}

	private void ShowOuchBubble()
	{
		// A bubble which is still shown would never be hidden otherwise.
		HideOuchBubble();

        var renderLayer = Game.GetRenderLayer(Layer.UI);
        var playerPosition = Game.State.PartyPosition;
        ouchBubble = renderLayer.SpriteFactory!.Create();

        ouchBubble.TextureOffset = renderLayer.Config.Texture!.GetOffset(Game.GraphicIndexProvider.GetUIGraphicIndex(UIGraphic.SmallOuch));
        ouchBubble.Position = new(OffsetX + (playerPosition.X - lastScrollX) * TileWidth + 14, OffsetY + (playerPosition.Y - lastScrollY) * TileHeight - 10);
        ouchBubble.PaletteIndex = Game.PaletteIndexProvider.GetTilesetPaletteIndex(map!.TilesetIndex);
        ouchBubble.Size = UIGraphic.SmallOuch.GetSize();
        ouchBubble.Visible = true;

        ouchBubbleDeleteActionIndex = Game.AddDelayedAction(OuchDisplayTime, HideOuchBubble);
    }

	private void ClearMap()
	{
		underlay.Values.ToList().ForEach(tile => tile.Visible = false);
		underlay.Clear();
		overlay.Values.ToList().ForEach(tile => tile.Visible = false);
		overlay.Clear();
		animatedTiles.Clear();
	}

	/// <summary>
	/// A hidden tile is no longer animated. Otherwise its tile of the last map would be animated with the
	/// graphic offset of the new map's tileset (a graphic which does not exist, e.g. after a teleport).
	/// </summary>
	private void HideTileSprite(IAnimatedSprite sprite)
	{
		sprite.Visible = false;
		animatedTiles.Remove(sprite);
	}

	private IAnimatedSprite CreateTileSprite(Dictionary<int, IAnimatedSprite> mapLayer, int gridIndex, int x, int y, int index, int baseLineOffset = 0, int mapIndex = 0)
	{
		var renderLayer = Game.GetRenderLayer(Layer.Map2D);

		if (!mapLayer.TryGetValue(gridIndex, out var tileSprite))
		{
			tileSprite = renderLayer.SpriteFactory!.CreateAnimated();
			tileSprite.Position = new(x, y);
			tileSprite.Size = new(TileWidth, TileHeight);
			tileSprite.Opaque = mapLayer == underlay;
			mapLayer.Add(gridIndex, tileSprite);
		}

		var tileInfo = GetTileInfo(index);

		// Note: The frames are separate graphics which are not always in the same row of the texture atlas.
		tileSprite.FrameCount = 1;
		tileSprite.TextureOffset = renderLayer.Config.Texture!.GetOffset(tileGraphicOffset + tileInfo.ImageIndex + GetAnimationFrame(tileInfo, mapIndex));

		if (tileInfo.FrameCount > 1)
			animatedTiles[tileSprite] = (tileInfo, mapIndex);
		else
			animatedTiles.Remove(tileSprite);
		tileSprite.PaletteIndex = Game.PaletteIndexProvider.GetTilesetPaletteIndex(map!.TilesetIndex);
		tileSprite.BaseLineOffset = baseLineOffset;
		tileSprite.Visible = true;

		return tileSprite;
	}

	/// <summary>
	/// The positions around the party which are checked for shadows (Spiral_table in the original).
	/// They are in rings from the inside to the outside up to 8 tiles horizontally and 6 tiles vertically.
	/// </summary>
	static readonly Position[] ShadowSpiral = CreateShadowSpiral();

	static Position[] CreateShadowSpiral()
	{
		var positions = new List<Position>();

		for (int ring = 1; ring <= IShadowTable.MaxDistanceX; ring++)
		{
			for (int x = -ring + 1; x <= ring; x++)
				positions.Add(new(x, -ring));

			for (int y = -ring + 1; y <= ring; y++)
				positions.Add(new(ring, y));

			for (int x = ring - 1; x >= -ring; x--)
				positions.Add(new(x, ring));

			for (int y = ring - 1; y >= -ring; y--)
				positions.Add(new(-ring, y));
		}

		return [.. positions.Where(position => Math.Abs(position.Y) <= IShadowTable.MaxDistanceY)];
	}

	/// <summary>
	/// Tiles which block the sight hide the tiles behind them (Shadow_handler and Do_shadow in the original).
	/// Tiles which are already in the shadow don't cast shadows. There are no shadows in the sky.
	/// </summary>
	private HashSet<Position> GetShadowedTiles(Rect displayedMapPortion)
	{
		var shadowedTiles = new HashSet<Position>();

		if (Game.State.TravelType >= TravelType.Eagle || Game.XRayVisionStepsLeft > 0)
			return shadowedTiles;

		var shadowTable = Game.AssetProvider.ShadowTable;
		var partyPosition = Game.State.PartyPosition;

		foreach (var offset in ShadowSpiral)
		{
			var position = partyPosition + offset;

			if (!displayedMapPortion.Contains(position) || shadowedTiles.Contains(position))
				continue;

			if (!GetTileFlags(position.X, position.Y).HasFlag(TileFlags.BlockSight))
				continue;

			// The shadows are stored for the lower right quadrant and are mirrored for the others.
			int signX = offset.X < 0 ? -1 : 1;
			int signY = offset.Y < 0 ? -1 : 1;

			foreach (var shadow in shadowTable.GetShadow(Math.Abs(offset.X), Math.Abs(offset.Y)))
				shadowedTiles.Add(partyPosition + new Position(shadow.X * signX, shadow.Y * signY));
		}

		return shadowedTiles;
	}

	internal bool ScriptPartyVisible => player?.Visible == true;

	internal bool ScriptIsShadowed(int x, int y) => GetShadowedTiles(new Rect(0, 0, map!.Width, map.Height)).Contains(new Position(x, y));

	/// <summary>
	/// The current frame of all animations with the same frame count (Circle_anim and Wave_anim in the original).
	/// </summary>
	sealed class TileAnimation
	{
		public int Frame;
		public bool Backwards;
		// Random animations are only shown at some tiles (Recalc_random in the original).
		public int RandomMask;
		public int RandomOffset;
	}

	const int MaxAnimationFrames = 8;
	// Note: The original updates the animations every 4th (city) or 2nd (wilderness) display update.
	const long TicksPerDisplayUpdate = 4;
	readonly TileAnimation[] circleAnimations = [.. Enumerable.Range(0, MaxAnimationFrames + 1).Select(_ => new TileAnimation())];
	readonly TileAnimation[] waveAnimations = [.. Enumerable.Range(0, MaxAnimationFrames + 1).Select(_ => new TileAnimation())];
	long animationTicks = 0;
	readonly Dictionary<IAnimatedSprite, (ITile TileInfo, int MapIndex)> animatedTiles = [];

	private void RecalculateRandomAnimation(TileAnimation animation)
	{
		const int RandomBias = 6;
		animation.RandomMask = 0;

		for (int i = 0; i < RandomBias; i++)
			animation.RandomMask |= 1 << Game.Random(0, 15);

		animation.RandomOffset = Game.Random(0, 127);
	}

	/// <summary>
	/// Updates the tile animations (Update_animation in the original).
	/// </summary>
	private void UpdateAnimations(long elapsedTicks)
	{
		long ticksPerPhase = TicksPerDisplayUpdate * (IsWilderness ? 2 : 4);
		animationTicks += elapsedTicks;

		if (animationTicks < ticksPerPhase)
			return;

		animationTicks %= ticksPerPhase;

		for (int frameCount = 2; frameCount <= MaxAnimationFrames; frameCount++)
		{
			var circle = circleAnimations[frameCount];

			if (++circle.Frame == frameCount)
			{
				circle.Frame = 0;
				RecalculateRandomAnimation(circle);
			}

			// The wave animation goes back and forth.
			var wave = waveAnimations[frameCount];

			if (!wave.Backwards)
			{
				if (++wave.Frame == frameCount)
				{
					wave.Frame -= 2;
					wave.Backwards = true;
				}
			}
			else if (--wave.Frame == 0)
			{
				wave.Backwards = false;
				RecalculateRandomAnimation(wave);
			}
		}

		var textureAtlas = Game.GetRenderLayer(Layer.Map2D).Config.Texture!;

		foreach (var (sprite, (tileInfo, mapIndex)) in animatedTiles)
			sprite.TextureOffset = textureAtlas.GetOffset(tileGraphicOffset + tileInfo.ImageIndex + GetAnimationFrame(tileInfo, mapIndex));

		// The persons and monsters are animated as well.
		var tileset = tilesets![map!.TilesetIndex - 1];

		for (int i = 0; i < characters.Count; i++)
		{
			if (!mapCharacters[i].Visible)
				continue;

			var character = characters[i];
			var characterTileInfo = tileset.Tiles[character.Icon - 1];
			mapCharacters[i].TextureOffset = textureAtlas.GetOffset(tileGraphicOffset + characterTileInfo.ImageIndex +
				GetAnimationFrame(characterTileInfo, character.Position.X + character.Position.Y * map.Width));
		}
	}

	/// <summary>
	/// Gets the current animation frame of a tile at a map tile index (Display_underlay_icon in the original).
	/// </summary>
	private int GetAnimationFrame(ITile tileInfo, int mapIndex)
	{
		int frameCount = Math.Min(MaxAnimationFrames, tileInfo.FrameCount);

		if (frameCount <= 1)
			return 0;

		var animation = tileInfo.Flags.HasFlag(TileFlags.WaveAnimation) ? waveAnimations[frameCount] : circleAnimations[frameCount];

		if (tileInfo.Flags.HasFlag(TileFlags.RandomAnimation) && (animation.RandomMask & (1 << ((mapIndex + animation.RandomOffset) & 0xf))) == 0)
			return 0;

		return animation.Frame;
	}

	private ITile GetTileInfo(int index)
	{
		var tileset = tilesets![map!.TilesetIndex - 1];
		return tileset!.Tiles[index - 1];
	}

	internal bool IsWilderness => map?.Flags.HasFlag(MapFlags.Wilderness) == true;

	/// <summary>
	/// The world map part and the 1-based position of the party in that part.
	/// </summary>
	private (int MapIndex, int X, int Y) PartyLocation
	{
		get
		{
			var position = Game.State.GetPartyPositionOnMapWithPlayer();
			return (Game.State.GetIndexOfMapWithPlayer(), position.X + 1, position.Y + 1);
		}
	}

	/// <summary>
	/// The party can get on a transport at its position. A transport can be left
	/// where the party could walk and no other transport is (Map_CIL_evaluate in the original).
	/// </summary>
	private bool CanChangeTravelType()
	{
		if (worldMap == null)
			return false;

		var (mapIndex, x, y) = PartyLocation;
		bool transportHere = Game.State.FindTransport(mapIndex, x, y) != -1;

		if (Game.State.TravelType == TravelType.Walk)
			return transportHere;

		return !transportHere && CanLeaveTransport();
	}

	/// <summary>
	/// The party can get off a transport if it could walk at its position.
	/// </summary>
	private bool CanLeaveTransport()
	{
		var position = Game.State.PartyPosition;
		var flags = GetTileFlags(position.X, position.Y);

		return !flags.HasFlag(TileFlags.BlockAllMovement) && flags.HasFlag(TileFlags.AllowWalk);
	}

	/// <summary>
	/// Gets on or off a transport (Change_travelmode in the original).
	/// The magic disc and the super chicken are not placed on the map.
	/// </summary>
	private void ChangeTravelType()
	{
		if (!CanChangeTravelType())
			return;

		var (mapIndex, x, y) = PartyLocation;
		var travelType = Game.State.TravelType;

		if (travelType == TravelType.Walk)
		{
			int index = Game.State.FindTransport(mapIndex, x, y);
			Game.State.TravelType = (TravelType)Game.State.GetTransportType(index);
			Game.State.RemoveTransport(index);
		}
		else
		{
			if (travelType is TravelType.Horse or TravelType.Raft or TravelType.Ship)
				Game.State.TryAddTransport((TransportType)travelType, x, y, mapIndex);

			Game.State.TravelType = TravelType.Walk;
		}

		Game.Time.TravelTypeChanged();
		UpdateMap();
		RequestButtonSetup();
	}

	/// <summary>
	/// The party can only call the giant eagle on foot on world maps.
	/// </summary>
	internal bool CanCallEagle() => worldMap != null && Game.State.TravelType == TravelType.Walk;

	/// <summary>
	/// The party gets on the giant eagle (Call_eagle in the original which is empty).
	/// Note: The eagle is not placed on the map when the party gets off as there is no transport icon for it.
	/// </summary>
	internal void CallEagle()
	{
		Game.State.TravelType = TravelType.Eagle;
		Game.Time.TravelTypeChanged();

		// The inventory can cover the map. The map is updated when it is closed.
		if (Game.ScreenHandler.ActiveScreen == this)
			UpdateMap();

		RequestButtonSetup();
	}

	// the teleport spell only moves the party up to 20 tiles onto these underlay tiles (MTeleport in the shipped program)
	const int TeleportDistance = 20;
	static readonly byte[] TeleportTargetUnderlays = [0x02, 0x03, 0x12, 0x13, 0x14, 0x15, 0x23];

	/// <summary>
	/// Finds the farthest tile in the party direction (up to 20 tiles) inside the world map part of the party
	/// whose underlay is one of the teleport targets. Returns null if this is no world map and the party
	/// position if there is no such tile (MTeleport in the shipped program, not in the released source code).
	/// </summary>
	internal Position? FindTeleportTarget()
	{
		if (worldMap == null)
			return null;

		var position = Game.State.PartyPosition;
		var (offsetX, offsetY) = Game.State.PartyDirection switch
		{
			Direction.Up => (0, -1),
			Direction.Right => (1, 0),
			Direction.Down => (0, 1),
			_ => (-1, 0)
		};
		// the original only knows the map part of the party (Map_pointer)
		int partX = position.X < WorldMapWidth ? 0 : WorldMapWidth;
		int partY = position.Y < WorldMapHeight ? 0 : WorldMapHeight;

		for (int distance = TeleportDistance; distance > 0; distance--)
		{
			int x = position.X + offsetX * distance;
			int y = position.Y + offsetY * distance;

			if (x < partX || y < partY || x >= partX + WorldMapWidth || y >= partY + WorldMapHeight)
				continue;

			if (TeleportTargetUnderlays.Contains(map!.Tiles[x + y * map.Width].Underlay))
				return new(x, y);
		}

		return position;
	}

	internal void TeleportParty(Position target)
	{
		if (target == Game.State.PartyPosition)
			return;

		Game.State.SetPartyPosition(target.X, target.Y);

		// The inventory can cover the map. The map is updated when it is closed, otherwise its tiles would be shown.
		if (Game.ScreenHandler.ActiveScreen == this)
			AfterMove();
		else
			teleportedWhileCovered = true;
	}

	internal byte Palette => palette;

	/// <summary>
	/// Gets the minimap color of a 1-based tile index.
	/// </summary>
	internal int GetMinimapColorIndex(int tileIndex) => GetTileInfo(tileIndex).MinimapColorIndex;

	private int GetTicksPerStep() => map!.Flags.HasFlag(MapFlags.Wilderness) ? TicksPerStep[Game.State.TravelType] : CityTicksPerStep;

	public static int GetWorldMapIndex(int index, int offsetX, int offsetY)
	{
		// Note: The world map indices are 1-based (1 to 64).
		int currentX = (index - 1) % WorldMapWidthInMaps;
		int currentY = (index - 1) / WorldMapWidthInMaps;

		currentX = (currentX + offsetX + WorldMapWidthInMaps) % WorldMapWidthInMaps;
		currentY = (currentY + offsetY + WorldMapHeightInMaps) % WorldMapHeightInMaps;

		return 1 + currentX + currentY * WorldMapWidthInMaps;
	}

	IEvent? IMapScreen.GetActiveEvent(int x, int y) => x < 0 || y < 0 || x >= map!.Width || y >= map.Height ? null : GetEvent(x, y);

	private IEvent? GetEvent(int x, int y, bool onlyActive = true)
	{
		if (map is WorldMap worldMap)
			return worldMap.GetEvent(Game, x, y, onlyActive);
		
		var eventIndex = map!.Tiles[x + y * map.Width].Event;

		if (eventIndex == 0)
			return null;

        if (onlyActive && !Game.IsEventActive(map, map.Events[eventIndex - 1]))
            return null;

        return map.Events[eventIndex - 1];
	}

    private (int Index, IEvent Event)? GetEventWithIndex(int x, int y, bool onlyActive = true)
    {
        if (map is WorldMap worldMap)
            return worldMap.GetEventWithIndex(Game, x, y, onlyActive);

        var eventIndex = map!.Tiles[x + y * map.Width].Event;

        if (eventIndex == 0)
            return null;

        if (onlyActive && !Game.IsEventActive(map, map.Events[eventIndex - 1]))
            return null;

        return (eventIndex, map.Events[eventIndex - 1]);
    }

    private void UpdateWorldMap(int? mapIndex = null)
	{
		// The first 64 maps (index 1 to 64) are the world maps.

		int newTopLeftMapIndex = mapIndex ?? worldMap?.UpperLeftMapIndex ??
			throw new AmberException(ExceptionScope.Application, "No world map active and no map index given.");
		
		int[] mapIndices;
		var playerPosition = Game.State.PartyPosition;
		bool changed = mapIndex != null;

		if (playerPosition.X < WorldMapPreloadOffset)
		{
			newTopLeftMapIndex = GetWorldMapIndex(newTopLeftMapIndex, -1, 0);
			playerPosition = new(playerPosition.X + WorldMapWidth, playerPosition.Y);
			changed = true;
		}
		else if (playerPosition.X >= 2 * WorldMapWidth - WorldMapPreloadOffset)
		{
			newTopLeftMapIndex = GetWorldMapIndex(newTopLeftMapIndex, 1, 0);
			playerPosition = new(playerPosition.X - WorldMapWidth, playerPosition.Y);
			changed = true;
		}

		if (playerPosition.Y < WorldMapPreloadOffset)
		{
			newTopLeftMapIndex = GetWorldMapIndex(newTopLeftMapIndex, 0, -1);
			playerPosition = new(playerPosition.X, playerPosition.Y + WorldMapHeight);
			changed = true;
		}
		else if (playerPosition.Y >= 2 * WorldMapHeight - WorldMapPreloadOffset)
		{
			newTopLeftMapIndex = GetWorldMapIndex(newTopLeftMapIndex, 0, 1);
			playerPosition = new(playerPosition.X, playerPosition.Y - WorldMapHeight);
			changed = true;
		}

		if (changed)
		{
			mapIndices =
			[
				newTopLeftMapIndex,
				GetWorldMapIndex(newTopLeftMapIndex, 1, 0),
				GetWorldMapIndex(newTopLeftMapIndex, 0, 1),
				GetWorldMapIndex(newTopLeftMapIndex, 1, 1),
			];

			Game.State.SetPartyPosition(playerPosition.X, playerPosition.Y);
			bool firstTime = worldMap == null;
			worldMap ??= new WorldMap();
			worldMap.SetMaps(mapIndices.Select(GetMap).ToArray(), mapIndices);
			map = worldMap;

			Game.State.MapIndex = newTopLeftMapIndex;

			IMap2D GetMap(int index)
			{
				if (index == mapIndex && firstTime)
					return this.map!;

				var map = worldMap?.GetMapByIndex(index);

				return map ?? Game.CreateMapInstance((Game.AssetProvider.MapLoader.LoadMap(index) as IMap2D)!);
			}
		}
	}

	private void LoadMap(int index)
	{
		lastScrollX = -1;
		lastScrollY = -1;
		Game.ResetLockpickReductions();
		map = Game.CreateMapInstance((Game.AssetProvider.MapLoader.LoadMap(index) as IMap2D)!); // TODO: catch exceptions
		bool isWorldMap = map!.Flags.HasFlag(MapFlags.Wilderness);

		if (isWorldMap)
		{
			UpdateWorldMap(index);
        }
		else
		{
            Game.State.MapIndex = index;
			worldMap = null;
        }

		PlayMapSong();

		tileGraphicOffset = map.TilesetIndex == 1 ? 0 : tilesets![0].Graphics.Count + 1;
		// the tiles of the last map must not be animated with the tileset of the new map
		animatedTiles.Clear();
		palette = Game.PaletteIndexProvider.GetTilesetPaletteIndex(map.TilesetIndex);

		characters.Clear();
		mapCharacters.ForEach(c => c.Visible = false);
        mapCharacters.Clear();

        for (int i = 0; i < map.Characters.Length; i++)
        {
            var characterData = map.Characters[i];

            if (characterData.Index != 0 && characterData.Icon != 0)
            {
                characters.Add(new Characters.MapCharacter(map, i, map.CharacterPositions[i], Game.State,
                    (x, y, collisionClass) => CanMoveTo(x, y, false, collisionClass),
                    (x, y) => GetTileFlags(x, y).HasFlag(TileFlags.BlockSight)));
                var sprite = Game.CreateSprite(Layer.Map2D, new(), new(16, 16), 1, palette, false)!;
                sprite.Visible = false;
                mapCharacters.Add(sprite);
            }
        }

        Game.State.SetIsWorldMap(isWorldMap);
		// Note: Transports can only be used on world maps.
		if (!isWorldMap)
			Game.State.TravelType = TravelType.Walk;
		Game.Cursor.PaletteIndex = palette;
		RequestButtonGridPaletteUpdate();
		// e.g. camping depends on the map
		RequestButtonSetup();
		UpdateLight(true);
	}

	void IMapScreen.RestartMusic() => PlayMapSong();

	/// <summary>
	/// The song of a map is given by the map data, 0 stops the music. On the world map the song depends
	/// on the travel type (Set_map_music in the original, called when the map or the travel type changes).
	/// </summary>
	void PlayMapSong()
	{
		playedTravelType = Game.State.TravelType;
		Game.PlaySong(worldMap != null ? WorldMapSongs[(int)playedTravelType] : Map.SongIndex);
	}

	/// <summary>
	/// The flags of the tile at the party position (e.g. for the combat background).
	/// </summary>
	internal uint PartyTileFlags => (uint)GetTileFlags(Game.State.PartyPosition.X, Game.State.PartyPosition.Y);

    private TileFlags GetTileFlags(int x, int y)
    {
		var tile = map!.Tiles[x + y * map.Width];
		var underlayFlags = tile.Underlay == 0 ? TileFlags.None : GetTileInfo(tile.Underlay).Flags;
		// A transport replaces the overlay of its tile (Enter_transport_icons in the original).
		int transportTile = GetTransportTile(x, y);
		int overlayTile = transportTile != 0 ? transportTile : tile.Overlay;

		if (overlayTile == 0)
			return underlayFlags;

		var overlayFlags = GetTileInfo(overlayTile).Flags;

        if (overlayFlags.HasFlag(TileFlags.UnderlayHasPriority))
            return underlayFlags;

        return overlayFlags;
    }

	private int GetTransportTile(int x, int y)
	{
		if (worldMap == null)
			return 0;

		foreach (var transport in Game.State.PlacedTransports)
		{
			if (worldMap.GetPosition(transport.MapIndex, transport.X, transport.Y) == new Position(x, y))
				return TransportTileIndex + (int)transport.Type;
		}

		return 0;
	}

    private bool CanMoveTo(int x, int y, bool player, int collisionClass)
    {
        if (x < 0 || y < 0 || x >= map!.Width || y >= map.Height)
            return false;

        if (!player)
        {
            var testPosition = new Position(x, y);

            if (PresentCharacters.Any(character => character.Position == testPosition))
                return false;
        }

        var tileFlags = GetTileFlags(x, y);

        if (tileFlags.HasFlag(TileFlags.BlockAllMovement))
            return false;

		return tileFlags.HasFlag((TileFlags)(1 << (8 + collisionClass)));
    }
}
