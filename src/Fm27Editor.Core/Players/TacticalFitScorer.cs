using System.Numerics;
using System.Runtime.CompilerServices;

namespace Fm27Editor.Core.Players;

public readonly record struct CompiledAttrWeight(byte AttrIndex, float Weight, bool LowerIsBetter);

public enum FootPreference
{
    Any,
    NaturalFlank,
    Inverted,
}

public sealed class CompiledSlotProfile
{
    public required int SlotIndex { get; init; }
    public required int SlotNumber { get; init; }
    public required PitchCellSpec IpCell { get; init; }
    public required PitchCellSpec OopCell { get; init; }
    public required bool IsGoalkeeperSlot { get; init; }
    public required CompiledAttrWeight[] IpWeights { get; init; }
    public required float IpTotalWeight { get; init; }
    public required CompiledAttrWeight[] OopWeights { get; init; }
    public required float OopTotalWeight { get; init; }
    public required FootPreference IpFootPreference { get; init; }
    public required ulong GoodTraitsMask { get; init; }
    public required ulong BadTraitsMask { get; init; }
    public required bool CheckTacklingRisk { get; init; }
    public required float HighIntensityFactor { get; init; }
    public required bool PressureSensitive { get; init; }
    public required float IpWeight { get; init; }
    public required bool AllowPositionRetraining { get; init; }
    public required bool IncludeTraits { get; init; }
    public required bool IncludeHiddenAndPersonality { get; init; }
}

public static class TacticalFitScorer
{
    public const float KeyRoleWeight = 3.0f;
    public const float PreferableRoleWeight = 2.0f;
    public const float AvoidRoleWeight = 1.5f;

    // Exact bit indices from PreferredMoves.cs / PreferredMovesLabels.cs (0..60).
    internal static class TraitBit
    {
        public const int RunsWithBallDownLeft = 0;
        public const int RunsWithBallDownRight = 1;
        public const int GetsIntoOppositionArea = 3;
        public const int MovesIntoChannels = 4;
        public const int GetsForwardWheneverPossible = 5;
        public const int PlaysShortSimplePasses = 6;
        public const int TriesKillerBallsOften = 7;
        public const int ShootsFromDistance = 8;
        public const int LikesToTryToBeatOffsideTrap = 13;
        public const int MarksOpponentTightly = 15;
        public const int PlaysWithBackToGoal = 18;
        public const int ComesDeepToGetBall = 19;
        public const int PlaysOneTwos = 20;
        public const int DictatesTempo = 22;
        public const int PlaysNoThroughBalls = 25;
        public const int StopsPlay = 26;
        public const int DwellsOnBall = 30;
        public const int ArrivesLateInOpponentsArea = 31;
        public const int TriesToPlayWayOutOfTrouble = 32;
        public const int StaysBackAtAllTimes = 33;
        public const int DivesIntoTackles = 37;
        public const int DoesNotDiveIntoTackles = 38;
        public const int CutsInside = 39;
        public const int HugsLine = 40;
        public const int TriesLongRangePasses = 43;
        public const int LikesToBeatManRepeatedly = 46;
        public const int RunsWithBallOften = 51;
        public const int RunsWithBallRarely = 52;
        public const int StaticTargetMan = 54;
        public const int RefrainsFromTakingLongShots = 56;
        public const int CutsInsideFromLeftWing = 57;
        public const int CutsInsideFromRightWing = 58;
        public const int CrossesEarly = 59;
        public const int BringsBallOutOfDefence = 60;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Mask(int bit) => 1UL << bit;
    }

    static readonly int AttrCount = Enum.GetValues<PlayerAttribute>().Length;

    public static CompiledSlotProfile CompileSlot(
        TacticalFormationConfig config,
        int slotIndex,
        PhaseRoleRatings? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        if ((uint)slotIndex >= (uint)config.Slots.Count)
            throw new ArgumentOutOfRangeException(nameof(slotIndex));

        catalog ??= PhaseRoleRatings.Bundled;
        var slot = config.Slots[slotIndex];
        var ti = config.TeamInstructions ?? new TeamInstructionsConfig();
        var ipCell = PitchGrid.Get(slot.IpCell);
        var oopCell = PitchGrid.Get(slot.OopCell);

        var ipRole = ResolveRole(catalog, ipCell.PositionGroup, PossessionPhase.InPossession, slot.IpRoleCode);
        var oopRole = ResolveRole(catalog, oopCell.PositionGroup, PossessionPhase.OutOfPossession, slot.OopRoleCode);

        var (ipWeights, ipTotal) = CompilePhaseWeights(
            ipRole,
            w => ApplyIpAdjustments(w, ti, ipCell, slot.IpPlayerInstructions));

        var (oopWeights, oopTotal) = CompilePhaseWeights(
            oopRole,
            w => ApplyOopAdjustments(w, ti, oopCell, slot.OopPlayerInstructions));

        var (goodMask, badMask) = CompileTraitMasks(ti, ipCell, oopCell, slot, ipRole?.Id);

        bool checkTacklingRisk = ti.Tackling == TacklingInstruction.GetStuckIn
            || (slot.OopPlayerInstructions & OopPlayerInstruction.TackleHarder) != 0;

        int intensityCount = 0;
        if (ti.WhenPossessionLost == WhenPossessionLost.CounterPress) intensityCount++;
        if (ti.Tempo >= TempoSetting.Higher) intensityCount++;
        if (ti.TriggerPress >= TriggerPressIntensity.MoreOften) intensityCount++;
        float highIntensityFactor = intensityCount switch
        {
            0 => 0f,
            1 => 0.65f,
            _ => 1.0f,
        };

        bool pressureSensitive = ti.PlayOutOfDefence
            || ti.LineOfEngagement == LineOfEngagement.HighPress
            || ti.WhenPossessionLost == WhenPossessionLost.CounterPress
            || ti.CreativeFreedom == CreativeFreedom.BeMoreExpressive;

        return new CompiledSlotProfile
        {
            SlotIndex = slotIndex,
            SlotNumber = slot.SlotNumber,
            IpCell = ipCell,
            OopCell = oopCell,
            IsGoalkeeperSlot = ipCell.PlayerPosition == PlayerPosition.Goalkeeper || oopCell.PlayerPosition == PlayerPosition.Goalkeeper,
            IpWeights = ipWeights,
            IpTotalWeight = ipTotal,
            OopWeights = oopWeights,
            OopTotalWeight = oopTotal,
            IpFootPreference = ResolveFootPreference(ipCell, ipRole?.Id, slot.IpPlayerInstructions),
            GoodTraitsMask = goodMask,
            BadTraitsMask = badMask,
            CheckTacklingRisk = checkTacklingRisk,
            HighIntensityFactor = highIntensityFactor,
            PressureSensitive = pressureSensitive,
            IpWeight = Math.Clamp(config.IpWeight, 0f, 1f),
            AllowPositionRetraining = config.AllowPositionRetraining,
            IncludeTraits = config.IncludeTraits,
            IncludeHiddenAndPersonality = config.IncludeHiddenAndPersonality,
        };
    }

