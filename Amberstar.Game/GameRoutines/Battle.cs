using Amber.Common;
using Amberstar.Game.Battle;
using MapCharacter = Amberstar.Game.Characters.MapCharacter;
using Amberstar.Game.Screens;
using Amberstar.GameData;
using Amberstar.GameData.Serialization;

namespace Amberstar.Game;

/// <summary>
/// The things of the defeated monsters.
/// </summary>
internal sealed record BattleLoot(List<(IItem Item, int Count)> Items, int Gold, int Food);

partial class Game
{
	const int BattleSong = 16;
	// played when the party is defeated (by Shandra's rescue and the game over)
	const int DeathSong = 19;
	// Shandra rescues the party if this quest bit is set and the party is lucky.
	const int ShandraQuestBit = 6;
	const int ResurrectionMap = 70;
	static readonly Position ResurrectionPosition = new(16, 13);

	/// <summary>
	/// The battle which is shown by the battle screen.
	/// </summary>
	internal Battle.Battle? CurrentBattle { get; private set; }

	/// <summary>
	/// The 1-based combat background of the current battle.
	/// </summary>
	internal int CurrentBattleBackground { get; private set; } = 1;

	/// <summary>
	/// The loot which is shown by the loot screen.
	/// </summary>
	internal BattleLoot? CurrentLoot { get; private set; }

	// the monster on the map which is fought (it is removed when the party wins)
	MapCharacter? battleMapCharacter;
	// the encounter event of the battle and its map (the event is saved when the party wins)
	(IEvent Event, int MapIndex)? battleEvent;

	/// <summary>
	/// The combat background is given by the first set bit 16-29 of the tile flags at the party position
	/// (CombatYes in PERSONS.ASM). Without any of these bits the first background is used.
	/// </summary>
	internal static int GetCombatBackground(uint tileFlags)
	{
		for (int bit = 16; bit < 30; bit++)
		{
			if ((tileFlags & (1u << bit)) != 0)
				return bit - 15;
		}

		return 1;
	}

	/// <summary>
	/// A monster on the map reached the party (Battle_check in the program). Its character index is the monster group.
	/// </summary>
	internal void MonsterReachedParty(MapCharacter monster)
	{
		// A screen which opens after the running fade (e.g. a chest on this tile) goes first.
		if (ScreenHandler.ScreensAreChanging || CurrentBattle != null || State.TravelType >= TravelType.Eagle || ScreenHandler.ActiveScreen is not IMapScreen ||
			!State.IsMapCharacterActive(monster.Map.Index, 1 + monster.Index))
			return;

		RequestBattle(monster.CharacterIndex, monster);
	}

	/// <summary>
	/// Asks the player to fight or to flee (CombatReq_Mod in PERSONS.ASM).
	/// </summary>
	internal void RequestBattle(int monsterGroupIndex, MapCharacter? mapCharacter = null)
	{
		void Fight() => StartBattle(monsterGroupIndex, mapCharacter: mapCharacter);

		// The combat requester uses a larger window than the other confirmations.
		AskForConfirmation(LoadMessageText(Message.AttackOrFlee), () => AfterScreenClosed(Fight),
			() => AfterScreenClosed(() => TryToAvoidBattle(monsterGroupIndex, mapCharacter)), true);
	}

	/// <summary>
	/// Invisible parties always escape. Otherwise the dexterity and luck of the active member are probed.
	/// If this fails the monsters strike first (CombatNo in PERSONS.ASM).
	/// </summary>
	void TryToAvoidBattle(int monsterGroupIndex, MapCharacter? mapCharacter)
	{
		bool escaped = State.ActiveSpells[(int)ActiveSpellType.Invisibility].Duration != 0 || State.TravelType == TravelType.SuperChicken;

		if (!escaped)
		{
			var partyMember = State.ActivePartyMember!;
			int value = partyMember.Attributes[GameData.Attribute.Dexterity].TotalCurrent + partyMember.Attributes[GameData.Attribute.Luck].TotalCurrent;
			escaped = value >= 150 || value >= Random(0, 149);
		}

		if (!escaped)
		{
			StartBattle(monsterGroupIndex, monsterAdvantage: true, mapCharacter: mapCharacter);
			return;
		}

		ResetPartyPosition();
	}

