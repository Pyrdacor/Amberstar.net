using System.ComponentModel;
using Amber.Assets.Common;
using Amber.Common;
using Amber.IO.Common.FileSystem;
using Amber.IO.Common.Serialization;
using Amber.IO.FileFormats.Serialization;
using Amber.Serialization;
using Amberstar.GameData.Serialization;
using Amberstar.GameData.Legacy.Dos;
using Amberstar.GameData.Legacy.Translation;
using Amiga.FileFormats.LHA;

namespace Amberstar.GameData.Legacy;

public enum LegacyPlatform
{
	Source, // published source data files
	Atari,
	Amiga,
	Dos,
}

public enum EmbeddedDataOffset
{
	Version,
	GlyphMappings,
	RaceNames, // RACEDAT.DAT
	ClassNames, // CLASSDAT.DAT
	SpellSchoolNames,
	Graphics,
	TextConversionTab,
	Windows,
	Cursors,
	UITexts,
	Music,
	EnterWordLabel,
	ShadowTable, // SHADOW.DAT
	AltarPuzzle,
	CombatData,
	CombatPalette,
	MonsterGraphicPositions,
	DamageDigits,
	SongNames,
	LoadingScreen,
	LoadingScreenPalette,
	ItemSparkleCode,
	CurseAnimationCode,
}

public class AssetProvider : IAssetProvider
{
	// The UI palette seems to be existent in multiple places inside the program data.
	// But we keep things simple.
	private static readonly IGraphic UIPalette = Legacy.PaletteLoader.LoadPalette(new DataReader(
	[
		0x00, 0x00,
		0x07, 0x50,
		0x03, 0x33,
		0x02, 0x22,
		0x01, 0x11,
		0x07, 0x42,
		0x06, 0x31,
		0x02, 0x00,
		0x05, 0x66,
		0x03, 0x45,
		0x07, 0x54,
		0x06, 0x43,
		0x05, 0x32,
		0x04, 0x21,
		0x03, 0x10,
		0x07, 0x65
	]));
    private static readonly IGraphic ItemPalette = Legacy.PaletteLoader.LoadPalette(new DataReader(
    [
        0x00, 0x00,
        0x06, 0x51,
        0x03, 0x33,
        0x02, 0x22,
        0x01, 0x11,
        0x05, 0x31,
        0x04, 0x21,
        0x01, 0x24,
        0x02, 0x36,
        0x06, 0x10,
        0x03, 0x10,
        0x05, 0x41,
        0x03, 0x40,
        0x04, 0x51,
        0x04, 0x44,
        0x07, 0x65
    ]));
    // The palette of the altar puzzle which is stored right before the puzzle data.
    private static readonly IGraphic PuzzlePalette = Legacy.PaletteLoader.LoadPalette(new DataReader(
    [
        0x00, 0x00,
        0x05, 0x21,
        0x03, 0x33,
        0x02, 0x22,
        0x01, 0x11,
        0x07, 0x63,
        0x07, 0x51,
        0x06, 0x40,
        0x05, 0x30,
        0x04, 0x20,
        0x03, 0x10,
        0x02, 0x00,
        0x00, 0x12,
        0x01, 0x22,
        0x04, 0x10,
        0x06, 0x66
    ]));
    private static readonly IGraphic AutomapPalette = Legacy.PaletteLoader.LoadPalette(new DataReader(
    [
        0x00, 0x00,
        0x05, 0x00,
        0x03, 0x33,
        0x02, 0x22,
        0x01, 0x11,
        0x04, 0x44,
        0x05, 0x55,
        0x02, 0x10,
        0x03, 0x20,
        0x04, 0x31,
        0x05, 0x42,
        0x00, 0x12,
        0x01, 0x23,
        0x03, 0x51,
        0x02, 0x30,
        0x06, 0x66
    ]));

    static readonly Dictionary<LegacyPlatform, string> programFileNames = new()
	{
		{ LegacyPlatform.Atari, "AMBRSTAR.68K" },
		{ LegacyPlatform.Amiga, "AMBERDEV.UDO" },
	};

	static readonly Dictionary<LegacyPlatform, Func<IReadOnlyFile, ProgramData>> programFileLoaders = new()
	{
		{ LegacyPlatform.Atari, LoadAtariProgramData },
		{ LegacyPlatform.Amiga, LoadAmigaProgramData },
	};

	readonly IReadOnlyFileSystem fileSystem;
	readonly DosGameData? dosData;
	readonly Dictionary<AssetType, Dictionary<int, Asset>> assets = [];
	readonly Dictionary<AssetType, IFileContainer> assetContainers = [];
	readonly Dictionary<AssetIdentifier, IAsset> translatedAssets = [];
	readonly GameTranslation? translation;
	readonly Lazy<ProgramData> programData;
	readonly Lazy<ITextLoader> textLoader;
	readonly Lazy<IPlaceLoader> placeLoader;
	readonly Lazy<ILayoutLoader> layoutLoader;
	readonly Lazy<IUIGraphicLoader> uIGraphicLoader;
	readonly Lazy<IMapLoader> mapLoader;
	readonly Lazy<IPaletteLoader> paletteLoader;
	readonly Lazy<IGraphicLoader> graphicLoader;
	readonly Lazy<ITilesetLoader> tilesetLoader;
	readonly Lazy<IFontLoader> fontLoader;
	readonly Lazy<ISavegameLoader> savegameLoader;
	readonly Lazy<ILabDataLoader> labDataLoader;
	readonly Lazy<IChestLoader> chestLoader;
    readonly Lazy<ICursorLoader> cursorLoader;
    readonly Lazy<IMonsterLoader> monsterLoader;
    readonly Lazy<IPersonLoader> personLoader;
    readonly Lazy<IItemLoader> itemLoader;
    readonly Lazy<IItemFactory> itemFactory;
    readonly Lazy<IClassDataLoader> classDataLoader;
    readonly Lazy<ISpellDataLoader> spellDataLoader;
    readonly Lazy<IShadowTable> shadowTable;
    readonly Lazy<IAltarPuzzle?> altarPuzzle;
    readonly Lazy<IMonsterGroupLoader> monsterGroupLoader;
    readonly Lazy<ICombatData> combatData;
    readonly Lazy<ISongLoader> songLoader;
    readonly Lazy<IOutroData?> outroData;
    readonly Lazy<IIntroData?> introData;
    readonly Lazy<IThalionLogo?> thalionLogo;
    readonly Lazy<IDosCutscene?> dosIntro;
    readonly Lazy<IDosOutro?> dosOutro;

