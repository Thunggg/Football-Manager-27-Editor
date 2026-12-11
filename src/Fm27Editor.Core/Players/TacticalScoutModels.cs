using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fm27Editor.Core.Players;

public enum PitchSide
{
    Left,
    Center,
    Right,
}

public enum PitchLine
{
    Goalkeeper,
    Defence,
    DefensiveMidfield,
    Midfield,
    AttackingMidfield,
    Attack,
}

public enum CellId
{
    GK,
    DL, DCL, DC, DCR, DR,
    WBL, DMCL, DMC, DMCR, WBR,
    ML, MCL, MC, MCR, MR,
    AML, AMCL, AMC, AMCR, AMR,
    STL, ST, STR,
}

public sealed record PitchCellSpec(
    CellId Id,
    string Code,
    int Row,
    int Col,
    PlayerPosition PlayerPosition,
    string PositionGroup,
    PitchSide Side,
    PitchLine Line);

/// <summary>Fixed 3-tier mapping for FM27's 24-cell tactical pitch (6 rows × 5 columns).</summary>
public static class PitchGrid
{
    public static IReadOnlyList<PitchCellSpec> Cells { get; } =
    [
        // Row 0: Attack (top)
        new(CellId.STL, "STL", 0, 1, PlayerPosition.Striker, "Striker", PitchSide.Center, PitchLine.Attack),
        new(CellId.ST,  "ST",  0, 2, PlayerPosition.Striker, "Striker", PitchSide.Center, PitchLine.Attack),
        new(CellId.STR, "STR", 0, 3, PlayerPosition.Striker, "Striker", PitchSide.Center, PitchLine.Attack),

        // Row 1: Attacking Midfield
        new(CellId.AML,  "AML",  1, 0, PlayerPosition.AttackingMidLeft,    "Winger",                    PitchSide.Left,   PitchLine.AttackingMidfield),
        new(CellId.AMCL, "AMCL", 1, 1, PlayerPosition.AttackingMidCentral, "AttackingMidfielderCentral", PitchSide.Center, PitchLine.AttackingMidfield),
        new(CellId.AMC,  "AMC",  1, 2, PlayerPosition.AttackingMidCentral, "AttackingMidfielderCentral", PitchSide.Center, PitchLine.AttackingMidfield),
        new(CellId.AMCR, "AMCR", 1, 3, PlayerPosition.AttackingMidCentral, "AttackingMidfielderCentral", PitchSide.Center, PitchLine.AttackingMidfield),
        new(CellId.AMR,  "AMR",  1, 4, PlayerPosition.AttackingMidRight,   "Winger",                    PitchSide.Right,  PitchLine.AttackingMidfield),

        // Row 2: Midfield
        new(CellId.ML,  "ML",  2, 0, PlayerPosition.MidfielderLeft,    "WideMidfielder",    PitchSide.Left,   PitchLine.Midfield),
        new(CellId.MCL, "MCL", 2, 1, PlayerPosition.MidfielderCentral, "MidfielderCentral", PitchSide.Center, PitchLine.Midfield),
        new(CellId.MC,  "MC",  2, 2, PlayerPosition.MidfielderCentral, "MidfielderCentral", PitchSide.Center, PitchLine.Midfield),
        new(CellId.MCR, "MCR", 2, 3, PlayerPosition.MidfielderCentral, "MidfielderCentral", PitchSide.Center, PitchLine.Midfield),
        new(CellId.MR,  "MR",  2, 4, PlayerPosition.MidfielderRight,   "WideMidfielder",    PitchSide.Right,  PitchLine.Midfield),

        // Row 3: Defensive Midfield / Wing-Backs
        new(CellId.WBL,  "WBL",  3, 0, PlayerPosition.WingBackLeft,        "WingBack",            PitchSide.Left,   PitchLine.DefensiveMidfield),
        new(CellId.DMCL, "DMCL", 3, 1, PlayerPosition.DefensiveMidfielder, "DefensiveMidfielder", PitchSide.Center, PitchLine.DefensiveMidfield),
        new(CellId.DMC,  "DMC",  3, 2, PlayerPosition.DefensiveMidfielder, "DefensiveMidfielder", PitchSide.Center, PitchLine.DefensiveMidfield),
        new(CellId.DMCR, "DMCR", 3, 3, PlayerPosition.DefensiveMidfielder, "DefensiveMidfielder", PitchSide.Center, PitchLine.DefensiveMidfield),
        new(CellId.WBR,  "WBR",  3, 4, PlayerPosition.WingBackRight,       "WingBack",            PitchSide.Right,  PitchLine.DefensiveMidfield),

        // Row 4: Defence
        new(CellId.DL,  "DL",  4, 0, PlayerPosition.DefenderLeft,    "FullBack",        PitchSide.Left,   PitchLine.Defence),
        new(CellId.DCL, "DCL", 4, 1, PlayerPosition.DefenderCentral, "DefenderCentral", PitchSide.Center, PitchLine.Defence),
        new(CellId.DC,  "DC",  4, 2, PlayerPosition.DefenderCentral, "DefenderCentral", PitchSide.Center, PitchLine.Defence),
        new(CellId.DCR, "DCR", 4, 3, PlayerPosition.DefenderCentral, "DefenderCentral", PitchSide.Center, PitchLine.Defence),
        new(CellId.DR,  "DR",  4, 4, PlayerPosition.DefenderRight,   "FullBack",        PitchSide.Right,  PitchLine.Defence),

        // Row 5: Goalkeeper (bottom)
        new(CellId.GK, "GK", 5, 2, PlayerPosition.Goalkeeper, "Goalkeeper", PitchSide.Center, PitchLine.Goalkeeper),
    ];