	/// <summary>
	/// The party goes back to its previous position (Restore_coords in the original).
	/// </summary>
	void ResetPartyPosition()
	{
		switch (ScreenHandler.FindMapScreen())
		{
			case Map2DScreen map2DScreen:
				map2DScreen.ResetPartyPosition();
				break;
			case Map3DScreen map3DScreen:
				map3DScreen.ResetPartyPosition();
				break;
		}
	}

	/// <summary>
	/// An encounter event starts a battle without the combat requester. The event is only saved when the party
	/// wins, so the monsters are still there after the party fled (Encounter and End_of_combat in the program,
	/// the released source code saves the event at once and shows the requester).
	/// </summary>
	internal void StartEncounter(int monsterGroupIndex, IEvent encounterEvent, int mapIndex)
	{
		StartBattle(monsterGroupIndex);
		battleEvent = (encounterEvent, mapIndex);
	}

	/// <summary>
	/// Starts a battle against a monster group (MON_DATA.AMB).
	/// </summary>
	internal void StartBattle(int monsterGroupIndex, bool partyAdvantage = false, bool monsterAdvantage = false, MapCharacter? mapCharacter = null)
	{
		var monsterGroup = AssetProvider.MonsterGroupLoader.LoadMonsterGroup(monsterGroupIndex);
		var partyMembers = State.PartyMembersWithSlot.Where(p => p.PartyMember != null)
			.Select(p => new PartyMemberParticipant(p.PartyMember!, p.SlotIndex + 1)).ToList();

		CurrentBattleBackground = ScreenHandler.FindMapScreen() switch
		{
			Map2DScreen map2DScreen => GetCombatBackground(map2DScreen.PartyTileFlags),
			Map3DScreen map3DScreen => GetCombatBackground(map3DScreen.PartyTileFlags),
			_ => 1
		};

		// Invisible parties strike first.
		partyAdvantage |= State.ActiveSpells[(int)ActiveSpellType.Invisibility].Duration != 0;
		battleMapCharacter = mapCharacter;

		State.FixCombatPositions();
		CurrentBattle = new(AssetProvider, monsterGroup, partyMembers, State.CombatPositions, partyAdvantage, monsterAdvantage,
			Probe, (min, max) => Random(min, max))
		{
			ActivateSpell = (type, value, duration) => ActivateSpell(type, value, duration),
			UseMagicItem = (owner, itemSlot, equipped) => UseMagicItemCharge(new(owner, itemSlot, equipped))
		};

		PlaySong(BattleSong);
		ScreenHandler.PushScreen(ScreenType.Battle, () => AfterScreenClosed(FinishBattle));
	}

	/// <summary>
	/// The active member chooses a spell for the next battle round. The spell is cast during the round.
	/// </summary>
	internal void SelectBattleSpell(Action<(SpellSchool School, int SpellNumber)?> selected)
	{
		SpellCaster = State.ActivePartyMember;
		SpellLocation = SpellLocation.Battle;
		SelectedSpell = null;
		magicItem = null;

		ScreenHandler.PushScreen(ScreenType.SpellSelect, () => AfterScreenClosed(() => selected(SelectedSpell)));
	}

	/// <summary>
	/// Uses the spell of an item in a battle (L11ed4 and L18730 in the original). The inventory is closed and
	/// the spell becomes the action of the item's owner. Its targets are chosen like for spells.
	/// </summary>
	internal void UseItemInBattle(IPartyMember owner, ItemSlot itemSlot, bool equipped)
	{
		var item = itemSlot.Item!;
		var spellData = LoadSpellData(item.SpellSchool, item.SpellIndex);

		if (!CanCastSpellAt(spellData, SpellLocation.Battle))
		{
			ShowTextMessage(LoadMessageText(Message.SpellDoesNotWorkHere));
			return;
		}

		ScreenHandler.PopScreen();

		int slot = State.PartyMembersWithSlot.FirstOrDefault(p => p.PartyMember == owner, (-1, null)).Item1 + 1;

		// Some special spells can't be cast by the party (they do nothing).
		if (slot == 0 || CurrentBattle?.CanChooseAction(slot) != true || !BattleAction.PartyCanCastInBattle(item.SpellSchool, item.SpellIndex))
			return;

		AfterScreenClosed(() =>
		{
			if (ScreenHandler.ActiveScreen is BattleScreen battleScreen)
				battleScreen.ChooseItemSpell(slot, itemSlot, equipped);
		});
	}