    private ProgramData Data => programData.Value;
	public ITextLoader TextLoader => textLoader.Value;
	public IPlaceLoader PlaceLoader => placeLoader.Value;
	public ILayoutLoader LayoutLoader => layoutLoader.Value;
	public IUIGraphicLoader UIGraphicLoader => uIGraphicLoader.Value;
	public IMapLoader MapLoader => mapLoader.Value;
	public IPaletteLoader PaletteLoader => paletteLoader.Value;
	public IGraphicLoader GraphicLoader => graphicLoader.Value;
	public ITilesetLoader TilesetLoader => tilesetLoader.Value;
	public IFontLoader FontLoader => fontLoader.Value;
	public ISavegameLoader SavegameLoader => savegameLoader.Value;
	public ILabDataLoader LabDataLoader => labDataLoader.Value;
	public IChestLoader ChestLoader => chestLoader.Value;
    public ICursorLoader CursorLoader => cursorLoader.Value;
    public IMonsterLoader MonsterLoader => monsterLoader.Value;
    public IPersonLoader PersonLoader => personLoader.Value;
    public IItemLoader ItemLoader => itemLoader.Value;
    public IItemFactory ItemFactory => itemFactory.Value;
    public IClassDataLoader ClassDataLoader => classDataLoader.Value;
    public ISpellDataLoader SpellDataLoader => spellDataLoader.Value;
    public IShadowTable ShadowTable => shadowTable.Value;
    public IAltarPuzzle? AltarPuzzle => altarPuzzle.Value;
    public IMonsterGroupLoader MonsterGroupLoader => monsterGroupLoader.Value;
    public ICombatData CombatData => combatData.Value;
    public ISongLoader SongLoader => songLoader.Value;
    public IOutroData? OutroData => outroData.Value;
    public IIntroData? IntroData => introData.Value;
    public IThalionLogo? ThalionLogo => thalionLogo.Value;
    public IDosCutscene? DosIntro => dosIntro.Value;
    public IDosOutro? DosOutro => dosOutro.Value;

#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
    public AssetProvider(IReadOnlyFileSystem fileSystem)
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
	{
		this.fileSystem = fileSystem;

		if (DosGameData.IsDosVersion(fileSystem))
		{
			var dos = new DosGameData(fileSystem);
			dosData = dos;
			programData = new(() => Translate(new ProgramData(dos)));
			Platform = LegacyPlatform.Dos;
		}
		else
		{
			foreach (var platform in programFileNames.Keys)
			{
				var programFile = fileSystem.GetFile(programFileNames[platform]);

				if (programFile != null)
				{
					programData = new(() => Translate(programFileLoaders[platform](programFile)));
					Platform = platform;
					break;
				}
			}
		}

		if (Platform == LegacyPlatform.Source)
			programData = new(() => LoadProgramDataFromSource(fileSystem));

		translation = GameTranslation.Load(fileSystem);

		var builtinPalettes = new Dictionary<BuiltinPalette, IGraphic>()
		{
			{ BuiltinPalette.UI, UIPalette },
            { BuiltinPalette.Item, ItemPalette },
            { BuiltinPalette.Automap, AutomapPalette },
            { BuiltinPalette.Puzzle, PuzzlePalette },
            { BuiltinPalette.Cursor, UIPalette },
        };

		textLoader = new(() => new TextLoader(this, Data.TextFragments, translation));
		placeLoader = new(() => new PlaceLoader(this));
		layoutLoader = new(() => new LayoutLoader(this, Data.LayoutBlocks,
			Data.LayoutBottomCorners, Data.LayoutBottomCornerMasks, Data.PortraitArea));
		uIGraphicLoader = new(() => new UIGraphicLoader(this, Data.LayoutBlocks[77])); // layout block 77 is the empty item slot
		mapLoader = new(() => new MapLoader(this));		
		paletteLoader = new(() => new PaletteLoader(this, dosData == null ? builtinPalettes : LoadDosBuiltinPalettes(dosData)));
		graphicLoader = new(() => new GraphicLoader(this, Data.LoadingScreenData, Data.LoadingScreenPaletteData));
		tilesetLoader = new(() => new TilesetLoader(this));
		fontLoader = new(() => ExtendFont(dosData == null ? new FontLoader(this) : new DosFontLoader(dosData)));
		savegameLoader = new(() => new SavegameLoader(this));
		labDataLoader = new(() => new LabDataLoader(this));
		chestLoader = new(() => new ChestLoader(this));
        cursorLoader = new(() => new CursorLoader(this));
        monsterLoader = new(() => new MonsterLoader(this));
        personLoader = new(() => new PersonLoader(this, textLoader));
        itemLoader = new(() => new ItemLoader(monsterLoader, personLoader, chestLoader, placeLoader));
        itemFactory = new(() => new ItemFactory());
        classDataLoader = new(() => new ClassDataLoader(() => Data.ClassData));
        spellDataLoader = new(() => new SpellDataLoader(() => Data.SpellData));
        shadowTable = new(() => new ShadowTable(Data.ShadowData));
        altarPuzzle = new(() => Data.AltarPuzzleData.Length == 0 ? null : new AltarPuzzle(Data.AltarPuzzleData));
        monsterGroupLoader = new(() => new MonsterGroupLoader(this));
        combatData = new(() => new CombatData(Data.CombatData, Data.CombatPaletteData, Data.MonsterGraphicData,
			Data.SpellAnimationData, Data.DamageDigitData, dosData == null ? null : LoadDosCombatPalettes(dosData)));
        songLoader = new(() => new SongLoader(this, Platform, Data.SongMusicIndices, Data.SongNames, LoadAmigaSamples()));
        outroData = new(LoadOutroData);
        introData = new(LoadIntroData);
        thalionLogo = new(LoadThalionLogo);
        // the data is loaded when they are started
        dosIntro = new(() => dosData != null && fileSystem.GetFile(Dos.DosIntro.ArchiveName) != null ? new Dos.DosIntro(dosData) : null);
        dosOutro = new(() => dosData != null && fileSystem.GetFile(Dos.DosOutro.ArchiveName) != null ? new Dos.DosOutro(dosData) : null);
    }