    static readonly PitchCellSpec[] ById = BuildById();
    static readonly PitchCellSpec?[,] GridLookup = BuildGridLookup();

    public static PitchCellSpec Get(CellId id) => ById[(int)id];

    public static PitchCellSpec? TryAt(int row, int col) =>
        (uint)row < 6 && (uint)col < 5 ? GridLookup[row, col] : null;

    static PitchCellSpec[] BuildById()
    {
        var arr = new PitchCellSpec[24];
        foreach (var cell in Cells)
            arr[(int)cell.Id] = cell;
        return arr;
    }

    static PitchCellSpec?[,] BuildGridLookup()
    {
        var map = new PitchCellSpec?[6, 5];
        foreach (var cell in Cells)
            map[cell.Row, cell.Col] = cell;
        return map;
    }
}

// --- Team Instructions (2-phase FM27) ---

public enum PassingDirectness { MuchShorter, Shorter, Standard, MoreDirect, MuchMoreDirect }
public enum TempoSetting { MuchLower, Lower, Standard, Higher, MuchHigher }
public enum CreativeFreedom { BeMoreDisciplined, Default, BeMoreExpressive }
public enum GkDistribution { Default, ShortRollOut, LongKicks }
public enum WhenPossessionWon { Default, Counter, HoldShape }
public enum FocusPlay { None, ThroughMiddle, DownFlanks }
public enum AttackingWidth { FairlyNarrow, Narrow, Standard, Wide, FairlyWide }
public enum FlankSupport { None, Overlap, Underlap }
public enum CrossingStyle { Default, LowCrosses, WhippedCrosses, FloatedCrosses }

public enum LineOfEngagement { HighPress, MidBlock, LowBlock }
public enum WhenPossessionLost { Default, CounterPress, Regroup }
public enum DefensiveLineHeight { MuchLower, Lower, Standard, Higher, MuchHigher }
public enum TriggerPressIntensity { MuchLessOften, LessOften, Standard, MoreOften, MuchMoreOften }
public enum DefensiveLineStep { Default, StepUpMore, DropOffMore }
public enum PressingTrap { None, TrapOutside, TrapInside }
public enum TacklingInstruction { Default, GetStuckIn, StayOnFeet }

public sealed class TeamInstructionsConfig
{
    // In Possession — 1. Passing Style & Tempo
    public PassingDirectness PassingDirectness { get; set; } = PassingDirectness.Standard;
    public TempoSetting Tempo { get; set; } = TempoSetting.Standard;
    public CreativeFreedom CreativeFreedom { get; set; } = CreativeFreedom.Default;

    // In Possession — 2. Build-Up & Transition Attack
    public bool PlayOutOfDefence { get; set; }
    public GkDistribution GkDistribution { get; set; } = GkDistribution.Default;
    public WhenPossessionWon WhenPossessionWon { get; set; } = WhenPossessionWon.Default;
    public FocusPlay FocusPlay { get; set; } = FocusPlay.None;

