using System.Diagnostics;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class TacticalScoutTests
{
    static readonly int AttrCount = Enum.GetValues<PlayerAttribute>().Length;
    static readonly int PosCount = Enum.GetValues<PlayerPosition>().Length;
    static readonly int PersCount = Enum.GetValues<PersonalityAttribute>().Length;

    static PlayerRecord MakePlayer(
        int id,
        string name,
        byte uniformAttrRaw = 60,
        PlayerPosition naturalPos = PlayerPosition.MidfielderCentral,
        short ca = 140,
        short pa = 160,
        int? wage = 25_000,
        DateOnly? expires = null,
        ulong? clubAddr = 0x9000,
        string? clubName = "Test FC",
        ulong? preferredMoves = null,
        Action<byte[], byte[], byte[]>? customize = null)
    {
        var raw = new byte[AttrCount];
        Array.Fill(raw, uniformAttrRaw);
        raw[(int)PlayerAttribute.LeftFoot] = 80;
        raw[(int)PlayerAttribute.RightFoot] = 80;
        raw[(int)PlayerAttribute.Consistency] = 60;
        raw[(int)PlayerAttribute.ImportantMatches] = 60;
        raw[(int)PlayerAttribute.Dirtiness] = 30;
        raw[(int)PlayerAttribute.InjuryProneness] = 30;
        raw[(int)PlayerAttribute.Versatility] = 50;

        var pos = new byte[PosCount];
        Array.Fill(pos, (byte)1);
        pos[(int)naturalPos] = 20;

        var pers = new byte[PersCount];
        Array.Fill(pers, (byte)12);

        customize?.Invoke(raw, pos, pers);

        ContractInfo? contract = wage is { } w
            ? new ContractInfo(
                0x50000UL + (uint)id,
                w,
                expires ?? new DateOnly(2028, 6, 30),
                new DateOnly(2024, 7, 1),
                clubAddr is { } caAddr ? new ClubInfo(caAddr, clubName, clubName) : null)
            : null;

        return new PlayerRecord
        {
            Address = 0x100000UL + (uint)id,
            VtableRva = 0x4D27228,
            Id = id,
            CommonName = name,
            FullName = name,
            DateOfBirth = new DateOnly(2002, 5, 10),
            GameDate = new DateOnly(2026, 7, 15),
            CurrentAbility = ca,
            PotentialAbility = pa,
            HomeReputation = 5000,
            CurrentReputation = 5000,
            WorldReputation = 5000,
            Height = 180,
            Contract = contract,
            PreferredMoveBits = preferredMoves,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = pos,
            Personality = pers,
        };
    }

    static TacticalFormationConfig SingleOutfieldConfig(
        CellId ipCell,
        string ipRole,
        CellId oopCell,
        string oopRole,
        float ipWeight = 0.50f)
    {
        var cfg = TacticalFormationPresets.Create433To325();
        cfg.IpWeight = ipWeight;
        cfg.TeamInstructions = new TeamInstructionsConfig();
        cfg.AllowPositionRetraining = false;
        cfg.IncludeTraits = true;
        cfg.IncludeHiddenAndPersonality = true;
        // Configure Slot index 7 (Slot #8)
        cfg.Slots[7].IpCell = ipCell;
        cfg.Slots[7].IpRoleCode = ipRole;
        cfg.Slots[7].IpPlayerInstructions = IpPlayerInstruction.None;
        cfg.Slots[7].OopCell = oopCell;
        cfg.Slots[7].OopRoleCode = oopRole;
        cfg.Slots[7].OopPlayerInstructions = OopPlayerInstruction.None;
        return cfg;
    }

    [Fact]
    public void PitchGrid_has_24_valid_cells_and_presets_use_real_catalog_roles()
    {
        Assert.Equal(24, PitchGrid.Cells.Count);
        Assert.Equal(24, PitchGrid.Cells.Select(c => c.Id).Distinct().Count());
        Assert.Equal(24, PitchGrid.Cells.Select(c => (c.Row, c.Col)).Distinct().Count());
        Assert.Equal(14, PitchGrid.Cells.Select(c => c.PlayerPosition).Distinct().Count());
        Assert.Equal(10, PitchGrid.Cells.Select(c => c.PositionGroup).Distinct().Count());

        var catalog = PhaseRoleRatings.Bundled;
        Assert.NotEmpty(catalog.Roles);

        foreach (var presetName in TacticalFormationPresets.Names)
        {
            var cfg = TacticalFormationPresets.Create(presetName);
            Assert.Equal(11, cfg.Slots.Count);
            Assert.Equal(CellId.GK, cfg.Slots[0].IpCell);
            Assert.Equal(CellId.GK, cfg.Slots[0].OopCell);
            Assert.Equal(11, cfg.Slots.Select(s => s.IpCell).Distinct().Count());
            Assert.Equal(11, cfg.Slots.Select(s => s.OopCell).Distinct().Count());

            foreach (var slot in cfg.Slots)
            {
                var ipSpec = PitchGrid.Get(slot.IpCell);
                var oopSpec = PitchGrid.Get(slot.OopCell);
                Assert.NotNull(catalog.Find(ipSpec.PositionGroup, PossessionPhase.InPossession, slot.IpRoleCode));
                Assert.NotNull(catalog.Find(oopSpec.PositionGroup, PossessionPhase.OutOfPossession, slot.OopRoleCode));
            }
        }
    }

    [Fact]
    public void Phase_separation_and_ip_oop_weight_flip_rankings()
    {
        var attackerSpecialist = MakePlayer(1, "Attacker Specialist", uniformAttrRaw: 55, PlayerPosition.MidfielderCentral,
            customize: (raw, _, _) =>
            {
                raw[(int)PlayerAttribute.Passing] = 95;
                raw[(int)PlayerAttribute.Vision] = 95;
                raw[(int)PlayerAttribute.Technique] = 95;
                raw[(int)PlayerAttribute.Decisions] = 90;
                raw[(int)PlayerAttribute.FirstTouch] = 90;
                raw[(int)PlayerAttribute.Flair] = 90;
                raw[(int)PlayerAttribute.OffTheBall] = 90;
                // Weak OOP attributes
                raw[(int)PlayerAttribute.Tackling] = 25;
                raw[(int)PlayerAttribute.Marking] = 25;
                raw[(int)PlayerAttribute.WorkRate] = 30;
                raw[(int)PlayerAttribute.Aggression] = 25;
                raw[(int)PlayerAttribute.Stamina] = 35;
                raw[(int)PlayerAttribute.Positioning] = 25;
            });

        var ballWinner = MakePlayer(2, "Ball Winner", uniformAttrRaw: 55, PlayerPosition.MidfielderCentral,
            customize: (raw, _, _) =>
            {
                raw[(int)PlayerAttribute.Passing] = 40;
                raw[(int)PlayerAttribute.Vision] = 35;
                raw[(int)PlayerAttribute.Technique] = 45;
                raw[(int)PlayerAttribute.Flair] = 30;
                raw[(int)PlayerAttribute.OffTheBall] = 40;
                // Strong OOP attributes
                raw[(int)PlayerAttribute.Tackling] = 95;
                raw[(int)PlayerAttribute.Marking] = 90;
                raw[(int)PlayerAttribute.WorkRate] = 95;
                raw[(int)PlayerAttribute.Aggression] = 90;
                raw[(int)PlayerAttribute.Stamina] = 95;
                raw[(int)PlayerAttribute.Positioning] = 95;
                raw[(int)PlayerAttribute.Anticipation] = 90;
            });

        var cfg = SingleOutfieldConfig(CellId.MC, "AdvancedPlaymaker", CellId.MC, "PressingCentralMidfielder", ipWeight: 0.65f);
        var service = new TacticalScoutService(PhaseRoleRatings.Bundled);

        var possessionRanking = service.FindBestFitsForSlot([attackerSpecialist, ballWinner], cfg, 7);
        Assert.Equal("Attacker Specialist", possessionRanking[0].Player.DisplayName);
        Assert.True(possessionRanking[0].IpFit > possessionRanking[0].OopFit);
        Assert.True(possessionRanking[1].OopFit > possessionRanking[1].IpFit);

        cfg.IpWeight = 0.35f;
        var counterRanking = service.FindBestFitsForSlot([attackerSpecialist, ballWinner], cfg, 7);
        Assert.Equal("Ball Winner", counterRanking[0].Player.DisplayName);
    }

    [Fact]
    public void Line_specific_team_instructions_affect_targeted_lines_only()
    {
        var fastCb = MakePlayer(1, "Fast CB", 60, PlayerPosition.DefenderCentral, customize: (raw, _, _) =>
        {
            raw[(int)PlayerAttribute.Pace] = 95;
            raw[(int)PlayerAttribute.Acceleration] = 95;
            raw[(int)PlayerAttribute.Anticipation] = 90;
        });
        var sweeperGk = MakePlayer(2, "Sweeper GK", 60, PlayerPosition.Goalkeeper, customize: (raw, _, _) =>
        {
            raw[(int)PlayerAttribute.RushingOut] = 95;
            raw[(int)PlayerAttribute.OneOnOnes] = 95;
            raw[(int)PlayerAttribute.Acceleration] = 90;
        });
        var striker = MakePlayer(3, "Striker", 60, PlayerPosition.Striker, customize: (raw, _, _) =>
        {
            raw[(int)PlayerAttribute.Pace] = 95;
            raw[(int)PlayerAttribute.Acceleration] = 95;
            raw[(int)PlayerAttribute.WorkRate] = 95;
            raw[(int)PlayerAttribute.Anticipation] = 90;
            raw[(int)PlayerAttribute.Stamina] = 90;
        });

        var cfg = TacticalFormationPresets.Create433To325();
        cfg.TeamInstructions = new TeamInstructionsConfig { DefensiveLine = DefensiveLineHeight.Standard };
        cfg.Slots[2].IpCell = CellId.DC; cfg.Slots[2].IpRoleCode = "CentreBack";
        cfg.Slots[2].OopCell = CellId.DC; cfg.Slots[2].OopRoleCode = "CentreBack";

        var cbStd = TacticalFitScorer.CompileSlot(cfg, 2, PhaseRoleRatings.Bundled);
        var gkStd = TacticalFitScorer.CompileSlot(cfg, 0, PhaseRoleRatings.Bundled);
        var stStd = TacticalFitScorer.CompileSlot(cfg, 10, PhaseRoleRatings.Bundled);

        TacticalFitScorer.TryScore(cbStd, fastCb, out float cbScoreStd, out _, out _, out _, out _, out _, out _);
        TacticalFitScorer.TryScore(gkStd, sweeperGk, out float gkScoreStd, out _, out _, out _, out _, out _, out _);
        TacticalFitScorer.TryScore(stStd, striker, out float stScoreStd, out _, out _, out _, out _, out _, out _);

        cfg.TeamInstructions.DefensiveLine = DefensiveLineHeight.MuchHigher;

        var cbHigh = TacticalFitScorer.CompileSlot(cfg, 2, PhaseRoleRatings.Bundled);
        var gkHigh = TacticalFitScorer.CompileSlot(cfg, 0, PhaseRoleRatings.Bundled);
        var stHigh = TacticalFitScorer.CompileSlot(cfg, 10, PhaseRoleRatings.Bundled);

        TacticalFitScorer.TryScore(cbHigh, fastCb, out float cbScoreHigh, out _, out _, out _, out _, out _, out _);
        TacticalFitScorer.TryScore(gkHigh, sweeperGk, out float gkScoreHigh, out _, out _, out _, out _, out _, out _);
        TacticalFitScorer.TryScore(stHigh, striker, out float stScoreHigh, out _, out _, out _, out _, out _, out _);

        Assert.True(cbScoreHigh > cbScoreStd + 0.5f);
        Assert.True(gkScoreHigh > gkScoreStd + 0.5f);
        Assert.Equal((double)stScoreStd, (double)stScoreHigh, 4);

        // PreventShortGkDistribution impacts Attack / AM lines, not Defence.
        cfg.TeamInstructions.PreventShortGkDistribution = true;
        var cbPrev = TacticalFitScorer.CompileSlot(cfg, 2, PhaseRoleRatings.Bundled);
        var stPrev = TacticalFitScorer.CompileSlot(cfg, 10, PhaseRoleRatings.Bundled);
        TacticalFitScorer.TryScore(cbPrev, fastCb, out float cbScorePrev, out _, out _, out _, out _, out _, out _);
        TacticalFitScorer.TryScore(stPrev, striker, out float stScorePrev, out _, out _, out _, out _, out _, out _);

        Assert.Equal((double)cbScoreHigh, (double)cbScorePrev, 4);
        Assert.True(stScorePrev > stScoreHigh + 0.5f);
    }

    [Fact]
    public void Player_instructions_and_preferred_moves_synergy_and_conflict()
    {
        ulong goodBits =
            TacticalFitScorer.TraitBit.Mask(TacticalFitScorer.TraitBit.TriesKillerBallsOften) |
            TacticalFitScorer.TraitBit.Mask(TacticalFitScorer.TraitBit.PlaysShortSimplePasses) |
            TacticalFitScorer.TraitBit.Mask(TacticalFitScorer.TraitBit.BringsBallOutOfDefence);

        ulong badBits = TacticalFitScorer.TraitBit.Mask(TacticalFitScorer.TraitBit.PlaysNoThroughBalls);

        var creatorWithGoodTraits = MakePlayer(1, "Good Traits", 60, PlayerPosition.DefensiveMidfielder, preferredMoves: goodBits,
            customize: (raw, _, _) =>
            {
                raw[(int)PlayerAttribute.Vision] = 90;
                raw[(int)PlayerAttribute.Passing] = 90;
                raw[(int)PlayerAttribute.Composure] = 85;
            });

        var sameStatsBadTraits = MakePlayer(2, "Bad Traits", 60, PlayerPosition.DefensiveMidfielder, preferredMoves: badBits,
            customize: (raw, _, _) =>
            {
                raw[(int)PlayerAttribute.Vision] = 90;
                raw[(int)PlayerAttribute.Passing] = 90;
                raw[(int)PlayerAttribute.Composure] = 85;
            });

        var cfg = SingleOutfieldConfig(CellId.DMC, "DeepLyingPlaymaker", CellId.DMC, "DefensiveMidfielder");
        cfg.TeamInstructions.PlayOutOfDefence = true;
        cfg.Slots[7].IpPlayerInstructions = IpPlayerInstruction.TakeMoreRisks;

        var service = new TacticalScoutService(PhaseRoleRatings.Bundled);
        var withTraits = service.FindBestFitsForSlot([creatorWithGoodTraits, sameStatsBadTraits], cfg, 7);

        Assert.Equal("Good Traits", withTraits[0].Player.DisplayName);
        Assert.True(withTraits[0].TraitDelta > 0f);
        Assert.True(withTraits[1].TraitDelta < 0f);
        Assert.True(withTraits[0].MatchedGoodTraits != 0);
        Assert.True(withTraits[1].MatchedBadTraits != 0);

        cfg.IncludeTraits = false;
        var withoutTraits = service.FindBestFitsForSlot([creatorWithGoodTraits, sameStatsBadTraits], cfg, 7);
        Assert.All(withoutTraits, r => Assert.Equal(0f, r.TraitDelta));
        Assert.Equal((double)withoutTraits[0].TotalFit, (double)withoutTraits[1].TotalFit, 4);
    }

    [Fact]
    public void Hidden_attributes_and_personality_affect_tackling_risk_and_versatility()
    {
        var clean = MakePlayer(1, "Clean Tackler", 70, PlayerPosition.DefensiveMidfielder,
            customize: (raw, _, pers) =>
            {
                raw[(int)PlayerAttribute.Dirtiness] = 20;
                pers[(int)PersonalityAttribute.Temperament] = 16;
            });
        var dirty = MakePlayer(2, "Dirty Hothead", 70, PlayerPosition.DefensiveMidfielder,
            customize: (raw, _, pers) =>
            {
                raw[(int)PlayerAttribute.Dirtiness] = 95;
                pers[(int)PersonalityAttribute.Temperament] = 3;
            });

        var cfg = SingleOutfieldConfig(CellId.DMC, "DefensiveMidfielder", CellId.DMC, "PressingDefensiveMidfielder");
        cfg.TeamInstructions.Tackling = TacklingInstruction.GetStuckIn;

        var service = new TacticalScoutService(PhaseRoleRatings.Bundled);
        var tacklingResults = service.FindBestFitsForSlot([clean, dirty], cfg, 7);
        Assert.Equal("Clean Tackler", tacklingResults[0].Player.DisplayName);
        Assert.True(tacklingResults[0].TotalFit > tacklingResults[1].TotalFit);
        Assert.True(tacklingResults[1].HiddenDelta < 0f);

        // Versatility impacts dual-position / retraining gap, and turns off when IncludeHiddenAndPersonality == false.
        var versatile = MakePlayer(3, "Versatile", 70, PlayerPosition.MidfielderCentral, customize: (raw, pos, _) =>
        {
            pos[(int)PlayerPosition.DefensiveMidfielder] = 10;
            raw[(int)PlayerAttribute.Versatility] = 95;
        });
        var rigid = MakePlayer(4, "Rigid", 70, PlayerPosition.MidfielderCentral, customize: (raw, pos, _) =>
        {
            pos[(int)PlayerPosition.DefensiveMidfielder] = 10;
            raw[(int)PlayerAttribute.Versatility] = 10;
        });

        var dualCfg = SingleOutfieldConfig(CellId.MC, "CentralMidfielder", CellId.DMC, "DefensiveMidfielder");
        var dualResults = service.FindBestFitsForSlot([versatile, rigid], dualCfg, 7);
        Assert.Equal("Versatile", dualResults[0].Player.DisplayName);
        Assert.True(dualResults[0].TotalFit > dualResults[1].TotalFit);

        dualCfg.AllowPositionRetraining = true;
        var retrainResults = service.FindBestFitsForSlot([versatile, rigid], dualCfg, 7);
        Assert.Equal("Versatile", retrainResults[0].Player.DisplayName);
        Assert.True(retrainResults[0].TotalFit > retrainResults[1].TotalFit);

        dualCfg.IncludeHiddenAndPersonality = false;
        var noHidden = service.FindBestFitsForSlot([versatile, rigid], dualCfg, 7);
        Assert.All(noHidden, r => Assert.Equal(0f, r.HiddenDelta));
        Assert.Equal((double)noHidden[0].TotalFit, (double)noHidden[1].TotalFit, 4);
    }

    [Fact]
    public void Dual_position_compatibility_and_hard_gk_outfield_separation()
    {
        var dualNatural = MakePlayer(1, "Dual Natural", 70, PlayerPosition.DefenderRight,
            customize: (_, pos, _) => { pos[(int)PlayerPosition.DefensiveMidfielder] = 19; });
        var singlePos = MakePlayer(2, "Single Position", 70, PlayerPosition.DefenderRight,
            customize: (_, pos, _) => { pos[(int)PlayerPosition.DefensiveMidfielder] = 6; });
        var goalkeeper = MakePlayer(3, "Goalkeeper", 95, PlayerPosition.Goalkeeper);

        var cfg = SingleOutfieldConfig(CellId.DMCR, "DeepLyingPlaymaker", CellId.DR, "PressingFullBack");
        var service = new TacticalScoutService(PhaseRoleRatings.Bundled);

        var naturalOnly = service.FindBestFitsForSlot([dualNatural, singlePos, goalkeeper], cfg, 7);
        Assert.Equal(2, naturalOnly.Count);
        Assert.Equal("Dual Natural", naturalOnly[0].Player.DisplayName);
        Assert.True(naturalOnly[0].TotalFit > naturalOnly[1].TotalFit + 5f);

        cfg.AllowPositionRetraining = true;
        var retrain = service.FindBestFitsForSlot([dualNatural, singlePos, goalkeeper], cfg, 7);
        // GK must still be excluded from outfield slots even with retraining enabled.
        Assert.Equal(2, retrain.Count);
        Assert.DoesNotContain(retrain, r => r.Player.DisplayName == "Goalkeeper");
        Assert.InRange(Math.Abs(retrain[0].TotalFit - retrain[1].TotalFit), 0f, 0.01f);

        // Outfielders must be excluded from GK slot even with retraining enabled.
        var gkResults = service.FindBestFitsForSlot([dualNatural, singlePos, goalkeeper], cfg, 0);
        Assert.Single(gkResults);
        Assert.Equal("Goalkeeper", gkResults[0].Player.DisplayName);
    }

    [Fact]
    public void Hungarian_find_best_xi_beats_greedy_and_never_duplicates_players()
    {
        // Build a minimal 11-player pool where Player 100 (Slot 9 AMR & Slot 10 ST) is #1 at BOTH AMR and ST,
        // while Player 101 is strong at AMR (~88) but terrible at ST (~30) -> Greedy picks P100 at AMR and leaves P101 at ST (worse sum!).
        var cfg = TacticalFormationPresets.Create433To325();
        cfg.TeamInstructions = new TeamInstructionsConfig();
        cfg.IncludeTraits = false;
        cfg.IncludeHiddenAndPersonality = false;
        cfg.AllowPositionRetraining = false;

        // 9 background players: natural (20) exclusively at their own slot's IP & OOP positions so Hungarian has no reason to swap them with Slots 9/10.
        var players = new List<PlayerRecord>
        {
            MakePlayer(1, "GK1", 85, PlayerPosition.Goalkeeper),
            MakePlayer(2, "DCL1", 85, PlayerPosition.DefenderCentral, customize: (_, p, _) => p[(int)PlayerPosition.DefenderLeft] = 20),
            MakePlayer(3, "DC1", 85, PlayerPosition.DefenderCentral),
            MakePlayer(4, "DCR1", 85, PlayerPosition.DefenderCentral),
            MakePlayer(5, "DMCR1", 85, PlayerPosition.DefensiveMidfielder, customize: (_, p, _) => p[(int)PlayerPosition.DefenderRight] = 20),
            MakePlayer(6, "DMCL1", 85, PlayerPosition.DefensiveMidfielder),
            MakePlayer(7, "AMCL1", 85, PlayerPosition.AttackingMidCentral, customize: (_, p, _) => p[(int)PlayerPosition.MidfielderCentral] = 20),
            MakePlayer(8, "AMCR1", 85, PlayerPosition.AttackingMidCentral, customize: (_, p, _) => p[(int)PlayerPosition.MidfielderCentral] = 20),
            MakePlayer(9, "AML1", 85, PlayerPosition.AttackingMidLeft),
        };

        // Superstar Dual (Versatile): natural AMR & ST, ~92 at AMR (Slot 9) and ~90 at ST (Slot 10)
        var superstar = MakePlayer(100, "Superstar Dual", 90, PlayerPosition.Striker, customize: (raw, pos, _) =>
        {
            pos[(int)PlayerPosition.AttackingMidRight] = 20;
            raw[(int)PlayerAttribute.Dribbling] = 94;
            raw[(int)PlayerAttribute.Pace] = 94;
            raw[(int)PlayerAttribute.Finishing] = 92;
        });

        // Specialist AMR: natural AMR only, close #2 (~85) at AMR (Slot 9), weak (< 35) at ST (Slot 10)
        var specialistAmr = MakePlayer(101, "Specialist AMR", 85, PlayerPosition.AttackingMidRight, customize: (raw, _, _) =>
        {
            raw[(int)PlayerAttribute.Finishing] = 20;
            raw[(int)PlayerAttribute.OffTheBall] = 35;
            raw[(int)PlayerAttribute.Heading] = 20;
            raw[(int)PlayerAttribute.Composure] = 25;
            raw[(int)PlayerAttribute.Anticipation] = 30;
            raw[(int)PlayerAttribute.Strength] = 25;
            raw[(int)PlayerAttribute.JumpingReach] = 20;
        });

        players.Add(superstar);
        players.Add(specialistAmr);

        // Verify Greedy trap conditions directly
        var compiled = TacticalFitScorer.CompileAllSlots(cfg, PhaseRoleRatings.Bundled);
        TacticalFitScorer.TryScore(compiled[9], superstar, out float sAmr, out _, out _, out _, out _, out _, out _);
        TacticalFitScorer.TryScore(compiled[10], superstar, out float sSt, out _, out _, out _, out _, out _, out _);
        TacticalFitScorer.TryScore(compiled[9], specialistAmr, out float aAmr, out _, out _, out _, out _, out _, out _);
        TacticalFitScorer.TryScore(compiled[10], specialistAmr, out float aSt, out _, out _, out _, out _, out _, out _);

        Assert.True(sAmr > aAmr, "Superstar must rank #1 at Slot 9 (AMR)");
        Assert.True(sSt > aSt, "Superstar must rank #1 at Slot 10 (ST)");
        double greedyPairSum = sAmr + aSt;
        double optimalPairSum = aAmr + sSt;
        Assert.True(optimalPairSum > greedyPairSum, $"Optimal pair ({optimalPairSum:0.0}) should exceed Greedy ({greedyPairSum:0.0})");

        // Compute greedy slot-by-slot baseline (Slots 0..10 in order, taking highest unassigned eligible player)
        var usedGreedy = new HashSet<int>();
        double greedyTeamTotal = 0;
        for (int s = 0; s < 11; s++)
        {
            float bestScore = -1f;
            int bestId = -1;
            foreach (var p in players)
            {
                if (usedGreedy.Contains(p.Id!.Value)) continue;
                if (TacticalFitScorer.TryScore(compiled[s], p, out float fit, out _, out _, out _, out _, out _, out _) && fit > bestScore)
                {
                    bestScore = fit;
                    bestId = p.Id!.Value;
                }
            }
            if (bestId >= 0) { usedGreedy.Add(bestId); greedyTeamTotal += bestScore; }
        }

        var service = new TacticalScoutService(PhaseRoleRatings.Bundled);
        var bestXi = service.FindBestXi(players, cfg);

        Assert.Equal(11, bestXi.AssignedCount);
        Assert.Equal(11, bestXi.Assignments.Select(a => a.Fit!.Player.Id).Distinct().Count());
        Assert.Equal("Specialist AMR", bestXi.Assignments[9].Fit!.Player.DisplayName);
        Assert.Equal("Superstar Dual", bestXi.Assignments[10].Fit!.Player.DisplayName);
        Assert.True(bestXi.TotalFitSum > greedyTeamTotal + 5.0,
            $"Hungarian total ({bestXi.TotalFitSum:0.0}) should cleanly exceed Greedy ({greedyTeamTotal:0.0})");
    }

    [Fact]
    public void Formation_config_json_round_trip_preserves_all_settings()
    {
        var cfg = TacticalFormationPresets.Create442To4231();
        cfg.Name = "My Custom 2-Phase";
        cfg.IpWeight = 0.65f;
        cfg.AllowPositionRetraining = true;
        cfg.IncludeTraits = false;
        cfg.IncludeHiddenAndPersonality = false;
        cfg.Slots[4].IpPlayerInstructions = IpPlayerInstruction.StayWider | IpPlayerInstruction.CrossMoreOften;
        cfg.Slots[4].OopPlayerInstructions = OopPlayerInstruction.TriggerPressMore | OopPlayerInstruction.TackleHarder;
        cfg.TeamInstructions.CreativeFreedom = CreativeFreedom.BeMoreExpressive;
        cfg.TeamInstructions.GkDistribution = GkDistribution.ShortRollOut;
        cfg.TeamInstructions.CrossingStyle = CrossingStyle.WhippedCrosses;
        cfg.TeamInstructions.PressingTrap = PressingTrap.TrapOutside;
        cfg.TeamInstructions.Tackling = TacklingInstruction.GetStuckIn;
        cfg.TeamInstructions.DefensiveLineStep = DefensiveLineStep.StepUpMore;

        string json = cfg.ToJson();
        var reloaded = TacticalFormationConfig.FromJson(json);

        Assert.Equal(cfg.Name, reloaded.Name);
        Assert.Equal(cfg.IpWeight, reloaded.IpWeight);
        Assert.Equal(cfg.AllowPositionRetraining, reloaded.AllowPositionRetraining);
        Assert.Equal(cfg.IncludeTraits, reloaded.IncludeTraits);
        Assert.Equal(cfg.IncludeHiddenAndPersonality, reloaded.IncludeHiddenAndPersonality);
        Assert.Equal(11, reloaded.Slots.Count);

        for (int i = 0; i < 11; i++)
        {
            Assert.Equal(cfg.Slots[i].SlotNumber, reloaded.Slots[i].SlotNumber);
            Assert.Equal(cfg.Slots[i].IpCell, reloaded.Slots[i].IpCell);
            Assert.Equal(cfg.Slots[i].IpRoleCode, reloaded.Slots[i].IpRoleCode);
            Assert.Equal(cfg.Slots[i].IpPlayerInstructions, reloaded.Slots[i].IpPlayerInstructions);
            Assert.Equal(cfg.Slots[i].OopCell, reloaded.Slots[i].OopCell);
            Assert.Equal(cfg.Slots[i].OopRoleCode, reloaded.Slots[i].OopRoleCode);
            Assert.Equal(cfg.Slots[i].OopPlayerInstructions, reloaded.Slots[i].OopPlayerInstructions);
        }

        Assert.Equal(cfg.TeamInstructions.CreativeFreedom, reloaded.TeamInstructions.CreativeFreedom);
        Assert.Equal(cfg.TeamInstructions.GkDistribution, reloaded.TeamInstructions.GkDistribution);
        Assert.Equal(cfg.TeamInstructions.CrossingStyle, reloaded.TeamInstructions.CrossingStyle);
        Assert.Equal(cfg.TeamInstructions.PressingTrap, reloaded.TeamInstructions.PressingTrap);
        Assert.Equal(cfg.TeamInstructions.Tackling, reloaded.TeamInstructions.Tackling);
        Assert.Equal(cfg.TeamInstructions.DefensiveLineStep, reloaded.TeamInstructions.DefensiveLineStep);
    }

    [Fact]
    public void ImportFromTacticOptions_updates_mapped_TIs_and_preserves_unmapped()
    {
        var ti = new TeamInstructionsConfig
        {
            PlayOutOfDefence = true,
            Tackling = TacklingInstruction.GetStuckIn,
            PressingTrap = PressingTrap.TrapInside,
        };

        // [passing=14 (MoreDirect), buildUp=20 (MuchHigher), chance=1 (BeMoreDisciplined), shape=17 (FairlyWide), line=20 (HighPress/MuchHigher), press=4 (MuchLessOften)]
        Assert.True(ti.ImportFromTacticOptions([14, 20, 1, 17, 20, 4]));
        Assert.Equal(PassingDirectness.MoreDirect, ti.PassingDirectness);
        Assert.Equal(TempoSetting.MuchHigher, ti.Tempo);
        Assert.Equal(CreativeFreedom.BeMoreDisciplined, ti.CreativeFreedom);
        Assert.Equal(AttackingWidth.FairlyWide, ti.AttackingWidth);
        Assert.Equal(LineOfEngagement.HighPress, ti.LineOfEngagement);
        Assert.Equal(DefensiveLineHeight.MuchHigher, ti.DefensiveLine);
        Assert.Equal(TriggerPressIntensity.MuchLessOften, ti.TriggerPress);

        // Unmapped fields preserved
        Assert.True(ti.PlayOutOfDefence);
        Assert.Equal(TacklingInstruction.GetStuckIn, ti.Tackling);
        Assert.Equal(PressingTrap.TrapInside, ti.PressingTrap);
    }

    [Fact]
    public void Benchmark_50000_players_completes_under_200ms()
    {
        const int Count = 50_000;
        var positions = new[]
        {
            PlayerPosition.Goalkeeper,
            PlayerPosition.DefenderCentral,
            PlayerPosition.DefenderLeft,
            PlayerPosition.DefensiveMidfielder,
            PlayerPosition.MidfielderCentral,
            PlayerPosition.AttackingMidRight,
            PlayerPosition.Striker,
        };

        var pool = new List<PlayerRecord>(Count);
        for (int i = 0; i < Count; i++)
        {
            var pos = positions[i % positions.Length];
            byte baseAttr = (byte)(40 + (i % 55));
            ulong traits = (i % 3 == 0) ? TacticalFitScorer.TraitBit.Mask(TacticalFitScorer.TraitBit.PlaysOneTwos) : 0UL;
            pool.Add(MakePlayer(i + 1, $"Player {i}", baseAttr, pos, ca: (short)(90 + (i % 90)), pa: 170, preferredMoves: traits));
        }

        var cfg = TacticalFormationPresets.Create433To325();
        var service = new TacticalScoutService(PhaseRoleRatings.Bundled);

        // Warmup JIT
        _ = service.FindBestFitsForSlot(pool.Take(200).ToArray(), cfg, 7);

        var sw = Stopwatch.StartNew();
        var results = service.FindBestFitsForSlot(pool, cfg, 7);
        sw.Stop();

        Assert.Equal(50, results.Count);
        Assert.True(sw.ElapsedMilliseconds < 200, $"Expected < 200 ms for 50,000 players, took {sw.ElapsedMilliseconds} ms");
    }
}