	/// <summary>
	/// The music modules of the Amiga version contain no samples. They all use the samples of SAMPLEDA.IMG
	/// (8 bit signed) which follow the modules in memory.
	/// </summary>
	private byte[] LoadAmigaSamples()
	{
		if (Platform != LegacyPlatform.Amiga)
			return [];

		var file = fileSystem.GetFile("SAMPLEDA.IMG");

		if (file == null)
			return [];

		using var reader = file.Stream.GetReader();
		reader.Position = 0;

		return reader.ReadBytes(reader.Size);
	}

	/// <summary>
	/// The outro is the separate program EXTRO.68K. Its data segment is LOB packed. On the Amiga it is EXTRO.UDO,
	/// a LOB packed program (its text and data segment give the image with the addresses from 0).
	/// </summary>
	private IOutroData? LoadOutroData()
	{
		string fileName = Platform == LegacyPlatform.Amiga ? "EXTRO.UDO" : "EXTRO.68K";
		var file = fileSystem.GetFile(fileName);

		if (file == null)
			return null;

		try
		{
			using var fileReader = file.Stream.GetReader();

			if (Platform == LegacyPlatform.Amiga)
			{
				var unpacked = new FileReader().ReadFile(fileName, fileReader).Files.Values.First();
				unpacked.Position = 0;
				var program = PrgReader.Read(unpacked);

				return Translate(new OutroData([.. program.TextSegment, .. program.DataSegment], Platform));
			}

			var prgFile = PrgReader.Read(fileReader);
			var container = new FileReader().ReadFile(fileName, new DataReader(prgFile.DataSegment));
			var reader = container.Files.Values.First();
			reader.Position = 0;

			return Translate(new OutroData(reader.ReadBytes(reader.Size), Platform));
		}
		catch
		{
			return null;
		}
	}

	private OutroData Translate(OutroData outro)
	{
		translation?.Apply(outro);

		return outro;
	}

	/// <summary>
	/// The intro is the separate program INTRO.68K. Its data segment is LOB packed (the unpacked program has the code,
	/// the data and the relocation table, the addresses are from 0).
	/// On the Amiga the title picture is INTRO.UDO and the credits are the program INTRO_P.UDO (both LOB packed).
	/// </summary>
	private IIntroData? LoadIntroData()
	{
		if (Platform == LegacyPlatform.Amiga)
		{
			var program = LoadAmigaFile("INTRO_P.UDO");
			var titlePicture = LoadAmigaFile("INTRO.UDO");

			if (program == null || titlePicture == null)
				return null;

			try
			{
				return new IntroData(PrgReader.Read(new DataReader(program)).TextSegment, titlePicture);
			}
			catch
			{
				return null;
			}
		}

		if (Platform != LegacyPlatform.Atari)
			return null;

		var file = fileSystem.GetFile("INTRO.68K");

		if (file == null)
			return null;

		try
		{
			using var fileReader = file.Stream.GetReader();
			var prgFile = PrgReader.Read(fileReader);
			var container = new FileReader().ReadFile("INTRO.68K", new DataReader(prgFile.DataSegment));
			var reader = container.Files.Values.First();
			reader.Position = 0;

			return new IntroData(reader.ReadBytes(reader.Size));
		}
		catch
		{
			return null;
		}
	}

	/// <summary>
	/// The unpacked data of a LOB packed file of the Amiga version, or null if it is missing or can't be read.
	/// </summary>
	private byte[]? LoadAmigaFile(string fileName)
	{
		var file = fileSystem.GetFile(fileName);

		if (file == null)
			return null;

		try
		{
			using var fileReader = file.Stream.GetReader();
			var reader = new FileReader().ReadFile(fileName, fileReader).Files.Values.First();
			reader.Position = 0;

			return reader.ReadBytes(reader.Size);
		}
		catch
		{
			return null;
		}
	}