    // In Possession — 3. Chance Creation & Final Third
    public AttackingWidth AttackingWidth { get; set; } = AttackingWidth.Standard;
    public bool PassIntoSpace { get; set; }
    public bool DribbleMore { get; set; }
    public FlankSupport FlankSupport { get; set; } = FlankSupport.None;
    public CrossingStyle CrossingStyle { get; set; } = CrossingStyle.Default;
    public bool WorkBallIntoBox { get; set; }

    // Out of Possession — 1. Line of Engagement & Transition Defence
    public LineOfEngagement LineOfEngagement { get; set; } = LineOfEngagement.MidBlock;
    public WhenPossessionLost WhenPossessionLost { get; set; } = WhenPossessionLost.Default;
    public bool PreventShortGkDistribution { get; set; }

    // Out of Possession — 2. Pressing Intensity & Defensive Line
    public DefensiveLineHeight DefensiveLine { get; set; } = DefensiveLineHeight.Standard;
    public TriggerPressIntensity TriggerPress { get; set; } = TriggerPressIntensity.Standard;
    public DefensiveLineStep DefensiveLineStep { get; set; } = DefensiveLineStep.Default;

    // Out of Possession — 3. Pressing Trap & Tackling
    public PressingTrap PressingTrap { get; set; } = PressingTrap.None;
    public TacklingInstruction Tackling { get; set; } = TacklingInstruction.Default;

    public TeamInstructionsConfig Clone() => (TeamInstructionsConfig)MemberwiseClone();

    /// <summary>
    /// Reads the 6 tactical understanding areas from live FM27 RAM for <paramref name="teamAddress"/>
    /// and updates the corresponding Team Instructions while leaving unmapped TIs untouched.
    /// </summary>
    public bool ImportFromActiveTactic(TeamTacticalUnderstanding reader, ulong teamAddress)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (!reader.IsSupported || teamAddress == 0) return false;
        var tactics = reader.TacticOptions(teamAddress);
        if (tactics is null || tactics.Count == 0) return false;
        return ImportFromTacticOptions(tactics[0]);
    }

    /// <summary>
    /// Applies the 6 decoded option values from <see cref="TeamTacticalUnderstanding.OptionsOf"/>:
    /// [passing, buildUp, chance, shape, line, press]. Unmapped TIs keep their current values.
    /// </summary>
    public bool ImportFromTacticOptions(IReadOnlyList<int> options)
    {
        if (options is null || options.Count < TeamTacticalUnderstanding.Areas) return false;

        int passing = options[0];
        PassingDirectness = passing switch
        {
            <= 5 => PassingDirectness.MuchShorter,
            <= 8 => PassingDirectness.Shorter,
            <= 12 => PassingDirectness.Standard,
            <= 15 => PassingDirectness.MoreDirect,
            _ => PassingDirectness.MuchMoreDirect,
        };

        int buildUp = options[1];
        Tempo = buildUp switch
        {
            <= 5 => TempoSetting.MuchLower,
            <= 8 => TempoSetting.Lower,
            <= 12 => TempoSetting.Standard,
            <= 15 => TempoSetting.Higher,
            _ => TempoSetting.MuchHigher,
        };

        int chance = options[2];
        CreativeFreedom = chance switch
        {
            <= 5 => CreativeFreedom.BeMoreDisciplined,
            >= 15 => CreativeFreedom.BeMoreExpressive,
            _ => CreativeFreedom.Default,
        };

        int shape = options[3];
        AttackingWidth = shape switch
        {
            <= 5 => AttackingWidth.FairlyNarrow,
            <= 8 => AttackingWidth.Narrow,
            <= 12 => AttackingWidth.Standard,
            <= 15 => AttackingWidth.Wide,
            _ => AttackingWidth.FairlyWide,
        };

        int line = options[4];
        LineOfEngagement = line switch
        {
            <= 6 => LineOfEngagement.LowBlock,
            <= 13 => LineOfEngagement.MidBlock,
            _ => LineOfEngagement.HighPress,
        };
        DefensiveLine = line switch
        {
            <= 5 => DefensiveLineHeight.MuchLower,
            <= 8 => DefensiveLineHeight.Lower,
            <= 12 => DefensiveLineHeight.Standard,
            <= 15 => DefensiveLineHeight.Higher,
            _ => DefensiveLineHeight.MuchHigher,
        };

        int press = options[5];
        TriggerPress = press switch
        {
            <= 5 => TriggerPressIntensity.MuchLessOften,
            <= 8 => TriggerPressIntensity.LessOften,
            <= 12 => TriggerPressIntensity.Standard,
            <= 15 => TriggerPressIntensity.MoreOften,
            _ => TriggerPressIntensity.MuchMoreOften,
        };

        return true;
    }
}