    public static CompiledSlotProfile[] CompileAllSlots(TacticalFormationConfig config, PhaseRoleRatings? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        catalog ??= PhaseRoleRatings.Bundled;
        var compiled = new CompiledSlotProfile[config.Slots.Count];
        for (int i = 0; i < config.Slots.Count; i++)
            compiled[i] = CompileSlot(config, i, catalog);
        return compiled;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsGoalkeeper(PlayerRecord player) =>
        player.Positions.Length > (int)PlayerPosition.Goalkeeper
        && player.Positions[(int)PlayerPosition.Goalkeeper] >= 15;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static bool TryScore(
        CompiledSlotProfile slot,
        PlayerRecord player,
        out float totalFit,
        out float ipFit,
        out float oopFit,
        out float traitDelta,
        out float hiddenDelta,
        out ulong matchedGoodTraits,
        out ulong matchedBadTraits)
    {
        bool playerIsGk = IsGoalkeeper(player);
        if (slot.IsGoalkeeperSlot != playerIsGk)
        {
            totalFit = ipFit = oopFit = traitDelta = hiddenDelta = 0f;
            matchedGoodTraits = matchedBadTraits = 0UL;
            return false;
        }

        byte[] raw = player.RawAttributes;
        byte[] positions = player.Positions;
        byte[] personality = player.Personality;
        if (raw.Length < AttrCount)
        {
            totalFit = ipFit = oopFit = traitDelta = hiddenDelta = 0f;
            matchedGoodTraits = matchedBadTraits = 0UL;
            return false;
        }

        float rawIp = EvaluatePhaseRaw(raw, slot.IpWeights, slot.IpTotalWeight);
        float rawOop = EvaluatePhaseRaw(raw, slot.OopWeights, slot.OopTotalWeight);

        int famIp = (uint)slot.IpCell.PlayerPosition < (uint)positions.Length ? positions[(int)slot.IpCell.PlayerPosition] : 1;
        int famOop = (uint)slot.OopCell.PlayerPosition < (uint)positions.Length ? positions[(int)slot.OopCell.PlayerPosition] : 1;
        int versatility = raw[(int)PlayerAttribute.Versatility];

        float ipMult = 1.0f;
        float oopMult = 1.0f;
        float dualPosBonus = 0f;

        if (!slot.AllowPositionRetraining)
        {
            ipMult = FamiliarityMultiplier(famIp);
            oopMult = FamiliarityMultiplier(famOop);

            if (slot.IncludeHiddenAndPersonality && versatility > 0)
            {
                float reliefScale = (versatility / 100f) * 0.25f;
                if (ipMult < 1.0f) ipMult += reliefScale * (1.0f - ipMult);
                if (oopMult < 1.0f) oopMult += reliefScale * (1.0f - oopMult);
            }

            if (slot.IpCell.PlayerPosition != slot.OopCell.PlayerPosition && famIp >= 15 && famOop >= 15)
                dualPosBonus = 1.5f;
        }
        else if (slot.IncludeHiddenAndPersonality && versatility > 0 && (famIp < 15 || famOop < 15))
        {
            dualPosBonus = Math.Clamp((versatility - 50f) / 50f * 1.5f, -1.5f, 1.5f);
        }

        float footBonus = ComputeFootBonus(raw, slot.IpCell.Side, slot.IpFootPreference);

        ipFit = Math.Clamp(rawIp * ipMult + footBonus, 0f, 100f);
        oopFit = Math.Clamp(rawOop * oopMult, 0f, 100f);

        float baseFit = slot.IpWeight * ipFit + (1.0f - slot.IpWeight) * oopFit + dualPosBonus;

        traitDelta = 0f;
        matchedGoodTraits = 0UL;
        matchedBadTraits = 0UL;
        if (slot.IncludeTraits && player.PreferredMoveBits is { } moveBits)
        {
            matchedGoodTraits = moveBits & slot.GoodTraitsMask;
            matchedBadTraits = moveBits & slot.BadTraitsMask;
            int goodCount = BitOperations.PopCount(matchedGoodTraits);
            int badCount = BitOperations.PopCount(matchedBadTraits);
            traitDelta = Math.Clamp(goodCount * 1.25f - badCount * 1.50f, -5.0f, 5.0f);
        }

        hiddenDelta = slot.IncludeHiddenAndPersonality
            ? ComputeHiddenAndPersonalityDelta(raw, personality, slot)
            : 0f;

        totalFit = Math.Clamp(baseFit + traitDelta + hiddenDelta, 0f, 100f);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float EvaluatePhaseRaw(byte[] raw, CompiledAttrWeight[] weights, float totalWeight)
    {
        if (totalWeight <= 0f || weights.Length == 0) return 0f;
        float sum = 0f;
        for (int i = 0; i < weights.Length; i++)
        {
            var w = weights[i];
            float val = raw[w.AttrIndex];
            if (w.LowerIsBetter) val = 100f - val;
            sum += w.Weight * val;
        }
        return sum / totalWeight;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float FamiliarityMultiplier(int fam) => fam switch
    {
        >= 18 => 1.00f,
        >= 15 => 0.97f,
        >= 12 => 0.91f,
        >= 9  => 0.82f,
        >= 5  => 0.70f,
        _     => 0.55f,
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float ComputeFootBonus(byte[] raw, PitchSide side, FootPreference pref)
    {
        if (pref == FootPreference.Any || side == PitchSide.Center) return 0f;

        int left = raw[(int)PlayerAttribute.LeftFoot];
        int right = raw[(int)PlayerAttribute.RightFoot];
        if (left == 0 && right == 0) return 0f;

        bool wantsLeft = (side == PitchSide.Left && pref == FootPreference.NaturalFlank)
            || (side == PitchSide.Right && pref == FootPreference.Inverted);

        int preferred = wantsLeft ? left : right;
        int other = wantsLeft ? right : left;

        if (preferred >= 70 && other >= 70) return 1.5f;
        if (preferred >= 75) return 1.5f;
        if (preferred >= 55) return 0f;
        if (preferred <= 0) return 0f;
        return Math.Clamp(-(55f - preferred) / 55f * 4.0f, -4.0f, 2.0f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float ComputeHiddenAndPersonalityDelta(byte[] raw, byte[] personality, CompiledSlotProfile slot)
    {
        float delta = 0f;

        int consistency = raw[(int)PlayerAttribute.Consistency];
        if (consistency > 0)
        {
            if (consistency >= 70) delta += (consistency - 70f) / 30f * 1.0f;
            else if (consistency < 45) delta -= (45f - consistency) / 45f * 1.2f;
        }

        int importantMatches = raw[(int)PlayerAttribute.ImportantMatches];
        if (importantMatches > 0)
        {
            if (importantMatches >= 70) delta += (importantMatches - 70f) / 30f * 0.8f;
            else if (importantMatches < 40) delta -= (40f - importantMatches) / 40f * 0.8f;
        }

        int dirtiness = raw[(int)PlayerAttribute.Dirtiness];
        int temperament = (int)PersonalityAttribute.Temperament < personality.Length
            ? personality[(int)PersonalityAttribute.Temperament]
            : 0;

        if (slot.CheckTacklingRisk)
        {
            if (dirtiness > 55) delta -= (dirtiness - 55f) / 45f * 2.0f;
            if (temperament is > 0 and < 10) delta -= (10f - temperament) / 9f * 1.5f;
        }
        else if (dirtiness >= 80)
        {
            delta -= 0.4f;
        }

        int injuryProneness = raw[(int)PlayerAttribute.InjuryProneness];
        int naturalFitness = raw[(int)PlayerAttribute.NaturalFitness];
        if (slot.HighIntensityFactor > 0f)
        {
            if (injuryProneness > 55)
                delta -= (injuryProneness - 55f) / 45f * 2.0f * slot.HighIntensityFactor;
            if (naturalFitness >= 70)
                delta += (naturalFitness - 70f) / 30f * 0.7f * slot.HighIntensityFactor;
        }
        else if (injuryProneness >= 80)
        {
            delta -= 0.4f;
        }

        if (slot.PressureSensitive)
        {
            int pressure = (int)PersonalityAttribute.Pressure < personality.Length
                ? personality[(int)PersonalityAttribute.Pressure]
                : 0;
            if (pressure >= 14) delta += (pressure - 13f) / 7f * 0.8f;
            else if (pressure is > 0 and < 8) delta -= (8f - pressure) / 7f * 1.0f;
        }

        return Math.Clamp(delta, -5.0f, 3.0f);
    }

    static PhaseRole? ResolveRole(PhaseRoleRatings catalog, string positionGroup, PossessionPhase phase, string? roleId)
    {
        if (catalog.Find(positionGroup, phase, roleId) is { } exact) return exact;
        var available = catalog.ByGroup(positionGroup, phase);
        return available.Count > 0 ? available[0] : null;
    }

    static (CompiledAttrWeight[] Weights, float TotalWeight) CompilePhaseWeights(
        PhaseRole? role,
        Action<float[]> applyTacticalModifiers)
    {
        var normal = new float[AttrCount];
        var avoid = new float[AttrCount];

        if (role is not null)
        {
            foreach (var attr in role.Attributes)
            {
                int idx = (int)attr.Attribute;
                if (attr.LowerIsBetter) avoid[idx] += AvoidRoleWeight;
                else normal[idx] += attr.Key ? KeyRoleWeight : PreferableRoleWeight;
            }
        }

        applyTacticalModifiers(normal);

        var list = new List<CompiledAttrWeight>(24);
        float total = 0f;
        for (int i = 0; i < AttrCount; i++)
        {
            if (normal[i] > 0f)
            {
                float net = normal[i] - avoid[i] * 0.5f;
                if (net > 0.05f)
                {
                    list.Add(new((byte)i, net, false));
                    total += net;
                }
            }
            else if (avoid[i] > 0f)
            {
                list.Add(new((byte)i, avoid[i], true));
                total += avoid[i];
            }
        }

        return (list.ToArray(), total);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Add(float[] w, PlayerAttribute attr, float amount) => w[(int)attr] += amount;

    static void ApplyIpAdjustments(float[] w, TeamInstructionsConfig ti, PitchCellSpec cell, IpPlayerInstruction pi)
    {
        bool isGk = cell.Line == PitchLine.Goalkeeper;
        bool isFlank = cell.Side is PitchSide.Left or PitchSide.Right;
        bool isCenter = cell.Side == PitchSide.Center;
        bool isBackOrDm = cell.Line is PitchLine.Goalkeeper or PitchLine.Defence or PitchLine.DefensiveMidfield;
        bool isMidOrAm = cell.Line is PitchLine.DefensiveMidfield or PitchLine.Midfield or PitchLine.AttackingMidfield;
        bool isAttacker = cell.Line is PitchLine.AttackingMidfield or PitchLine.Attack;

        // 1. Passing Style & Tempo
        if (!isGk)
        {
            if (ti.PassingDirectness is PassingDirectness.MuchShorter or PassingDirectness.Shorter)
            {
                float s = ti.PassingDirectness == PassingDirectness.MuchShorter ? 1.2f : 0.7f;
                if (cell.Line is PitchLine.Defence or PitchLine.DefensiveMidfield or PitchLine.Midfield) s *= 1.15f;
                Add(w, PlayerAttribute.Passing, s);
                Add(w, PlayerAttribute.FirstTouch, s * 0.9f);
                Add(w, PlayerAttribute.Composure, s * 0.8f);
                Add(w, PlayerAttribute.Decisions, s * 0.7f);
            }
            else if (ti.PassingDirectness is PassingDirectness.MoreDirect or PassingDirectness.MuchMoreDirect)
            {
                float s = ti.PassingDirectness == PassingDirectness.MuchMoreDirect ? 1.2f : 0.7f;
                if (isMidOrAm)
                {
                    Add(w, PlayerAttribute.Passing, s);
                    Add(w, PlayerAttribute.Vision, s * 1.1f);
                    Add(w, PlayerAttribute.Technique, s * 0.8f);
                }
                if (isAttacker)
                {
                    Add(w, PlayerAttribute.OffTheBall, s);
                    Add(w, PlayerAttribute.Pace, s * 0.9f);
                }
            }

            if (ti.Tempo is TempoSetting.Higher or TempoSetting.MuchHigher)
            {
                float s = ti.Tempo == TempoSetting.MuchHigher ? 1.2f : 0.7f;
                Add(w, PlayerAttribute.Anticipation, s * 0.9f);
                Add(w, PlayerAttribute.Decisions, s * 0.9f);
                Add(w, PlayerAttribute.FirstTouch, s * 0.85f);
                Add(w, PlayerAttribute.Stamina, s * 0.8f);
                Add(w, PlayerAttribute.WorkRate, s * 0.75f);
            }
            else if (ti.Tempo is TempoSetting.Lower or TempoSetting.MuchLower)
            {
                float s = ti.Tempo == TempoSetting.MuchLower ? 1.2f : 0.7f;
                Add(w, PlayerAttribute.Composure, s);
                Add(w, PlayerAttribute.Decisions, s * 0.9f);
                Add(w, PlayerAttribute.Vision, s * 0.85f);
                Add(w, PlayerAttribute.Passing, s * 0.85f);
            }

            if (ti.CreativeFreedom == CreativeFreedom.BeMoreExpressive && cell.Line >= PitchLine.Midfield)
            {
                Add(w, PlayerAttribute.Flair, 1.1f);
                Add(w, PlayerAttribute.Vision, 0.9f);
                Add(w, PlayerAttribute.Decisions, 0.8f);
            }
            else if (ti.CreativeFreedom == CreativeFreedom.BeMoreDisciplined)
            {
                Add(w, PlayerAttribute.Teamwork, 1.0f);
                Add(w, PlayerAttribute.Concentration, 0.9f);
                Add(w, PlayerAttribute.Positioning, 0.8f);
            }
        }

        // 2. Build-Up & Transition Attack
        if (ti.PlayOutOfDefence && isBackOrDm)
        {
            Add(w, PlayerAttribute.Passing, 1.4f);
            Add(w, PlayerAttribute.Composure, 1.3f);
            Add(w, PlayerAttribute.FirstTouch, 1.2f);
            Add(w, PlayerAttribute.Decisions, 1.0f);
            Add(w, PlayerAttribute.Vision, 0.8f);
        }

        if (ti.GkDistribution == GkDistribution.ShortRollOut && isGk)
        {
            Add(w, PlayerAttribute.Passing, 1.3f);
            Add(w, PlayerAttribute.Throwing, 1.3f);
            Add(w, PlayerAttribute.Kicking, 1.0f);
            Add(w, PlayerAttribute.Composure, 1.1f);
            Add(w, PlayerAttribute.FirstTouch, 1.0f);
        }
        else if (ti.GkDistribution == GkDistribution.LongKicks)
        {
            if (isGk)
            {
                Add(w, PlayerAttribute.Kicking, 1.4f);
                Add(w, PlayerAttribute.Vision, 1.0f);
            }
            else if (cell.Line == PitchLine.Attack)
            {
                Add(w, PlayerAttribute.JumpingReach, 1.3f);
                Add(w, PlayerAttribute.Heading, 1.1f);
                Add(w, PlayerAttribute.Strength, 1.1f);
            }
        }

        if (!isGk)
        {
            if (ti.WhenPossessionWon == WhenPossessionWon.Counter && (cell.Line >= PitchLine.Midfield || isFlank))
            {
                Add(w, PlayerAttribute.Pace, 1.1f);
                Add(w, PlayerAttribute.Acceleration, 1.1f);
                Add(w, PlayerAttribute.OffTheBall, 1.0f);
                Add(w, PlayerAttribute.Decisions, 0.85f);
                Add(w, PlayerAttribute.Passing, 0.85f);
            }
            else if (ti.WhenPossessionWon == WhenPossessionWon.HoldShape && cell.Line <= PitchLine.Midfield)
            {
                Add(w, PlayerAttribute.Composure, 1.0f);
                Add(w, PlayerAttribute.Passing, 0.9f);
                Add(w, PlayerAttribute.FirstTouch, 0.9f);
                Add(w, PlayerAttribute.Decisions, 0.8f);
            }

            if (ti.FocusPlay == FocusPlay.ThroughMiddle && isCenter)
            {
                Add(w, PlayerAttribute.Passing, 1.1f);
                Add(w, PlayerAttribute.Vision, 1.1f);
                Add(w, PlayerAttribute.FirstTouch, 0.9f);
                Add(w, PlayerAttribute.Decisions, 0.85f);
            }
            else if (ti.FocusPlay == FocusPlay.DownFlanks && isFlank)
            {
                Add(w, PlayerAttribute.Crossing, 1.2f);
                Add(w, PlayerAttribute.Pace, 1.1f);
                Add(w, PlayerAttribute.Dribbling, 1.0f);
                Add(w, PlayerAttribute.Stamina, 0.9f);
            }

            // 3. Chance Creation & Final Third
            if (ti.AttackingWidth is AttackingWidth.Wide or AttackingWidth.FairlyWide)
            {
                float s = ti.AttackingWidth == AttackingWidth.FairlyWide ? 1.1f : 0.7f;
                if (isFlank)
                {
                    Add(w, PlayerAttribute.Crossing, s);
                    Add(w, PlayerAttribute.Dribbling, s * 0.9f);
                    Add(w, PlayerAttribute.Pace, s * 0.9f);
                    Add(w, PlayerAttribute.Stamina, s * 0.8f);
                }
                else if (cell.Line is PitchLine.DefensiveMidfield or PitchLine.Midfield)
                {
                    Add(w, PlayerAttribute.Passing, s * 0.75f);
                    Add(w, PlayerAttribute.Vision, s * 0.75f);
                }
            }
            else if (ti.AttackingWidth is AttackingWidth.Narrow or AttackingWidth.FairlyNarrow && isCenter)
            {
                float s = ti.AttackingWidth == AttackingWidth.FairlyNarrow ? 1.1f : 0.7f;
                Add(w, PlayerAttribute.Passing, s * 0.9f);
                Add(w, PlayerAttribute.FirstTouch, s * 0.9f);
                Add(w, PlayerAttribute.Decisions, s * 0.8f);
                Add(w, PlayerAttribute.Vision, s * 0.8f);
                Add(w, PlayerAttribute.OffTheBall, s * 0.75f);
            }

            if (ti.PassIntoSpace)
            {
                if (isAttacker)
                {
                    Add(w, PlayerAttribute.Pace, 1.1f);
                    Add(w, PlayerAttribute.Acceleration, 1.0f);
                    Add(w, PlayerAttribute.OffTheBall, 1.1f);
                }
                if (isMidOrAm)
                {
                    Add(w, PlayerAttribute.Vision, 1.1f);
                    Add(w, PlayerAttribute.Passing, 1.0f);
                }
            }

            if (ti.DribbleMore && (isAttacker || isFlank))
            {
                Add(w, PlayerAttribute.Dribbling, 1.2f);
                Add(w, PlayerAttribute.Agility, 0.9f);
                Add(w, PlayerAttribute.Balance, 0.85f);
                Add(w, PlayerAttribute.Flair, 0.85f);
                Add(w, PlayerAttribute.Acceleration, 0.9f);
            }

            if (ti.FlankSupport == FlankSupport.Overlap && isFlank && cell.Line is PitchLine.Defence or PitchLine.DefensiveMidfield)
            {
                Add(w, PlayerAttribute.Stamina, 1.3f);
                Add(w, PlayerAttribute.WorkRate, 1.1f);
                Add(w, PlayerAttribute.Pace, 1.1f);
                Add(w, PlayerAttribute.Crossing, 1.3f);
            }
            else if (ti.FlankSupport == FlankSupport.Underlap && (cell.Line is PitchLine.Midfield or PitchLine.AttackingMidfield || (isFlank && cell.Line is PitchLine.Defence or PitchLine.DefensiveMidfield)))
            {
                Add(w, PlayerAttribute.OffTheBall, 1.0f);
                Add(w, PlayerAttribute.Decisions, 0.95f);
                Add(w, PlayerAttribute.Passing, 0.95f);
                Add(w, PlayerAttribute.Dribbling, 0.85f);
            }

            if (ti.CrossingStyle != CrossingStyle.Default)
            {
                if (isFlank)
                    Add(w, PlayerAttribute.Crossing, 1.4f);
                if (cell.Line == PitchLine.Attack)
                {
                    if (ti.CrossingStyle is CrossingStyle.LowCrosses or CrossingStyle.WhippedCrosses)
                    {
                        Add(w, PlayerAttribute.Anticipation, 1.2f);
                        Add(w, PlayerAttribute.OffTheBall, 1.2f);
                    }
                    else if (ti.CrossingStyle == CrossingStyle.FloatedCrosses)
                    {
                        Add(w, PlayerAttribute.JumpingReach, 1.4f);
                        Add(w, PlayerAttribute.Heading, 1.3f);
                        Add(w, PlayerAttribute.Strength, 1.1f);
                    }
                }
            }

            if (ti.WorkBallIntoBox && cell.Line >= PitchLine.Midfield)
            {
                Add(w, PlayerAttribute.Decisions, 1.1f);
                Add(w, PlayerAttribute.Composure, 1.1f);
                Add(w, PlayerAttribute.FirstTouch, 1.0f);
                Add(w, PlayerAttribute.Passing, 1.0f);
                Add(w, PlayerAttribute.Teamwork, 0.9f);
            }
        }

        // Player Instructions (IP)
        if (pi == IpPlayerInstruction.None) return;
        if ((pi & IpPlayerInstruction.TakeMoreRisks) != 0)
        {
            Add(w, PlayerAttribute.Vision, 1.3f);
            Add(w, PlayerAttribute.Passing, 1.2f);
            Add(w, PlayerAttribute.Flair, 0.8f);
            Add(w, PlayerAttribute.Decisions, 0.8f);
        }
        if ((pi & IpPlayerInstruction.ShorterPassing) != 0)
        {
            Add(w, PlayerAttribute.Passing, 1.0f);
            Add(w, PlayerAttribute.FirstTouch, 1.0f);
            Add(w, PlayerAttribute.Composure, 0.8f);
        }
        if ((pi & IpPlayerInstruction.MoreDirectPasses) != 0)
        {
            Add(w, PlayerAttribute.Passing, 1.1f);
            Add(w, PlayerAttribute.Vision, 1.1f);
            Add(w, PlayerAttribute.Technique, 0.8f);
        }
        if ((pi & IpPlayerInstruction.DribbleMore) != 0)
        {
            Add(w, PlayerAttribute.Dribbling, 1.2f);
            Add(w, PlayerAttribute.Agility, 0.9f);
            Add(w, PlayerAttribute.Balance, 0.9f);
            Add(w, PlayerAttribute.Acceleration, 0.8f);
        }
        if ((pi & IpPlayerInstruction.DribbleLess) != 0)
        {
            Add(w, PlayerAttribute.Passing, 0.9f);
            Add(w, PlayerAttribute.Decisions, 0.9f);
            Add(w, PlayerAttribute.Teamwork, 0.8f);
        }
        if ((pi & IpPlayerInstruction.ShootMoreOften) != 0)
        {
            Add(w, PlayerAttribute.Finishing, 1.0f);
            Add(w, PlayerAttribute.LongShots, 1.1f);
            Add(w, PlayerAttribute.Technique, 0.7f);
            Add(w, PlayerAttribute.Composure, 0.7f);
        }
        if ((pi & IpPlayerInstruction.ShootLessOften) != 0)
        {
            Add(w, PlayerAttribute.Passing, 0.9f);
            Add(w, PlayerAttribute.Vision, 0.9f);
            Add(w, PlayerAttribute.Teamwork, 0.9f);
        }
        if ((pi & IpPlayerInstruction.GetFurtherForward) != 0)
        {
            Add(w, PlayerAttribute.OffTheBall, 1.2f);
            Add(w, PlayerAttribute.Pace, 0.9f);
            Add(w, PlayerAttribute.Acceleration, 0.9f);
            Add(w, PlayerAttribute.Stamina, 0.8f);
        }
        if ((pi & IpPlayerInstruction.HoldPosition) != 0)
        {
            Add(w, PlayerAttribute.Positioning, 1.1f);
            Add(w, PlayerAttribute.Concentration, 1.0f);
            Add(w, PlayerAttribute.Decisions, 0.8f);
        }
        if ((pi & IpPlayerInstruction.RoamFromPosition) != 0)
        {
            Add(w, PlayerAttribute.OffTheBall, 1.1f);
            Add(w, PlayerAttribute.Decisions, 1.0f);
            Add(w, PlayerAttribute.Flair, 0.9f);
            Add(w, PlayerAttribute.Vision, 0.8f);
        }
        if ((pi & IpPlayerInstruction.MoveIntoChannels) != 0)
        {
            Add(w, PlayerAttribute.OffTheBall, 1.2f);
            Add(w, PlayerAttribute.Anticipation, 0.9f);
            Add(w, PlayerAttribute.Acceleration, 0.9f);
            Add(w, PlayerAttribute.Dribbling, 0.7f);
        }
        if ((pi & IpPlayerInstruction.StayWider) != 0)
        {
            Add(w, PlayerAttribute.Crossing, 1.1f);
            Add(w, PlayerAttribute.Pace, 0.9f);
            Add(w, PlayerAttribute.Dribbling, 0.8f);
        }
        if ((pi & IpPlayerInstruction.CutInsideWithBall) != 0)
        {
            Add(w, PlayerAttribute.Dribbling, 1.1f);
            Add(w, PlayerAttribute.Finishing, 0.9f);
            Add(w, PlayerAttribute.Technique, 0.8f);
            Add(w, PlayerAttribute.Agility, 0.8f);
        }
        if ((pi & IpPlayerInstruction.CrossMoreOften) != 0)
        {
            Add(w, PlayerAttribute.Crossing, 1.4f);
            Add(w, PlayerAttribute.Technique, 0.8f);
            Add(w, PlayerAttribute.Vision, 0.7f);
        }
    }

    static void ApplyOopAdjustments(float[] w, TeamInstructionsConfig ti, PitchCellSpec cell, OopPlayerInstruction pi)
    {
        bool isGk = cell.Line == PitchLine.Goalkeeper;
        bool isFlank = cell.Side is PitchSide.Left or PitchSide.Right;
        bool isCenter = cell.Side == PitchSide.Center;

        // 1. Line of Engagement & Transition Defence
        if (!isGk)
        {
            if (ti.LineOfEngagement == LineOfEngagement.HighPress && cell.Line >= PitchLine.Midfield)
            {
                Add(w, PlayerAttribute.WorkRate, 1.1f);
                Add(w, PlayerAttribute.Stamina, 1.0f);
                Add(w, PlayerAttribute.Acceleration, 0.95f);
                Add(w, PlayerAttribute.Anticipation, 0.9f);
                Add(w, PlayerAttribute.Aggression, 0.8f);
            }
            else if (ti.LineOfEngagement == LineOfEngagement.LowBlock && cell.Line is PitchLine.Defence or PitchLine.DefensiveMidfield or PitchLine.Midfield)
            {
                Add(w, PlayerAttribute.Positioning, 1.1f);
                Add(w, PlayerAttribute.Concentration, 1.0f);
                Add(w, PlayerAttribute.Marking, 0.95f);
                Add(w, PlayerAttribute.Tackling, 0.9f);
                Add(w, PlayerAttribute.Strength, 0.8f);
            }

            if (ti.WhenPossessionLost == WhenPossessionLost.CounterPress)
            {
                Add(w, PlayerAttribute.WorkRate, 1.1f);
                Add(w, PlayerAttribute.Stamina, 1.0f);
                Add(w, PlayerAttribute.Acceleration, 0.95f);
                Add(w, PlayerAttribute.Aggression, 0.85f);
                Add(w, PlayerAttribute.Anticipation, 0.9f);
                Add(w, PlayerAttribute.Teamwork, 0.85f);
            }
            else if (ti.WhenPossessionLost == WhenPossessionLost.Regroup)
            {
                Add(w, PlayerAttribute.Positioning, 1.0f);
                Add(w, PlayerAttribute.Concentration, 0.9f);
                Add(w, PlayerAttribute.Decisions, 0.85f);
            }

            if (ti.PreventShortGkDistribution && cell.Line is PitchLine.Attack or PitchLine.AttackingMidfield)
            {
                Add(w, PlayerAttribute.WorkRate, 1.3f);
                Add(w, PlayerAttribute.Acceleration, 1.1f);
                Add(w, PlayerAttribute.Anticipation, 1.1f);
                Add(w, PlayerAttribute.Stamina, 1.0f);
            }
        }

        // 2. Pressing Intensity & Defensive Line
        if (ti.DefensiveLine is DefensiveLineHeight.Higher or DefensiveLineHeight.MuchHigher)
        {
            float s = ti.DefensiveLine == DefensiveLineHeight.MuchHigher ? 1.5f : 0.9f;
            if (isGk)
            {
                Add(w, PlayerAttribute.RushingOut, s * 1.1f);
                Add(w, PlayerAttribute.OneOnOnes, s);
                Add(w, PlayerAttribute.Acceleration, s * 0.9f);
            }
            else if (cell.Line == PitchLine.Defence)
            {
                Add(w, PlayerAttribute.Pace, s * 1.15f);
                Add(w, PlayerAttribute.Acceleration, s * 1.1f);
                Add(w, PlayerAttribute.Anticipation, s * 0.95f);
            }
            else if (cell.Line == PitchLine.DefensiveMidfield)
            {
                Add(w, PlayerAttribute.Pace, s * 0.55f);
                Add(w, PlayerAttribute.Acceleration, s * 0.55f);
                Add(w, PlayerAttribute.Anticipation, s * 0.5f);
            }
        }
        else if (ti.DefensiveLine is DefensiveLineHeight.Lower or DefensiveLineHeight.MuchLower)
        {
            float s = ti.DefensiveLine == DefensiveLineHeight.MuchLower ? 1.5f : 0.9f;
            if (isGk)
            {
                Add(w, PlayerAttribute.CommandOfArea, s);
                Add(w, PlayerAttribute.Handling, s * 0.9f);
                Add(w, PlayerAttribute.Positioning, s * 0.9f);
            }
            else if (cell.Line == PitchLine.Defence)
            {
                Add(w, PlayerAttribute.Positioning, s * 1.1f);
                Add(w, PlayerAttribute.Heading, s);
                Add(w, PlayerAttribute.Concentration, s * 0.95f);
                Add(w, PlayerAttribute.Strength, s * 0.9f);
                Add(w, PlayerAttribute.JumpingReach, s);
            }
        }

        if (!isGk)
        {
            if (ti.TriggerPress is TriggerPressIntensity.MoreOften or TriggerPressIntensity.MuchMoreOften)
            {
                float s = ti.TriggerPress == TriggerPressIntensity.MuchMoreOften ? 1.2f : 0.7f;
                Add(w, PlayerAttribute.WorkRate, s);
                Add(w, PlayerAttribute.Stamina, s * 0.9f);
                Add(w, PlayerAttribute.Acceleration, s * 0.85f);
                Add(w, PlayerAttribute.Aggression, s * 0.75f);
                Add(w, PlayerAttribute.Anticipation, s * 0.85f);
            }
            else if (ti.TriggerPress is TriggerPressIntensity.LessOften or TriggerPressIntensity.MuchLessOften)
            {
                float s = ti.TriggerPress == TriggerPressIntensity.MuchLessOften ? 1.2f : 0.7f;
                Add(w, PlayerAttribute.Positioning, s);
                Add(w, PlayerAttribute.Concentration, s * 0.9f);
                Add(w, PlayerAttribute.Decisions, s * 0.8f);
            }

            if (ti.DefensiveLineStep == DefensiveLineStep.StepUpMore && cell.Line == PitchLine.Defence)
            {
                Add(w, PlayerAttribute.Anticipation, 1.0f);
                Add(w, PlayerAttribute.Concentration, 0.9f);
                Add(w, PlayerAttribute.Pace, 0.85f);
                Add(w, PlayerAttribute.Positioning, 0.85f);
            }
            else if (ti.DefensiveLineStep == DefensiveLineStep.DropOffMore && cell.Line == PitchLine.Defence)
            {
                Add(w, PlayerAttribute.Positioning, 1.0f);
                Add(w, PlayerAttribute.Composure, 0.85f);
                Add(w, PlayerAttribute.Heading, 0.85f);
                Add(w, PlayerAttribute.Strength, 0.85f);
            }

            // 3. Pressing Trap & Tackling
            if (ti.PressingTrap == PressingTrap.TrapOutside && isFlank)
            {
                Add(w, PlayerAttribute.Tackling, 1.0f);
                Add(w, PlayerAttribute.Marking, 0.95f);
                Add(w, PlayerAttribute.Positioning, 0.9f);
                Add(w, PlayerAttribute.WorkRate, 0.85f);
            }
            else if (ti.PressingTrap == PressingTrap.TrapInside && isCenter && cell.Line is PitchLine.DefensiveMidfield or PitchLine.Midfield)
            {
                Add(w, PlayerAttribute.Tackling, 1.0f);
                Add(w, PlayerAttribute.Anticipation, 0.95f);
                Add(w, PlayerAttribute.Positioning, 0.95f);
                Add(w, PlayerAttribute.WorkRate, 0.85f);
            }

            if (ti.Tackling == TacklingInstruction.GetStuckIn)
            {
                Add(w, PlayerAttribute.Tackling, 1.1f);
                Add(w, PlayerAttribute.Bravery, 0.95f);
                Add(w, PlayerAttribute.Aggression, 0.95f);
            }
            else if (ti.Tackling == TacklingInstruction.StayOnFeet)
            {
                Add(w, PlayerAttribute.Positioning, 1.0f);
                Add(w, PlayerAttribute.Decisions, 0.9f);
                Add(w, PlayerAttribute.Concentration, 0.9f);
            }
        }

        // Player Instructions (OOP)
        if (pi == OopPlayerInstruction.None) return;
        if ((pi & OopPlayerInstruction.TackleHarder) != 0)
        {
            Add(w, PlayerAttribute.Tackling, 1.2f);
            Add(w, PlayerAttribute.Bravery, 1.0f);
            Add(w, PlayerAttribute.Aggression, 1.0f);
        }
        if ((pi & OopPlayerInstruction.EaseOffTackles) != 0)
        {
            Add(w, PlayerAttribute.Positioning, 1.1f);
            Add(w, PlayerAttribute.Concentration, 1.0f);
            Add(w, PlayerAttribute.Decisions, 0.8f);
        }
        if ((pi & OopPlayerInstruction.MarkTighter) != 0)
        {
            Add(w, PlayerAttribute.Marking, 1.3f);
            Add(w, PlayerAttribute.Concentration, 0.9f);
            Add(w, PlayerAttribute.Strength, 0.8f);
            Add(w, PlayerAttribute.Anticipation, 0.8f);
        }
        if ((pi & OopPlayerInstruction.TriggerPressMore) != 0)
        {
            Add(w, PlayerAttribute.WorkRate, 1.2f);
            Add(w, PlayerAttribute.Stamina, 1.0f);
            Add(w, PlayerAttribute.Acceleration, 0.9f);
            Add(w, PlayerAttribute.Aggression, 0.8f);
        }
        if ((pi & OopPlayerInstruction.TriggerPressLess) != 0)
        {
            Add(w, PlayerAttribute.Positioning, 1.0f);
            Add(w, PlayerAttribute.Concentration, 0.9f);
            Add(w, PlayerAttribute.Decisions, 0.8f);
        }
        if ((pi & OopPlayerInstruction.CloseDownMore) != 0)
        {
            Add(w, PlayerAttribute.WorkRate, 1.1f);
            Add(w, PlayerAttribute.Acceleration, 1.0f);
            Add(w, PlayerAttribute.Anticipation, 0.9f);
            Add(w, PlayerAttribute.Agility, 0.7f);
        }
    }

    static FootPreference ResolveFootPreference(PitchCellSpec ipCell, string? ipRoleId, IpPlayerInstruction ipPi)
    {
        if (ipCell.Side == PitchSide.Center) return FootPreference.Any;
        if ((ipPi & IpPlayerInstruction.CutInsideWithBall) != 0) return FootPreference.Inverted;
        if ((ipPi & IpPlayerInstruction.StayWider) != 0) return FootPreference.NaturalFlank;

        return ipRoleId switch
        {
            "InsideForward" or "InsideWinger" or "InsideFullBack" or "InsideWingBack"
                or "PlaymakingWinger" or "PlaymakingWingBack" or "WideForward" => FootPreference.Inverted,
            "Winger" or "WingBack" or "AdvancedWingBack" or "FullBack" or "WideMidfielder" => FootPreference.NaturalFlank,
            _ => FootPreference.Any,
        };
    }

    static (ulong Good, ulong Bad) CompileTraitMasks(
        TeamInstructionsConfig ti,
        PitchCellSpec ipCell,
        PitchCellSpec oopCell,
        TacticalSlotConfig slot,
        string? ipRoleId)
    {
        ulong good = 0, bad = 0;
        if (ipCell.Line == PitchLine.Goalkeeper) return (0UL, 0UL);

        var ipPi = slot.IpPlayerInstructions;
        var oopPi = slot.OopPlayerInstructions;

        if (ti.Tempo >= TempoSetting.Higher || ti.WhenPossessionWon == WhenPossessionWon.Counter)
        {
            good |= TraitBit.Mask(TraitBit.PlaysOneTwos);
            if (ipCell.Line >= PitchLine.AttackingMidfield)
                good |= TraitBit.Mask(TraitBit.LikesToTryToBeatOffsideTrap);
            bad |= TraitBit.Mask(TraitBit.DwellsOnBall) | TraitBit.Mask(TraitBit.StopsPlay);
        }

        if (ti.PassingDirectness <= PassingDirectness.Shorter || (ipPi & IpPlayerInstruction.ShorterPassing) != 0)
        {
            good |= TraitBit.Mask(TraitBit.PlaysShortSimplePasses);
            if (ti.PassingDirectness == PassingDirectness.MuchShorter || (ipPi & IpPlayerInstruction.ShorterPassing) != 0)
                bad |= TraitBit.Mask(TraitBit.TriesLongRangePasses);
        }

        if (ti.PassingDirectness >= PassingDirectness.MoreDirect || ti.PassIntoSpace
            || (ipPi & (IpPlayerInstruction.TakeMoreRisks | IpPlayerInstruction.MoreDirectPasses)) != 0)
        {
            good |= TraitBit.Mask(TraitBit.TriesKillerBallsOften);
            if (ti.PassingDirectness >= PassingDirectness.MoreDirect || (ipPi & IpPlayerInstruction.MoreDirectPasses) != 0)
                good |= TraitBit.Mask(TraitBit.TriesLongRangePasses);
            bad |= TraitBit.Mask(TraitBit.PlaysNoThroughBalls);
        }

        if (ti.PlayOutOfDefence && ipCell.Line is PitchLine.Defence or PitchLine.DefensiveMidfield)
        {
            good |= TraitBit.Mask(TraitBit.PlaysShortSimplePasses)
                | TraitBit.Mask(TraitBit.BringsBallOutOfDefence)
                | TraitBit.Mask(TraitBit.TriesToPlayWayOutOfTrouble);
        }

        if (ti.WorkBallIntoBox || (ipPi & IpPlayerInstruction.ShootLessOften) != 0)
        {
            good |= TraitBit.Mask(TraitBit.RefrainsFromTakingLongShots) | TraitBit.Mask(TraitBit.PlaysOneTwos);
            bad |= TraitBit.Mask(TraitBit.ShootsFromDistance);
        }
        else if ((ipPi & IpPlayerInstruction.ShootMoreOften) != 0)
        {
            good |= TraitBit.Mask(TraitBit.ShootsFromDistance);
            bad |= TraitBit.Mask(TraitBit.RefrainsFromTakingLongShots);
        }

        if (ti.DribbleMore || (ipPi & IpPlayerInstruction.DribbleMore) != 0)
        {
            good |= TraitBit.Mask(TraitBit.RunsWithBallOften) | TraitBit.Mask(TraitBit.LikesToBeatManRepeatedly);
            bad |= TraitBit.Mask(TraitBit.RunsWithBallRarely);
        }
        else if ((ipPi & IpPlayerInstruction.DribbleLess) != 0)
        {
            good |= TraitBit.Mask(TraitBit.RunsWithBallRarely);
            bad |= TraitBit.Mask(TraitBit.RunsWithBallOften) | TraitBit.Mask(TraitBit.DwellsOnBall);
        }

        if ((ipPi & IpPlayerInstruction.GetFurtherForward) != 0)
        {
            good |= TraitBit.Mask(TraitBit.GetsForwardWheneverPossible)
                | TraitBit.Mask(TraitBit.GetsIntoOppositionArea)
                | TraitBit.Mask(TraitBit.ArrivesLateInOpponentsArea);
            bad |= TraitBit.Mask(TraitBit.StaysBackAtAllTimes);
        }
        else if ((ipPi & IpPlayerInstruction.HoldPosition) != 0)
        {
            good |= TraitBit.Mask(TraitBit.StaysBackAtAllTimes);
            bad |= TraitBit.Mask(TraitBit.GetsForwardWheneverPossible);
        }

        if ((ipPi & IpPlayerInstruction.MoveIntoChannels) != 0)
            good |= TraitBit.Mask(TraitBit.MovesIntoChannels);

        if ((ipPi & IpPlayerInstruction.StayWider) != 0 || (ti.FocusPlay == FocusPlay.DownFlanks && ipCell.Side != PitchSide.Center))
        {
            good |= TraitBit.Mask(TraitBit.HugsLine);
            if (ipCell.Side == PitchSide.Left) good |= TraitBit.Mask(TraitBit.RunsWithBallDownLeft);
            else if (ipCell.Side == PitchSide.Right) good |= TraitBit.Mask(TraitBit.RunsWithBallDownRight);
            if ((ipPi & IpPlayerInstruction.StayWider) != 0)
                bad |= TraitBit.Mask(TraitBit.CutsInside);
        }

        if ((ipPi & IpPlayerInstruction.CutInsideWithBall) != 0
            || ipRoleId is "InsideForward" or "InsideWinger" or "WideForward")
        {
            good |= TraitBit.Mask(TraitBit.CutsInside);
            if (ipCell.Side == PitchSide.Left) good |= TraitBit.Mask(TraitBit.CutsInsideFromLeftWing);
            else if (ipCell.Side == PitchSide.Right) good |= TraitBit.Mask(TraitBit.CutsInsideFromRightWing);
            bad |= TraitBit.Mask(TraitBit.HugsLine);
        }

        if ((ipPi & IpPlayerInstruction.CrossMoreOften) != 0)
            good |= TraitBit.Mask(TraitBit.CrossesEarly);

        if ((oopPi & OopPlayerInstruction.MarkTighter) != 0)
            good |= TraitBit.Mask(TraitBit.MarksOpponentTightly);

        if (ti.Tackling == TacklingInstruction.GetStuckIn || (oopPi & OopPlayerInstruction.TackleHarder) != 0)
        {
            good |= TraitBit.Mask(TraitBit.DivesIntoTackles);
            bad |= TraitBit.Mask(TraitBit.DoesNotDiveIntoTackles);
        }
        else if (ti.Tackling == TacklingInstruction.StayOnFeet || (oopPi & OopPlayerInstruction.EaseOffTackles) != 0)
        {
            good |= TraitBit.Mask(TraitBit.DoesNotDiveIntoTackles);
            bad |= TraitBit.Mask(TraitBit.DivesIntoTackles);
        }

        switch (ipRoleId)
        {
            case "TargetForward":
                good |= TraitBit.Mask(TraitBit.PlaysWithBackToGoal) | TraitBit.Mask(TraitBit.StaticTargetMan);
                break;
            case "DeepLyingForward" or "FalseNine":
                good |= TraitBit.Mask(TraitBit.ComesDeepToGetBall);
                break;
            case "Poacher":
                good |= TraitBit.Mask(TraitBit.LikesToTryToBeatOffsideTrap) | TraitBit.Mask(TraitBit.GetsIntoOppositionArea);
                break;
            case "DeepLyingPlaymaker" or "MidfieldPlaymaker" or "AdvancedPlaymaker":
                good |= TraitBit.Mask(TraitBit.DictatesTempo) | TraitBit.Mask(TraitBit.TriesKillerBallsOften);
                break;
        }

        // Never put the same trait in both Good and Bad masks.
        ulong overlap = good & bad;
        good &= ~overlap;
        bad &= ~overlap;
        return (good, bad);
    }
}