	/// <summary>
	/// The logo of Thalion is the separate program THALION.68K (not packed, the addresses are from 0).
	/// On the Amiga it is the picture TH_LOGO.UDO (LOB packed).
	/// </summary>
	private IThalionLogo? LoadThalionLogo()
	{
		if (Platform == LegacyPlatform.Amiga)
		{
			var picture = LoadAmigaFile("TH_LOGO.UDO");

			return picture == null ? null : new AmigaThalionLogo(picture);
		}

		if (Platform != LegacyPlatform.Atari)
			return null;

		var file = fileSystem.GetFile("THALION.68K");

		if (file == null)
			return null;

		try
		{
			using var fileReader = file.Stream.GetReader();

			return new ThalionLogo(PrgReader.Read(fileReader).TextSegment);
		}
		catch
		{
			return null;
		}
	}

	public LegacyPlatform Platform { get; } = LegacyPlatform.Source;

	/// <summary>
	/// True if the game data has a translation (see <see cref="GameTranslation"/>).
	/// </summary>
	public bool HasTranslation => translation != null;

	/// <summary>
	/// The PO file of the translation or null.
	/// </summary>
	public PoFile? TranslationFile => translation?.File;

	/// <summary>
	/// Characters of the translation which are not part of the character set of the game. They are
	/// known after the texts were loaded.
	/// </summary>
	public IReadOnlySet<char> InvalidTranslationCharacters => translation?.InvalidCharacters ?? [];

	/// <summary>
	/// The characters of the translation which the fonts don't have (see <see cref="GlyphFile"/>) or null.
	/// </summary>
	public CustomCharset? TranslationCharset => translation?.Charset;

	private IFontLoader ExtendFont(IFontLoader loader) =>
		translation?.Charset is CustomCharset charset ? new ExtendedFontLoader(loader, charset) : loader;

	sealed class ExtendedFontLoader(IFontLoader loader, CustomCharset charset) : IFontLoader
	{
		IFont? font;

		public IFont LoadFont() => font ??= new ExtendedFont(loader.LoadFont(), charset);
	}

	private ProgramData Translate(ProgramData data)
	{
		translation?.Apply(data);

		return data;
	}

	private static ProgramData LoadAtariProgramData(IReadOnlyFile file)
	{
		using var fileReader = file.Stream.GetReader();

		var prgFile = PrgReader.Read(fileReader);
		IDataReader programDataReader;

		try
		{
			// Is it a LHA file?
			var stream = new MemoryStream(prgFile.DataSegment);
			var lha = LHAReader.LoadLHAFile(stream);
			var dataFile = lha.RootDirectory.GetFiles().FirstOrDefault();

			if (dataFile == null)
				throw new Exception();

			// Again a prg file?
			try
			{
				prgFile = PrgReader.Read(new DataReader(dataFile.Data));

				programDataReader = new DataReader(prgFile.DataSegment);
			}
			catch
			{
				// No? Use raw data.
				programDataReader = new DataReader(dataFile.Data);
			}
		}
		catch
		{
			// No? Use raw data.
			programDataReader = new DataReader(prgFile.DataSegment);
		}

        return new ProgramData(programDataReader, FindAtariOffset);
	}

	private static ProgramData LoadAmigaProgramData(IReadOnlyFile file)
	{
        using var fileReader = file.Stream.GetReader();

        // AMBERDEV.UDO is a lob compressed (GEMDOS) Prg file.
        // The FileReader will take care of the decompression.
        var fileContainer = new FileReader().ReadFile("AMBERDEV.UDO", fileReader);

		var reader = fileContainer.Files.Values.First();
        var prgFile = PrgReader.Read(reader);

        // In contrast to the Atari version, the Amiga version does not use
        // the data segment for the program data, but instead has it directly
        // in the text segment. We use the reloc table to find the offsets
		// of the embedded data files.
        var relocTable = prgFile.RelocTable;

        bool FindOffset(EmbeddedDataOffset embeddedDataFile, IDataReader dataReader)
		{
			return FindAmigaOffset(embeddedDataFile, dataReader, relocTable);
        }

        return new ProgramData(new DataReader(prgFile.TextSegment), FindOffset);
    }

	private static ProgramData LoadProgramDataFromSource(IReadOnlyFileSystem fileSystem)
	{
		// TODO: From single files like LAYOUT.ICN etc
		throw new NotImplementedException();
	}