// --- Player Instructions ---

[Flags]
public enum IpPlayerInstruction : uint
{
    None = 0,
    TakeMoreRisks = 1 << 0,
    ShorterPassing = 1 << 1,
    MoreDirectPasses = 1 << 2,
    DribbleMore = 1 << 3,
    DribbleLess = 1 << 4,
    ShootMoreOften = 1 << 5,
    ShootLessOften = 1 << 6,
    GetFurtherForward = 1 << 7,
    HoldPosition = 1 << 8,
    RoamFromPosition = 1 << 9,
    MoveIntoChannels = 1 << 10,
    StayWider = 1 << 11,
    CutInsideWithBall = 1 << 12,
    CrossMoreOften = 1 << 13,
}

[Flags]
public enum OopPlayerInstruction : uint
{
    None = 0,
    TackleHarder = 1 << 0,
    EaseOffTackles = 1 << 1,
    MarkTighter = 1 << 2,
    TriggerPressMore = 1 << 3,
    TriggerPressLess = 1 << 4,
    CloseDownMore = 1 << 5,
}

public sealed class TacticalSlotConfig
{
    public int SlotNumber { get; set; }
    public CellId IpCell { get; set; }
    public string IpRoleCode { get; set; } = "";
    public IpPlayerInstruction IpPlayerInstructions { get; set; }
    public CellId OopCell { get; set; }
    public string OopRoleCode { get; set; } = "";
    public OopPlayerInstruction OopPlayerInstructions { get; set; }

    public TacticalSlotConfig Clone() => new()
    {
        SlotNumber = SlotNumber,
        IpCell = IpCell,
        IpRoleCode = IpRoleCode,
        IpPlayerInstructions = IpPlayerInstructions,
        OopCell = OopCell,
        OopRoleCode = OopRoleCode,
        OopPlayerInstructions = OopPlayerInstructions,
    };
}

public sealed class TacticalFormationConfig
{
    public const int SlotCount = 11;

    public string Name { get; set; } = "Custom";
    public List<TacticalSlotConfig> Slots { get; set; } = [];
    public TeamInstructionsConfig TeamInstructions { get; set; } = new();
    public float IpWeight { get; set; } = 0.50f;
    public bool AllowPositionRetraining { get; set; }
    public bool IncludeTraits { get; set; } = true;
    public bool IncludeHiddenAndPersonality { get; set; } = true;

    public TacticalFormationConfig Clone() => new()
    {
        Name = Name,
        Slots = Slots.Select(s => s.Clone()).ToList(),
        TeamInstructions = TeamInstructions.Clone(),
        IpWeight = IpWeight,
        AllowPositionRetraining = AllowPositionRetraining,
        IncludeTraits = IncludeTraits,
        IncludeHiddenAndPersonality = IncludeHiddenAndPersonality,
    };

    /// <summary>Copies every slot's IP cell to OOP cell and resolves a valid OOP role for the new position group if needed.</summary>
    public void SyncOopFromIp(PhaseRoleRatings? catalog = null)
    {
        catalog ??= PhaseRoleRatings.Bundled;
        foreach (var slot in Slots)
        {
            slot.OopCell = slot.IpCell;
            var spec = PitchGrid.Get(slot.OopCell);
            if (catalog.Find(spec.PositionGroup, PossessionPhase.OutOfPossession, slot.OopRoleCode) is null)
            {
                var fallback = catalog.ByGroup(spec.PositionGroup, PossessionPhase.OutOfPossession);
                if (fallback.Count > 0)
                    slot.OopRoleCode = fallback[0].Id;
            }
        }
    }