	/// <summary>
	/// The texts which ask for the target of a battle spell (Message files 7 and 8).
	/// </summary>
	internal static Message? GetSpellTargetMessage(SpellSchool school, int spellNumber, SpellTarget target) => (school, spellNumber) switch
	{
		(SpellSchool.White, >= 1 and <= 5) => Message.WhoToHeal,
		(SpellSchool.White, 10) => Message.WhosePoisonToCure,
		(SpellSchool.White, 11) => Message.WhoseParalysisToCure,
		(SpellSchool.White, 12) => Message.WhoseDiseaseToCure,
		(SpellSchool.White, 13) => Message.WhoseAgingToCure,
		(SpellSchool.White, 14) => Message.WhosePetrificationToCure,
		(SpellSchool.White, 16) => Message.WhosePanicToRemove,
		(SpellSchool.White, 17) => Message.WhoseIrritationToRemove,
		(SpellSchool.White, 18) => Message.WhoseBlindnessToCure,
		(SpellSchool.White, 19) => Message.WhoseMadnessToCure,
		(SpellSchool.White, 20) => Message.WhichMonsterToParalyze,
		(SpellSchool.White, 21) => Message.WhichGroupToSleep,
		(SpellSchool.White, 22) => Message.WhichMonsterToPanic,
		(SpellSchool.White, 23) => Message.WhichMonsterToIrritate,
		(SpellSchool.White, 24) => Message.WhichMonsterToBlind,
		(SpellSchool.White, 25) => Message.WhichUndeadToDestroy,
		(SpellSchool.White, 26) => Message.WhichUndeadGroup,
		(SpellSchool.Gray, 23) => Message.WhoToHaste,
		(SpellSchool.Black, 21) => Message.WhichMonsterToDissolve,
		(SpellSchool.Special, 13) => Message.WhichDemonToBanish,
		(SpellSchool.Special, 14 or 15) => Message.WhoseSpellPointsToRestore,
		_ => target switch
		{
			SpellTarget.Monster => Message.WhichMonster,
			SpellTarget.MonsterGroup => Message.WhichMonsterGroup,
			_ => null
		}
	};

	/// <summary>
	/// The armour protection, weapon power and anti-magic spells affect the battle.
	/// </summary>
	internal void UpdateBattleSpells(Battle.Battle battle)
	{
		int Value(ActiveSpellType type) => State.ActiveSpells[(int)type].Duration == 0 ? 0 : State.ActiveSpells[(int)type].Value;

		battle.ArmorProtection = Value(ActiveSpellType.ArmorProtection);
		battle.WeaponPower = Value(ActiveSpellType.WeaponPower);
		battle.AntiMagic = Value(ActiveSpellType.AntiMagic);
	}

	/// <summary>
	/// After a won battle the monster leaves the map, the experience is distributed and the
	/// things of the monsters can be taken (0x19662 in the program).
	/// </summary>
	void FinishBattle()
	{
		// the battle was aborted (a savegame was loaded)
		if (CurrentBattle == null)
			return;

		var battle = CurrentBattle;
		CurrentBattle = null;
		var mapCharacter = battleMapCharacter;
		battleMapCharacter = null;
		var encounterEvent = battleEvent;
		battleEvent = null;
		int experience = battle.Finish();

		UpdatePartyMembers();

		if (battle.Result == BattleResult.PartyDefeated)
		{
			PartyDefeated();
			return;
		}

		ScreenHandler.FindMapScreen()?.RestartMusic();
		PartyMembersChanged();

		// After fleeing the party goes back to its previous position, the monsters stay (End_of_combat in the program).
		if (battle.Result == BattleResult.PartyFled)
			ResetPartyPosition();

		if (battle.Result != BattleResult.Won)
			return;

		if (encounterEvent is var (@event, mapIndex) && @event.SaveIndex != 0)
			State.SetEventBit(mapIndex, @event.SaveIndex, true);

		if (mapCharacter != null)
			State.SetMapCharacterActive(mapCharacter.Map.Index, 1 + mapCharacter.Index, false);

		var loot = new BattleLoot([.. battle.LootItems.Select(slot => (slot.Item!, (int)slot.Count))], battle.LootGold, battle.LootFood);

		void ShowLoot()
		{
			if (loot.Items.Count == 0 && loot.Gold == 0 && loot.Food == 0)
				return;

			CurrentLoot = loot;
			ScreenHandler.PushScreen(ScreenType.Loot, () => CurrentLoot = null);
		}

		if (experience != 0)
			ShowTextMessage($"{string.Join(" ", LoadMessageText(Message.EachMemberReceives).GetLines(int.MaxValue))} {experience} EP.", () => AfterScreenClosed(ShowLoot));
		else
			ShowLoot();
	}