	private Dictionary<int, Asset> GetProgramDataAssetList(AssetType type)
	{
		Dictionary<int, Asset> CreateAssets(Dictionary<int, IDataReader> source)
		{
			return source.ToDictionary(e => e.Key, e => new Asset(new(type, e.Key), e.Value));
		}

		return type switch
		{
			AssetType.Place => CreateAssets(Data.PlacesData),
			AssetType.PlaceName => CreateAssets(Data.PlaceNames),
			AssetType.SpellName => CreateAssets(Data.SpellNames),
			AssetType.SpellSchoolName => CreateAssets(Data.SpellSchoolNames),
			AssetType.ClassName => CreateAssets(Data.ClassNames),
			AssetType.RaceName => CreateAssets(Data.RaceNames),
			AssetType.AttributeName => CreateAssets(Data.AttributeNames),
			AssetType.SkillName => CreateAssets(Data.SkillNames),
			AssetType.CharInfoText => CreateAssets(Data.CharInfoTexts),
			AssetType.LanguageName => CreateAssets(Data.LanguageNames),
			AssetType.ConditionName => CreateAssets(Data.ConditionNames),
			AssetType.ItemTypeName => CreateAssets(Data.ItemTypeNames),
            AssetType.Layout => CreateAssets(Data.Layouts),
			AssetType.UIGraphic => CreateAssets(Data.UIGraphics),
			AssetType.Button => CreateAssets(Data.Buttons),
			AssetType.StatusIcon => CreateAssets(Data.StatusIcons),
			AssetType.ItemGraphic => CreateAssets(Data.ItemGraphics),
			AssetType.SkyGradient => CreateAssets(Data.SkyGradients),
			AssetType.Font => CreateAssets(Data.Fonts),
			AssetType.Window => CreateAssets(Data.Windows),
			AssetType.Cursor => CreateAssets(Data.Cursors),
			AssetType.UIText => CreateAssets(Data.UITexts),
			AssetType.Music => CreateAssets(Data.Songs),
			AssetType.Message => Data.MessageData.Select((data, index) => (data, index)).ToDictionary(x => 1 + x.index, x => new Asset(new(AssetType.Message, 1 + x.index), x.data)),
            _ => throw new AmberException(ExceptionScope.Application, $"Unsupported asset type {type} for legacy asset provider")
		};
	}

	private Asset? GetAssetFromProgramData(AssetIdentifier identifier)
	{
		bool hasAssetList = assets.TryGetValue(identifier.Type, out var assetList);

		if (hasAssetList && assetList!.TryGetValue(identifier.Index, out var asset))
			return asset;

		if (!hasAssetList)
		{
			assetList = GetProgramDataAssetList(identifier.Type);
			assets.Add(identifier.Type, assetList);
		}

		return assetList!.GetValueOrDefault(identifier.Index);
	}

	/// <summary>
	/// The built-in palettes of the DOS version are stored in AMBEDATA.DAT with all 6 bits per color component.
	/// </summary>
	private static Dictionary<BuiltinPalette, IGraphic> LoadDosBuiltinPalettes(DosGameData dos)
	{
		IGraphic Load(int index) => Legacy.PaletteLoader.LoadWidePalette(new DataReader(
			DosGraphics.VgaToWidePalette(dos.Read("AMBEDATA.DAT", $"COL_PALL.{index:000}"))));

		return new()
		{
			{ BuiltinPalette.UI, Load(101) },
			{ BuiltinPalette.Item, Load(106) },
			{ BuiltinPalette.Automap, Load(107) },
			{ BuiltinPalette.Puzzle, Load(110) },
			// the colors of the mouse pointer (MAUSE.ICN): a gray gradient with a black outline
			{ BuiltinPalette.Cursor, Load(102) },
		};
	}

	/// <summary>
	/// Each combat background of the DOS version has its own palette.
	/// </summary>
	private static IGraphic[] LoadDosCombatPalettes(DosGameData dos) => [.. Enumerable.Range(1, ICombatData.CombatBackgroundCount)
		.Select(index => Legacy.PaletteLoader.LoadWidePalette(new DataReader(DosGraphics.VgaToWidePalette(dos.Read("COMBAT.VGA", $"COMBATBG.{index:00}")))))];

	private Asset? GetDosAsset(AssetIdentifier identifier)
	{
		if (!assets.TryGetValue(identifier.Type, out var assetList))
		{
			assetList = [];
			assets.Add(identifier.Type, assetList);
		}

		if (assetList.TryGetValue(identifier.Index, out var asset))
			return asset;

		var data = dosData!.GetAsset(identifier.Type, identifier.Index);

		if (data == null)
			return null;

		asset = new Asset(identifier, new DataReader(data));
		assetList.Add(identifier.Index, asset);

		return asset;
	}

	public ICollection<int> GetAssetKeys(AssetType type)
	{
		if (dosData != null)
			return dosData.HasAssetType(type) ? dosData.GetAssetKeys(type) : GetProgramDataAssetList(type).Keys;

		if (assetContainers.TryGetValue(type, out var container))
			return container.Files.Keys;

		var fileName = FileNameByAssetType(type);

		if (fileName.Length == 0)
			return [];

		if (fileName == programFileNames[Platform])
			return GetProgramDataAssetList(type).Keys;

		var file = fileSystem.GetFile(fileName);

		if (file == null)
			return [];

		container = ReadContainer(fileName, file);
		assetContainers.Add(type, container);

		return container.Files.Keys;
	}

	/// <summary>
	/// The file is read into memory, so it isn't kept open (e.g. the data folder can be deleted then).
	/// </summary>
	private static IFileContainer ReadContainer(string fileName, IReadOnlyFile file)
	{
		using var fileReader = file.Stream.GetReader();

		return new FileReader().ReadFile(fileName, new DataReader(fileReader.ReadToEnd()));
	}

	public virtual IAsset? GetAsset(AssetIdentifier identifier)
	{
		if (translation == null)
			return GetUntranslatedAsset(identifier);

		if (translatedAssets.TryGetValue(identifier, out var translatedAsset))
			return translatedAsset;

		// the words of the dictionary are translated first
		_ = Data;

		var asset = GetUntranslatedAsset(identifier);

		if (asset == null)
			return null;

		translatedAsset = translation.Translate(asset);
		translatedAssets.Add(identifier, translatedAsset);

		return translatedAsset;
	}