    /// <summary>Moves <paramref name="slotIndex"/> (0..10) to <paramref name="targetCell"/> in <paramref name="phase"/>, swapping if occupied.</summary>
    public bool MoveOrSwapSlot(int slotIndex, CellId targetCell, PossessionPhase phase, PhaseRoleRatings? catalog = null)
    {
        if ((uint)slotIndex >= (uint)Slots.Count) return false;
        // Slot 1 (#0) is fixed Goalkeeper; outfield slots cannot enter GK.
        if (slotIndex == 0 || targetCell == CellId.GK) return false;

        catalog ??= PhaseRoleRatings.Bundled;
        var slot = Slots[slotIndex];
        CellId currentCell = phase == PossessionPhase.InPossession ? slot.IpCell : slot.OopCell;
        if (currentCell == targetCell) return false;

        int otherIdx = -1;
        for (int i = 1; i < Slots.Count; i++)
        {
            CellId c = phase == PossessionPhase.InPossession ? Slots[i].IpCell : Slots[i].OopCell;
            if (c == targetCell) { otherIdx = i; break; }
        }

        if (otherIdx >= 0)
        {
            var other = Slots[otherIdx];
            SetCellAndEnsureRole(slot, targetCell, phase, catalog);
            SetCellAndEnsureRole(other, currentCell, phase, catalog);
        }
        else
        {
            SetCellAndEnsureRole(slot, targetCell, phase, catalog);
        }
        return true;
    }

    static void SetCellAndEnsureRole(TacticalSlotConfig slot, CellId cell, PossessionPhase phase, PhaseRoleRatings catalog)
    {
        var spec = PitchGrid.Get(cell);
        if (phase == PossessionPhase.InPossession)
        {
            slot.IpCell = cell;
            if (catalog.Find(spec.PositionGroup, PossessionPhase.InPossession, slot.IpRoleCode) is null)
            {
                var roles = catalog.ByGroup(spec.PositionGroup, PossessionPhase.InPossession);
                if (roles.Count > 0) slot.IpRoleCode = roles[0].Id;
            }
        }
        else
        {
            slot.OopCell = cell;
            if (catalog.Find(spec.PositionGroup, PossessionPhase.OutOfPossession, slot.OopRoleCode) is null)
            {
                var roles = catalog.ByGroup(spec.PositionGroup, PossessionPhase.OutOfPossession);
                if (roles.Count > 0) slot.OopRoleCode = roles[0].Id;
            }
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, TacticalFormationJsonContext.Default.TacticalFormationConfig);

    public static TacticalFormationConfig FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var parsed = JsonSerializer.Deserialize(json, TacticalFormationJsonContext.Default.TacticalFormationConfig)
            ?? throw new FormatException("Invalid tactical formation JSON.");
        if (parsed.Slots is null || parsed.Slots.Count != SlotCount)
            throw new FormatException($"Tactical formation must contain exactly {SlotCount} slots.");
        parsed.IpWeight = Math.Clamp(parsed.IpWeight, 0f, 1f);
        parsed.TeamInstructions ??= new TeamInstructionsConfig();
        return parsed;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(TacticalFormationConfig))]
internal partial class TacticalFormationJsonContext : JsonSerializerContext;

public static class TacticalFormationPresets
{
    public const string Preset433To325 = "4-3-3 OOP → 3-2-5 IP";
    public const string Preset442To4231 = "4-4-2 OOP → 4-2-3-1 IP";
    public const string Preset3421 = "3-4-2-1";

    public static IReadOnlyList<string> Names { get; } = [Preset433To325, Preset442To4231, Preset3421];

    public static TacticalFormationConfig Create(string name) => name switch
    {
        Preset433To325 => Create433To325(),
        Preset442To4231 => Create442To4231(),
        Preset3421 => Create3421(),
        _ => Create433To325(),
    };