	/// <summary>
	/// Nobody of the party can act anymore. If the quest bit 6 is set and the average luck of
	/// the party succeeds, Shandra rescues the party. Otherwise the game is over (0x7a2 in the program).
	/// </summary>
	internal void PartyDefeated()
	{
		var partyMembers = State.PartyMembers.ToList();
		int averageLuck = partyMembers.Count == 0 ? 0 : partyMembers.Sum(partyMember => partyMember.Attributes[GameData.Attribute.Luck].TotalCurrent) / partyMembers.Count;

		if (State.IsQuestBitSet(ShandraQuestBit) && Probe(averageLuck))
			Resurrection();
		else
			GameOver();
	}

	/// <summary>
	/// Shandra heals the party which wakes up the next morning at her place ("Resurrection sequence" at 0x9a8 in the program).
	/// </summary>
	void Resurrection()
	{
		PlaySong(DeathSong);

		State.Day++;
		State.TravelledDays++;

		if (State.Day == 31)
		{
			State.Day = 1;

			if (++State.Month == 13)
			{
				State.Month = 1;
				State.Year++;
				State.RelativeYear++;
			}
		}

		State.Hour = 7;
		State.Minute = 20;

		foreach (var partyMember in State.PartyMembers)
		{
			partyMember.RemoveCondition((Condition)0xffff);
			partyMember.HitPoints.CurrentValue = partyMember.HitPoints.TotalMax;
		}

		UpdatePartyMembers();
		ResetStatusIcons();
		ScreenHandler.ClearAllScreens();
		// the picture of the magic prison with the text (Resurrection_sequence in the program)
		ShowPictureWithText(Image80x80.MagicPrison, LoadMessageText(Message.ShandraRescue), () => AfterScreenClosed(() =>
			Teleport(ResurrectionPosition.X, ResurrectionPosition.Y, Direction.Up, ResurrectionMap, true)));
	}

	/// <summary>
	/// The goddess Bala receives the party. The game starts again with the savegame
	/// or the initial game ("Game Over sequence" at 0xba4 in the program).
	/// </summary>
	void GameOver()
	{
		PlaySong(DeathSong);
		ScreenHandler.ClearAllScreens();
		// the picture of the dead people with the text (Game_over_sequence in the program)
		ShowPictureWithText(Image80x80.DeadPeople, LoadMessageText(Message.PartyDeath), () => AfterScreenClosed(RestartGame));
	}

	/// <summary>
	/// Loads the savegame or starts the game again (also after the outro).
	/// </summary>
	internal void RestartGame()
	{
		if (HasSavegame)
		{
			LoadGameAndContinue();
			return;
		}

		ResetGameState();
		ScreenHandler.ClearAllScreens();

		if (Configuration.ShowMainMenu)
			ScreenHandler.PushScreen(ScreenType.MainMenu);
		else
			Teleport(1 + State.PartyPosition.X, 1 + State.PartyPosition.Y, State.PartyDirection, State.MapIndex, true, true);
	}

	/// <summary>
	/// Forgets the battle and its loot without finishing it (e.g. when a savegame is loaded during the battle).
	/// </summary>
	void AbortBattle()
	{
		CurrentBattle = null;
		battleMapCharacter = null;
		battleEvent = null;
		CurrentLoot = null;
	}

	void ResetGameState()
	{
		State.LoadFrom(AssetProvider.SavegameLoader.LoadSavegame());
		State.ResetPartyMembers();
		ResetStatusIcons();
		UpdatePartyMembers();
	}

	internal void ShowNotImplementedMessage(string feature, Action? nextAction = null) => ShowTextMessage($"{feature} is not implemented yet.", nextAction);
}