	private IAsset? GetUntranslatedAsset(AssetIdentifier identifier)
	{
		if (dosData != null)
			return dosData.HasAssetType(identifier.Type) ? GetDosAsset(identifier) : GetAssetFromProgramData(identifier);

		bool hasAssetList = assets.TryGetValue(identifier.Type, out var assetList);

		if (hasAssetList && assetList!.TryGetValue(identifier.Index, out var asset))
			return asset;

		if (!assetContainers.TryGetValue(identifier.Type, out var container))
		{
			var fileName = FileNameByAssetType(identifier.Type);

			if (fileName.Length == 0)
				return null;

			if (fileName == programFileNames[Platform])
				return GetAssetFromProgramData(identifier);

			var file = fileSystem.GetFile(fileName);

			if (file == null)
				return null;

			container = ReadContainer(fileName, file);
			assetContainers.Add(identifier.Type, container);
		}

		if (!hasAssetList)
		{
			assetList = [];
			assets.Add(identifier.Type, assetList);
		}

		if (!container.Files.TryGetValue(identifier.Index, out var reader))
			return null;

		asset = new Asset(identifier, reader);
		assetList!.Add(identifier.Index, asset);

		return asset;
	}

	protected virtual string FileNameByAssetType(AssetType assetType)
	{
		return assetType switch
		{
			AssetType.Map => "MAP_DATA.AMB",
			AssetType.MapText => "MAPTEXT.AMB",
			AssetType.ItemText => "CODETXT.AMB",
			AssetType.PuzzleText => "PUZZLE.TXT",
			AssetType.PuzzleGraphics => "PUZZLE.ICN",
			AssetType.CombatBackground => "COM_BACK.AMB",
			AssetType.MonsterGraphics => "MON_GFX.AMB",
			AssetType.TacticalIcons => "TACTIC.ICN",
			AssetType.SpellAnimations => "F_T_ANIM.ICN",
			AssetType.Palette => "COL_PALL.AMB",
			AssetType.Graphics80x80 => "PICS80.AMB",
			AssetType.Tileset => "ICON_DAT.AMB",
			AssetType.Savegame => "PARTYDAT.SAV",
			AssetType.LabData => "LAB_DATA.AMB",
			AssetType.LabBlock => "LABBLOCK.AMB",
			AssetType.Background => "BACKGRND.AMB",
            AssetType.MonsterGroup => "MON_DATA.AMB",
            AssetType.Person => "CHARDATA.AMB",
            AssetType.Chest => "CHESTDAT.AMB",
            AssetType.Merchant => "WARESDAT.AMB",
            _ => Platform == LegacyPlatform.Source ? "" : programFileNames[Platform],
		};
	}

	private static bool FindAndGotoText(IDataReader dataReader, int offset, string text)
	{
		return FindAndGotoByteSequence(dataReader, offset, DataReader.Encoding.GetBytes(text));
	}

	private static bool FindAndGotoByteSequence(IDataReader dataReader, int offset, params byte[] sequence)
	{
		if (sequence == null || sequence.Length == 0)
			return false;

		dataReader.Position = offset;

		while (dataReader.Position <= dataReader.Size - sequence.Length)
		{
			while (dataReader.Position < dataReader.Size)
			{
				if (dataReader.ReadByte() != sequence[0])
					continue;

				if (sequence.Length == 1)
				{
					dataReader.Position--;
					return true;
				}

				int secondBytePosition = dataReader.Position;

				for (int i = 1; i < sequence.Length; i++)
				{
					if (dataReader.ReadByte() != sequence[i])
					{
						dataReader.Position = secondBytePosition;
						break;
					}

					if (i == sequence.Length - 1)
					{
						dataReader.Position = secondBytePosition - 1;
						return true;
					}
				}
			}
		}

		return false;
	}