    public static TacticalFormationConfig Create433To325() => new()
    {
        Name = Preset433To325,
        IpWeight = 0.55f,
        Slots =
        [
            Slot(1,  CellId.GK,   "BallPlayingGoalkeeper",  CellId.GK,   "SweeperKeeper"),
            Slot(2,  CellId.DCL,  "WideCentreBack",         CellId.DL,   "FullBack"),
            Slot(3,  CellId.DC,   "BallPlayingCentreBack",  CellId.DCL,  "StoppingCentreBack"),
            Slot(4,  CellId.DCR,  "WideCentreBack",         CellId.DCR,  "CoveringCentreBack"),
            Slot(5,  CellId.DMCR, "DeepLyingPlaymaker",     CellId.DR,   "PressingFullBack", IpPlayerInstruction.ShorterPassing, OopPlayerInstruction.TriggerPressMore),
            Slot(6,  CellId.DMCL, "BoxToBoxMidfielder",     CellId.DMC,  "ScreeningDefensiveMidfielder", IpPlayerInstruction.HoldPosition, OopPlayerInstruction.MarkTighter),
            Slot(7,  CellId.AMCL, "AdvancedPlaymaker",      CellId.MCL,  "PressingCentralMidfielder", IpPlayerInstruction.TakeMoreRisks | IpPlayerInstruction.MoveIntoChannels, OopPlayerInstruction.TriggerPressMore),
            Slot(8,  CellId.AMCR, "ChannelMidfielder",      CellId.MCR,  "PressingCentralMidfielder", IpPlayerInstruction.GetFurtherForward, OopPlayerInstruction.TriggerPressMore),
            Slot(9,  CellId.AML,  "Winger",                 CellId.AML,  "TrackingWinger", IpPlayerInstruction.StayWider | IpPlayerInstruction.CrossMoreOften, OopPlayerInstruction.CloseDownMore),
            Slot(10, CellId.AMR,  "InsideForward",          CellId.AMR,  "InsideOutletWinger", IpPlayerInstruction.CutInsideWithBall | IpPlayerInstruction.DribbleMore, OopPlayerInstruction.None),
            Slot(11, CellId.ST,   "CentreForward",          CellId.ST,   "TrackingCentreForward", IpPlayerInstruction.MoveIntoChannels, OopPlayerInstruction.TriggerPressMore),
        ],
        TeamInstructions = new TeamInstructionsConfig
        {
            PassingDirectness = PassingDirectness.Shorter,
            Tempo = TempoSetting.Higher,
            CreativeFreedom = CreativeFreedom.BeMoreExpressive,
            PlayOutOfDefence = true,
            GkDistribution = GkDistribution.ShortRollOut,
            WhenPossessionWon = WhenPossessionWon.Counter,
            AttackingWidth = AttackingWidth.Wide,
            PassIntoSpace = true,
            LineOfEngagement = LineOfEngagement.HighPress,
            WhenPossessionLost = WhenPossessionLost.CounterPress,
            PreventShortGkDistribution = true,
            DefensiveLine = DefensiveLineHeight.Higher,
            TriggerPress = TriggerPressIntensity.MoreOften,
            DefensiveLineStep = DefensiveLineStep.StepUpMore,
        },
    };

    public static TacticalFormationConfig Create442To4231() => new()
    {
        Name = Preset442To4231,
        IpWeight = 0.50f,
        Slots =
        [
            Slot(1,  CellId.GK,   "Goalkeeper",             CellId.GK,   "Goalkeeper"),
            Slot(2,  CellId.DL,   "FullBack",               CellId.DL,   "HoldingFullBack"),
            Slot(3,  CellId.DCL,  "CentreBack",             CellId.DCL,  "StoppingCentreBack"),
            Slot(4,  CellId.DCR,  "BallPlayingCentreBack",  CellId.DCR,  "CoveringCentreBack"),
            Slot(5,  CellId.DR,   "WingBack",               CellId.DR,   "FullBack", IpPlayerInstruction.GetFurtherForward | IpPlayerInstruction.CrossMoreOften),
            Slot(6,  CellId.DMCL, "DeepLyingPlaymaker",     CellId.MCL,  "ScreeningCentralMidfielder", IpPlayerInstruction.HoldPosition | IpPlayerInstruction.TakeMoreRisks),
            Slot(7,  CellId.DMCR, "BoxToBoxMidfielder",     CellId.MCR,  "PressingCentralMidfielder", oopPi: OopPlayerInstruction.TriggerPressMore),
            Slot(8,  CellId.AML,  "InsideForward",          CellId.ML,   "TrackingWideMidfielder", IpPlayerInstruction.CutInsideWithBall),
            Slot(9,  CellId.AMC,  "AdvancedPlaymaker",      CellId.STL,  "TrackingCentreForward", IpPlayerInstruction.RoamFromPosition | IpPlayerInstruction.TakeMoreRisks),
            Slot(10, CellId.AMR,  "Winger",                 CellId.MR,   "TrackingWideMidfielder", IpPlayerInstruction.StayWider),
            Slot(11, CellId.ST,   "CentreForward",          CellId.STR,  "SplittingOutletCentreForward"),
        ],
        TeamInstructions = new TeamInstructionsConfig
        {
            PassingDirectness = PassingDirectness.Standard,
            Tempo = TempoSetting.Standard,
            PlayOutOfDefence = true,
            WhenPossessionWon = WhenPossessionWon.Counter,
            FlankSupport = FlankSupport.Overlap,
            LineOfEngagement = LineOfEngagement.MidBlock,
            WhenPossessionLost = WhenPossessionLost.Regroup,
            DefensiveLine = DefensiveLineHeight.Standard,
            TriggerPress = TriggerPressIntensity.Standard,
        },
    };