	private static bool FindAtariOffset(EmbeddedDataOffset embeddedDataFile, IDataReader dataReader)
	{
		switch (embeddedDataFile)
		{
			case EmbeddedDataOffset.Version:
				return FindAndGotoText(dataReader, 0x250, "Version");
			case EmbeddedDataOffset.GlyphMappings:
				return FindAndGotoByteSequence(dataReader, 0x700, 0x20, 0xff, 0xff, 0xff);
            case EmbeddedDataOffset.RaceNames:
				if (!FindAndGotoByteSequence(dataReader, 0x28000, 0xff, 0x00, 0x01, 0x00, 0x02))
					return false;
				dataReader.Position++;
				return true;
            case EmbeddedDataOffset.ClassNames:
				return FindAndGotoByteSequence(dataReader, 0x2a000, 0x00, 0x13, 0x00, 0x14, 0x00, 0x15);
			case EmbeddedDataOffset.SpellSchoolNames:
				return FindAndGotoByteSequence(dataReader, 0x2a000, 0x00, 0x38, 0x00, 0x56, 0x00, 0x71);
			case EmbeddedDataOffset.Graphics:
				if (!FindAndGotoText(dataReader, 0x12000, "Illegal window handle"))
					return false;
				while (dataReader.PeekWord() != 0)
					dataReader.Position += 2;
				if (dataReader.PeekDword() == 0x0000_0080)
					dataReader.Position++;
				return dataReader.PeekDword() == 0x0000_8000;
			case EmbeddedDataOffset.TextConversionTab:
                if (!FindAndGotoByteSequence(dataReader, dataReader.Size - 0x4000, 0x01, 0x3b, 0x00, 0x00, 0x00, 0xc2))
					return false;
				dataReader.Position += 6;
				return true;
            case EmbeddedDataOffset.Windows:
				if (!FindAndGotoByteSequence(dataReader, 0x14000, 0x00, 0x0c, 0x00, 0x1d, 0x00, 0x1d))
					return false;
				dataReader.Position -= 0x86;
				return true;
			case EmbeddedDataOffset.Cursors:
				if (!FindAndGotoByteSequence(dataReader, 0x35000, 0x70, 0x00, 0x78, 0x00, 0x5c))
					return false;
				dataReader.Position -= 6;
				return true;
            case EmbeddedDataOffset.UITexts:
                if (!FindAndGotoByteSequence(dataReader, 0x10000, 0x23, 0x21, 0x12, 0x14))
                    return false;
                if (!FindAndGotoByteSequence(dataReader, dataReader.Position + 4 + 30, 0x07, 0x65)) // Two palettes are there, search into end of first
                    return false;
				return FindAndGotoByteSequence(dataReader, dataReader.Position + 32, 0x01, 0x08); // Set ink 8 (01 08) is start of the texts
			case EmbeddedDataOffset.EnterWordLabel:
			{
				int offset = 0x9000;

				while (true)
				{
					if (!FindAndGotoByteSequence(dataReader, offset, 0x01, 0x0f, 0x02, 0x02))
						return false;

					dataReader.Position += 4;
					offset = dataReader.Position;

                    if (!FindAndGotoByteSequence(dataReader, offset, 0x3a, 0x00))
                        return false;

					if (dataReader.Position - offset <= 22)
					{
						dataReader.Position = offset;
						break;
					}

					offset = dataReader.Position + 2;
                }

				return true;
			}
            case EmbeddedDataOffset.Music:
				return FindAndGotoText(dataReader, 0x2a000, "COSO");
			case EmbeddedDataOffset.ShadowTable:
				// The first offsets of the shadow table
				return FindAndGotoByteSequence(dataReader, 0x2a000, 0x00, 0x00, 0x00, 0xc6, 0x01, 0x68, 0x01, 0xe8, 0x02, 0x4a);
			case EmbeddedDataOffset.CombatData:
				// The damage of the first two black magic spells follows an unused entry of 6 bytes.
				if (!FindAndGotoByteSequence(dataReader, 0, 0x00, 0x01, 0x00, 0x02, 0x00, 0x0c, 0x00, 0x02, 0x00, 0x04, 0x00, 0x07))
					return false;
				dataReader.Position -= 6;
				return true;
			case EmbeddedDataOffset.CombatPalette:
				// The palette is followed by 3 colors (12-14) for each background.
				return FindAndGotoByteSequence(dataReader, 0, 0x00, 0x00, 0x05, 0x00, 0x04, 0x44, 0x03, 0x32, 0x01, 0x22, 0x05, 0x52, 0x05, 0x31, 0x04, 0x20);
			case EmbeddedDataOffset.MonsterGraphicPositions:
				// The positions of the monsters (x, y, frame group) of the back row are followed by
				// the other rows and the frame counts of the monster graphics.
				return FindAndGotoByteSequence(dataReader, 0, 0x00, 0x36, 0x00, 0x46, 0x00, 0x00, 0x00, 0x44, 0x00, 0x46, 0x00, 0x00, 0x00, 0x52, 0x00, 0x46);
			case EmbeddedDataOffset.SongNames:
				// The names of the songs for the music spell start with the first song.
				return FindAndGotoText(dataReader, 0, "CITY WALK\0");
			case EmbeddedDataOffset.LoadingScreen:
				// The code which draws the loading screen (128x112 at 96,62): move.w #$60,d0 / move.w #$3e,d1 /
				// move.w #8,d6 / move.w #$70,d7 / lea <graphic>,a0. The reader is placed at the graphic address.
				if (!FindAndGotoByteSequence(dataReader, 0, 0x30, 0x3c, 0x00, 0x60, 0x32, 0x3c, 0x00, 0x3e, 0x3c, 0x3c, 0x00, 0x08,
					0x3e, 0x3c, 0x00, 0x70, 0x41, 0xf9))
					return false;
				dataReader.Position += 18;
				return true;
			case EmbeddedDataOffset.LoadingScreenPalette:
				return FindAndGotoByteSequence(dataReader, 0, 0x00, 0x00, 0x02, 0x23, 0x03, 0x33, 0x02, 0x22, 0x01, 0x11, 0x06, 0x43,
					0x05, 0x32, 0x04, 0x21, 0x03, 0x10, 0x07, 0x63);
			case EmbeddedDataOffset.ItemSparkleCode:
				// The routine which shows the sparkles over an item: ext.w d2 / lsl.w #7,d2 / adda.w d2,a1 / lea <animation>,a3
				if (!FindAndGotoByteSequence(dataReader, 0, 0x48, 0x82, 0xef, 0x4a, 0xd2, 0xc2, 0x47, 0xf9))
					return false;
				dataReader.Position += 8;
				return true;
			case EmbeddedDataOffset.CurseAnimationCode:
				// The routine which shows the destruction of an item: ext.w d3 / lsl.w #7,d3 / adda.w d3,a2 / lea <animation>,a3
				if (!FindAndGotoByteSequence(dataReader, 0, 0x48, 0x83, 0xef, 0x4b, 0xd4, 0xc3, 0x47, 0xf9))
					return false;
				dataReader.Position += 8;
				return true;
			case EmbeddedDataOffset.DamageDigits:
				// The digits 0 and 1 (5 lines of 4 pixels each)
				return FindAndGotoByteSequence(dataReader, 0, 0x60, 0xd0, 0xd0, 0xd0, 0x60, 0x30, 0x70, 0x30, 0x30, 0x30);
			case EmbeddedDataOffset.AltarPuzzle:
				// The text indices and the piece order
				return FindAndGotoByteSequence(dataReader, 0, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0a, 0x0b, 0x0c, 0x0d, 0x0e, 0x0f,
					0x07, 0x02, 0x0b, 0x04, 0x0c, 0x08, 0x01, 0x09, 0x05, 0x0a, 0x03, 0x06);
            default:
				return false;
		}
	}

	private static bool FindAmigaOffset(EmbeddedDataOffset embeddedDataFile, IDataReader dataReader, List<uint> relocTable)
	{
		const int VersionRelocIndex = 0x000001ed;
        const int GlyphMappingRelocIndex = 0x000010bb;
        const int RaceNameRelocIndex = 0x00001697;
        const int ClassNameRelocIndex = 0x0000169c;
        const int SpellSchoolNameRelocIndex = 0x00001d91;
        const int GraphicRelocIndex = 0x00000a15;
        const int PAreaRelocIndex = 0x00000aa9;
        const int WindowRelocIndex = 0x000028b4;
        const int CursorRelocIndex = 0x00002a13;
		const int UITextRelocIndex = 0x00001107;
        const int MusicRelocIndex = 0x000001c8;
        const int AfterEnterWordLabelRelocIndex = 0x00000db8; // Unfortunately it is a PC-based ref, so we use the reloc index of the following function and move back a bit

        switch (embeddedDataFile)
		{
            case EmbeddedDataOffset.Version:
				return FindAndGotoText(dataReader, (int)relocTable[VersionRelocIndex], "Version");
            case EmbeddedDataOffset.GlyphMappings:
                dataReader.Position = (int)relocTable[GlyphMappingRelocIndex] + 2; // skip 0d 00
                return true;
            case EmbeddedDataOffset.RaceNames:
                dataReader.Position = (int)relocTable[RaceNameRelocIndex];
                return true;
            case EmbeddedDataOffset.ClassNames:
                dataReader.Position = (int)relocTable[ClassNameRelocIndex];
                return true;
            case EmbeddedDataOffset.SpellSchoolNames:
                dataReader.Position = (int)relocTable[SpellSchoolNameRelocIndex];
                return true;
            case EmbeddedDataOffset.Graphics:
                dataReader.Position = (int)relocTable[GraphicRelocIndex];
                return true;
            case EmbeddedDataOffset.TextConversionTab:
				// Follows directly after the PArea which has 8 bytes.
                dataReader.Position = (int)relocTable[PAreaRelocIndex] + 8;
                return true;
            case EmbeddedDataOffset.Windows:
                dataReader.Position = (int)relocTable[WindowRelocIndex];
                return true;
            case EmbeddedDataOffset.Cursors:
				dataReader.Position = (int)relocTable[CursorRelocIndex];
				return true;
            case EmbeddedDataOffset.UITexts:
                dataReader.Position = (int)relocTable[UITextRelocIndex];
                return true;
            case EmbeddedDataOffset.Music:
                dataReader.Position = (int)relocTable[MusicRelocIndex];
                return true;
			case EmbeddedDataOffset.EnterWordLabel:
				dataReader.Position = (int)relocTable[AfterEnterWordLabelRelocIndex] - 2; // - 2 as there is at least a 00 byte in between
				// In front of the text there are the bytes 01 0f 02 02
				while (dataReader.PeekByte() != 2)
					dataReader.Position--;
				dataReader.Position++;
				return true;
			case EmbeddedDataOffset.LoadingScreen:
			case EmbeddedDataOffset.LoadingScreenPalette:
			case EmbeddedDataOffset.ItemSparkleCode:
			case EmbeddedDataOffset.CurseAnimationCode:
			case EmbeddedDataOffset.ShadowTable:
			case EmbeddedDataOffset.CombatData:
			case EmbeddedDataOffset.CombatPalette:
			case EmbeddedDataOffset.MonsterGraphicPositions:
			case EmbeddedDataOffset.DamageDigits:
			case EmbeddedDataOffset.SongNames:
			case EmbeddedDataOffset.AltarPuzzle:
				// The code and the data are the same as in the Atari version. The addresses in the
				// text segment are offsets, so they are found like there.
				return FindAtariOffset(embeddedDataFile, dataReader);
            default:
                return false;
        }

        // TODO: Remove later
        // This can be used to search for offsets in the Amiga exe
        // Just comment out the switch above and uncomment this code.
        /*int n = 0;

		foreach (var addr in relocTable)
		{
			if (addr > dataReader.Size - 4)
			{
				n++;
				continue;
			}

            dataReader.Position = (int)addr;

			// Prepare the byte sequence (char literals or hex values) to search for.
			// This is just an example for the version string, adjust as needed.
            if (dataReader.ReadByte() == '[' && 
				dataReader.ReadByte() == 0x20 && 
				dataReader.ReadByte() == 'A' &&
                dataReader.ReadByte() == 'M' &&
                dataReader.ReadByte() == 'B' &&
                dataReader.ReadByte() == 'E')
            {
                // n gives you the reloc index which is used to reference the data.
                // relocTable[n] gives you the actual offset in the text segment.
                Console.WriteLine(n);
            }

			n++;
        }
		
        return false;*/
    }

    private static bool FindSourceOffset(EmbeddedDataOffset embeddedDataFile, IDataReader dataReader)
	{
		return true; // TODO
	}
}