    public static TacticalFormationConfig Create3421() => new()
    {
        Name = Preset3421,
        IpWeight = 0.50f,
        Slots =
        [
            Slot(1,  CellId.GK,   "BallPlayingGoalkeeper",  CellId.GK,   "SweeperKeeper"),
            Slot(2,  CellId.DCL,  "WideCentreBack",         CellId.DCL,  "CoveringWideCentreBack"),
            Slot(3,  CellId.DC,   "CentreBack",             CellId.DC,   "StoppingCentreBack"),
            Slot(4,  CellId.DCR,  "WideCentreBack",         CellId.DCR,  "CoveringWideCentreBack"),
            Slot(5,  CellId.WBL,  "AdvancedWingBack",       CellId.WBL,  "PressingWingBack", IpPlayerInstruction.GetFurtherForward | IpPlayerInstruction.StayWider),
            Slot(6,  CellId.WBR,  "WingBack",               CellId.WBR,  "HoldingWingBack", IpPlayerInstruction.CrossMoreOften),
            Slot(7,  CellId.MCL,  "MidfieldPlaymaker",      CellId.DMCL, "ScreeningDefensiveMidfielder", IpPlayerInstruction.ShorterPassing),
            Slot(8,  CellId.MCR,  "ChannelMidfielder",      CellId.DMCR, "PressingDefensiveMidfielder", IpPlayerInstruction.MoveIntoChannels),
            Slot(9,  CellId.AMCL, "SecondStriker",          CellId.AMCL, "TrackingAttackingMidfielder", IpPlayerInstruction.MoveIntoChannels | IpPlayerInstruction.DribbleMore),
            Slot(10, CellId.AMCR, "AdvancedPlaymaker",      CellId.AMCR, "TrackingAttackingMidfielder", IpPlayerInstruction.TakeMoreRisks | IpPlayerInstruction.RoamFromPosition),
            Slot(11, CellId.ST,   "DeepLyingForward",       CellId.ST,   "CentralOutletCentreForward"),
        ],
        TeamInstructions = new TeamInstructionsConfig
        {
            PassingDirectness = PassingDirectness.Shorter,
            Tempo = TempoSetting.Higher,
            PlayOutOfDefence = true,
            FocusPlay = FocusPlay.DownFlanks,
            AttackingWidth = AttackingWidth.FairlyWide,
            LineOfEngagement = LineOfEngagement.MidBlock,
            WhenPossessionLost = WhenPossessionLost.CounterPress,
            DefensiveLine = DefensiveLineHeight.Higher,
            TriggerPress = TriggerPressIntensity.MoreOften,
            PressingTrap = PressingTrap.TrapOutside,
        },
    };

    static TacticalSlotConfig Slot(
        int number,
        CellId ipCell,
        string ipRole,
        CellId oopCell,
        string oopRole,
        IpPlayerInstruction ipPi = IpPlayerInstruction.None,
        OopPlayerInstruction oopPi = OopPlayerInstruction.None) => new()
    {
        SlotNumber = number,
        IpCell = ipCell,
        IpRoleCode = ipRole,
        IpPlayerInstructions = ipPi,
        OopCell = oopCell,
        OopRoleCode = oopRole,
        OopPlayerInstructions = oopPi,
    };
}
