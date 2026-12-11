using System.Diagnostics;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Xunit.Abstractions;

namespace Fm27Editor.Core.Tests;

public sealed class PlayerSimilarityTests(ITestOutputHelper output)
{
    static readonly int AttrCount = Enum.GetValues<PlayerAttribute>().Length;
    static readonly int PosCount = Enum.GetValues<PlayerPosition>().Length;
    static readonly int PersCount = Enum.GetValues<PersonalityAttribute>().Length;

    static PlayerRecord CreatePlayer(
        ulong address,
        string name,
        short ca = 140,
        short pa = 160,
        byte gkPos = 1,
        byte strikerPos = 20,
        DateOnly? dob = null,
        DateOnly? gameDate = null,
        ClubInfo? club = null,
        int? wage = null,
        DateOnly? contractExpires = null,
        Action<byte[]>? configureRaw = null)
    {
        var raw = new byte[AttrCount];
        Array.Fill(raw, (byte)50);
        configureRaw?.Invoke(raw);

        var pos = new byte[PosCount];
        Array.Fill(pos, (byte)1);
        pos[(int)PlayerPosition.Goalkeeper] = gkPos;
        pos[(int)PlayerPosition.Striker] = strikerPos;

        ContractInfo? contract = wage is { } w
            ? new ContractInfo(address + 0x1000, w, contractExpires, new DateOnly(2024, 7, 1), club)
            : null;

        return new PlayerRecord
        {
            Address = address,
            VtableRva = 0x1234,
            Id = (int)(address & 0xFFFFF),
            CommonName = name,
            CurrentAbility = ca,
            PotentialAbility = pa,
            HomeReputation = 5000,
            CurrentReputation = 5000,
            WorldReputation = 5000,
            Height = 180,
            DateOfBirth = dob ?? new DateOnly(2002, 5, 1),
            GameDate = gameDate ?? new DateOnly(2026, 9, 14),
            Contract = contract,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = pos,
            Personality = new byte[PersCount],
        };
    }

    static Action<byte[]> ExactOutfieldMean(int targetMeanRaw, params (PlayerAttribute Attr, byte Val)[] fixedAttrs)
    {
        return raw =>
        {
            const int totalAttrs = PlayerSimilarityIndex.OutfieldMeanAttrCount; // 36
            bool[] pinned = new bool[totalAttrs];
            int fixedSum = 0;
            foreach (var (attr, val) in fixedAttrs)
            {
                int idx = (int)attr;
                raw[idx] = val;
                pinned[idx] = true;
                fixedSum += val;
            }

            int remainingCount = totalAttrs - fixedAttrs.Length;
            int remainingSum = targetMeanRaw * totalAttrs - fixedSum;
            int baseVal = remainingSum / remainingCount;
            int remainder = remainingSum - baseVal * remainingCount;

            for (int i = 0; i < totalAttrs; i++)
            {
                if (pinned[i]) continue;
                raw[i] = (byte)(baseVal + (remainder-- > 0 ? 1 : 0));
            }
        };
    }

    static RoleDefinition Role(string code) =>
        RoleScores.All.Single(r => r.Code == code);

    [Fact]
    public void Self_match_returns_100_style_and_100_match_in_both_modes()
    {
        var target = CreatePlayer(0x1000, "Target Striker", configureRaw: ExactOutfieldMean(
            65,
            (PlayerAttribute.Pace, 90),
            (PlayerAttribute.Acceleration, 90),
            (PlayerAttribute.Finishing, 80),
            (PlayerAttribute.Composure, 70),
            (PlayerAttribute.OffTheBall, 80)));

        var af = Role("AF (A)");

        foreach (var mode in new[] { SimilarityMode.DirectReplacement, SimilarityMode.PlaystyleClone })
        {
            var (matchPct, stylePct) = PlayerSimilarityService.ComputeScores(target, target, af, mode);
            Assert.Equal(100.0, matchPct, precision: 3);
            Assert.Equal(100.0, stylePct, precision: 3);

            var results = PlayerSimilarityService.FindSimilar(
                [target],
                new SimilarityQuery { Target = target, Role = af, Mode = mode, IncludeTarget = true });

            var self = Assert.Single(results);
            Assert.Equal(target.Address, self.Player.Address);
            Assert.Equal(100.0, self.SimilarityPercent, precision: 3);
            Assert.Equal(100.0, self.StylePercent, precision: 3);
            Assert.Null(self.WageDiff);
        }
    }

    [Fact]
    public void Hybrid_two_axis_scoring_separates_wonderkid_target_forward_and_lower_league_clone()
    {
        var afTestRole = new RoleDefinition(
            "AF-TEST",
            "Advanced Forward Test",
            RoleGroup.Attack,
            [PlayerAttribute.Pace, PlayerAttribute.Acceleration, PlayerAttribute.Finishing], // w = 3
            [PlayerAttribute.Composure, PlayerAttribute.OffTheBall]); // w = 2

        var targetA = CreatePlayer(0x1000, "Sample A (CA 180)", ca: 180, pa: 185,
            configureRaw: ExactOutfieldMean(65,
                (PlayerAttribute.Pace, 90),
                (PlayerAttribute.Acceleration, 90),
                (PlayerAttribute.Finishing, 80),
                (PlayerAttribute.Composure, 70),
                (PlayerAttribute.OffTheBall, 80)));

        var wonderkid = CreatePlayer(0x2001, "Wonderkid Clone", ca: 105, pa: 175,
            configureRaw: ExactOutfieldMean(35,
                (PlayerAttribute.Pace, 60),
                (PlayerAttribute.Acceleration, 60),
                (PlayerAttribute.Finishing, 50),
                (PlayerAttribute.Composure, 40),
                (PlayerAttribute.OffTheBall, 50)));

        var slowTargetForward = CreatePlayer(0x2002, "Slow Target Forward", ca: 175, pa: 180,
            configureRaw: ExactOutfieldMean(65,
                (PlayerAttribute.Pace, 55),
                (PlayerAttribute.Acceleration, 55),
                (PlayerAttribute.Finishing, 90),
                (PlayerAttribute.Composure, 85),
                (PlayerAttribute.OffTheBall, 85)));

        var lowerLeagueClone = CreatePlayer(0x2003, "Lower-League Clone", ca: 148, pa: 155,
            configureRaw: ExactOutfieldMean(57,
                (PlayerAttribute.Pace, 80),
                (PlayerAttribute.Acceleration, 82),
                (PlayerAttribute.Finishing, 72),
                (PlayerAttribute.Composure, 63),
                (PlayerAttribute.OffTheBall, 71)));

        var index = PlayerSimilarityIndex.Build([wonderkid, slowTargetForward, lowerLeagueClone]);

        var direct = PlayerSimilarityService.FindSimilar(index, new SimilarityQuery
        {
            Target = targetA,
            Role = afTestRole,
            Mode = SimilarityMode.DirectReplacement,
            MaxResults = 10,
        });

        var directByAddr = direct.ToDictionary(x => x.Player.Address);
        Assert.True(directByAddr[lowerLeagueClone.Address].SimilarityPercent > 88.0,
            $"Lower-league clone DirectReplacement was {directByAddr[lowerLeagueClone.Address].SimilarityPercent:F2}%");
        Assert.True(directByAddr[wonderkid.Address].SimilarityPercent < 35.0,
            $"Wonderkid DirectReplacement was {directByAddr[wonderkid.Address].SimilarityPercent:F2}%");
        Assert.True(directByAddr[wonderkid.Address].StylePercent > 99.0,
            $"Wonderkid Style% was {directByAddr[wonderkid.Address].StylePercent:F2}%");
        Assert.True(directByAddr[slowTargetForward.Address].SimilarityPercent < 25.0,
            $"Slow TF DirectReplacement was {directByAddr[slowTargetForward.Address].SimilarityPercent:F2}%");
        Assert.Equal(lowerLeagueClone.Address, direct[0].Player.Address);

        var clones = PlayerSimilarityService.FindSimilar(index, new SimilarityQuery
        {
            Target = targetA,
            Role = afTestRole,
            Mode = SimilarityMode.PlaystyleClone,
            MaxResults = 10,
        });

        var cloneByAddr = clones.ToDictionary(x => x.Player.Address);
        Assert.True(cloneByAddr[lowerLeagueClone.Address].SimilarityPercent > 88.0,
            $"Lower-league clone PlaystyleClone was {cloneByAddr[lowerLeagueClone.Address].SimilarityPercent:F2}%");
        Assert.True(cloneByAddr[wonderkid.Address].SimilarityPercent > 80.0,
            $"Wonderkid PlaystyleClone was {cloneByAddr[wonderkid.Address].SimilarityPercent:F2}%");
        Assert.True(cloneByAddr[slowTargetForward.Address].SimilarityPercent < 25.0,
            $"Slow TF PlaystyleClone was {cloneByAddr[slowTargetForward.Address].SimilarityPercent:F2}%");
    }

    [Fact]
    public void Flat_attributes_produce_no_nan_or_infinity_and_goalkeepers_stay_isolated()
    {
        var normalOutfield = CreatePlayer(0x1000, "Normal Striker", configureRaw: ExactOutfieldMean(
            65,
            (PlayerAttribute.Pace, 90),
            (PlayerAttribute.Finishing, 85)));

        // Uniform attributes -> centered vector norm == 0
        var flatTarget = CreatePlayer(0x1001, "Flat Target", configureRaw: raw => Array.Fill(raw, (byte)50));
        var flatCandidate = CreatePlayer(0x1002, "Flat Candidate", configureRaw: raw => Array.Fill(raw, (byte)60));

        var af = Role("AF (A)");

        var (m1, s1) = PlayerSimilarityService.ComputeScores(flatTarget, normalOutfield, af);
        var (m2, s2) = PlayerSimilarityService.ComputeScores(normalOutfield, flatCandidate, af);
        Assert.Equal(0.0, m1);
        Assert.Equal(0.0, s1);
        Assert.Equal(0.0, m2);
        Assert.Equal(0.0, s2);
        Assert.False(double.IsNaN(m1) || double.IsInfinity(m1));
        Assert.False(double.IsNaN(m2) || double.IsInfinity(m2));

        var flatResults = PlayerSimilarityService.FindSimilar(
            [flatCandidate, normalOutfield],
            new SimilarityQuery { Target = flatTarget, Role = af });
        Assert.Empty(flatResults);

        var gkTarget = CreatePlayer(0x3000, "GK Target", gkPos: 20, strikerPos: 1, configureRaw: raw =>
        {
            raw[(int)PlayerAttribute.Reflexes] = 90;
            raw[(int)PlayerAttribute.Handling] = 88;
            raw[(int)PlayerAttribute.OneOnOnes] = 85;
        });
        var gkMatch = CreatePlayer(0x3001, "GK Match", gkPos: 18, strikerPos: 1, configureRaw: raw =>
        {
            raw[(int)PlayerAttribute.Reflexes] = 87;
            raw[(int)PlayerAttribute.Handling] = 85;
            raw[(int)PlayerAttribute.OneOnOnes] = 82;
        });
        var outfieldImpostor = CreatePlayer(0x3002, "Outfield Impostor", gkPos: 1, strikerPos: 20, configureRaw: raw =>
        {
            raw[(int)PlayerAttribute.Reflexes] = 90;
            raw[(int)PlayerAttribute.Handling] = 88;
            raw[(int)PlayerAttribute.OneOnOnes] = 85;
        });

        var gkRole = Role("GK (D)");
        Assert.Equal((0.0, 0.0), PlayerSimilarityService.ComputeScores(gkTarget, outfieldImpostor, gkRole));
        Assert.Equal((0.0, 0.0), PlayerSimilarityService.ComputeScores(outfieldImpostor, gkTarget, null));

        var index = PlayerSimilarityIndex.Build([gkMatch, outfieldImpostor, normalOutfield]);
        var gkResults = PlayerSimilarityService.FindSimilar(index, new SimilarityQuery { Target = gkTarget, Role = gkRole });
        var single = Assert.Single(gkResults);
        Assert.Equal(gkMatch.Address, single.Player.Address);
    }

    [Fact]
    public void Filters_enforce_age_wage_ca_pa_min_similarity_same_club_and_expiring_or_free()
    {
        var today = new DateOnly(2026, 9, 14);
        var clubA = new ClubInfo(0xA000, "Club A", "CA");
        var clubB = new ClubInfo(0xB000, "Club B", "CB");
        var af = Role("AF (A)");

        Action<byte[]> afShape = ExactOutfieldMean(65,
            (PlayerAttribute.Finishing, 88),
            (PlayerAttribute.Dribbling, 86),
            (PlayerAttribute.Acceleration, 84),
            (PlayerAttribute.OffTheBall, 84));

        var target = CreatePlayer(0x1000, "Target", ca: 160, pa: 170, club: clubA, wage: 100_000,
            contractExpires: new DateOnly(2029, 6, 30), gameDate: today, configureRaw: afShape);

        var youngExpiring = CreatePlayer(0x2001, "Young Expiring", ca: 135, pa: 165,
            dob: new DateOnly(2004, 1, 1), club: clubB, wage: 40_000,
            contractExpires: new DateOnly(2027, 6, 30), gameDate: today, configureRaw: afShape);

        var freeAgent = CreatePlayer(0x2002, "Free Agent", ca: 130, pa: 155,
            dob: new DateOnly(2003, 1, 1), club: null, wage: null,
            contractExpires: null, gameDate: today, configureRaw: afShape);

        var tooOld = CreatePlayer(0x2003, "Too Old", ca: 140, pa: 160,
            dob: new DateOnly(1998, 1, 1), club: clubB, wage: 30_000,
            contractExpires: new DateOnly(2027, 6, 30), gameDate: today, configureRaw: afShape);

        var tooExpensive = CreatePlayer(0x2004, "Too Expensive", ca: 145, pa: 165,
            dob: new DateOnly(2004, 1, 1), club: clubB, wage: 60_000,
            contractExpires: new DateOnly(2027, 6, 30), gameDate: today, configureRaw: afShape);

        var sameClub = CreatePlayer(0x2005, "Same Club", ca: 140, pa: 160,
            dob: new DateOnly(2004, 1, 1), club: clubA, wage: 25_000,
            contractExpires: new DateOnly(2027, 6, 30), gameDate: today, configureRaw: afShape);

        var longContract = CreatePlayer(0x2006, "Long Contract", ca: 140, pa: 160,
            dob: new DateOnly(2004, 1, 1), club: clubB, wage: 25_000,
            contractExpires: new DateOnly(2030, 6, 30), gameDate: today, configureRaw: afShape);

        var lowCa = CreatePlayer(0x2007, "Low CA", ca: 110, pa: 160,
            dob: new DateOnly(2004, 1, 1), club: clubB, wage: 20_000,
            contractExpires: new DateOnly(2027, 6, 30), gameDate: today, configureRaw: afShape);

        var index = PlayerSimilarityIndex.Build([target, youngExpiring, freeAgent, tooOld, tooExpensive, sameClub, longContract, lowCa]);

        var results = PlayerSimilarityService.FindSimilar(index, new SimilarityQuery
        {
            Target = target,
            Role = af,
            Mode = SimilarityMode.DirectReplacement,
            MaxAge = 24,
            MaxWage = 50_000,
            MinCa = 125,
            MinPa = 150,
            MinSimilarity = 95.0,
            ExcludeSameClub = true,
            ExpiringOrFreeOnly = true,
            GameDate = today,
        });

        Assert.Equal(2, results.Count);
        Assert.Contains(results, m => m.Player.Address == youngExpiring.Address && m.WageDiff == -60_000);
        Assert.Contains(results, m => m.Player.Address == freeAgent.Address && m.WageDiff == -100_000);
    }

    [Fact]
    public void Scan_90000_players_16_attrs_top100_runs_under_20ms_with_zero_allocations()
    {
        var role16 = new RoleDefinition(
            "BENCH16",
            "Benchmark 16-Attr Role",
            RoleGroup.Attack,
            [
                PlayerAttribute.Dribbling, PlayerAttribute.Finishing, PlayerAttribute.FirstTouch, PlayerAttribute.Technique,
                PlayerAttribute.Composure, PlayerAttribute.OffTheBall, PlayerAttribute.Acceleration, PlayerAttribute.Pace,
            ],
            [
                PlayerAttribute.Passing, PlayerAttribute.Anticipation, PlayerAttribute.Decisions, PlayerAttribute.Vision,
                PlayerAttribute.WorkRate, PlayerAttribute.Agility, PlayerAttribute.Balance, PlayerAttribute.Stamina,
            ]);

        var target = CreatePlayer(0x1000, "Target", configureRaw: ExactOutfieldMean(
            68,
            (PlayerAttribute.Finishing, 90),
            (PlayerAttribute.Dribbling, 86),
            (PlayerAttribute.Acceleration, 88),
            (PlayerAttribute.Pace, 87),
            (PlayerAttribute.Composure, 82),
            (PlayerAttribute.OffTheBall, 85)));

        const int poolSize = 90_000;
        const int topK = 100;
        var pool = new PlayerRecord[poolSize];
        var basePos = new byte[PosCount];
        Array.Fill(basePos, (byte)1);
        basePos[(int)PlayerPosition.Striker] = 20;
        var basePers = new byte[PersCount];

        for (int i = 0; i < poolSize; i++)
        {
            var raw = new byte[AttrCount];
            byte baseVal = (byte)(35 + (i % 40));
            Array.Fill(raw, baseVal);
            raw[(int)PlayerAttribute.Finishing] = (byte)Math.Clamp(baseVal + 15 - (i % 25), 1, 100);
            raw[(int)PlayerAttribute.Dribbling] = (byte)Math.Clamp(baseVal + 12 - ((i * 3) % 24), 1, 100);
            raw[(int)PlayerAttribute.Pace] = (byte)Math.Clamp(baseVal + 18 - ((i * 5) % 30), 1, 100);
            raw[(int)PlayerAttribute.Acceleration] = (byte)Math.Clamp(baseVal + 16 - ((i * 7) % 28), 1, 100);
            pool[i] = new PlayerRecord
            {
                Address = (ulong)(0x1_0000 + i * 16),
                VtableRva = 0x1234,
                CommonName = $"P{i}",
                CurrentAbility = (short)(95 + (i % 85)),
                PotentialAbility = 175,
                HomeReputation = 3000,
                CurrentReputation = 3000,
                WorldReputation = 3000,
                Height = 180,
                RawAttributes = raw,
                AttributeScale = 5,
                Positions = basePos,
                Personality = basePers,
            };
        }

        var index = PlayerSimilarityIndex.Build(pool);
        var destination = new SimilarityHit[topK];
        var query = new SimilarityQuery
        {
            Target = target,
            Role = role16,
            Mode = SimilarityMode.DirectReplacement,
            MaxResults = topK,
        };

        // Promote Tier-1 JIT before measuring allocations & runtime
        for (int w = 0; w < 5; w++)
            _ = PlayerSimilarityService.FindSimilar(index, query, destination);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        int found = PlayerSimilarityService.FindSimilar(index, query, destination);
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        double[] timingsMs = new double[5];
        for (int r = 0; r < timingsMs.Length; r++)
        {
            var sw = Stopwatch.StartNew();
            found = PlayerSimilarityService.FindSimilar(index, query, destination);
            sw.Stop();
            timingsMs[r] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(timingsMs);
        double minMs = timingsMs[0];
        double medianMs = timingsMs[timingsMs.Length / 2];

        output.WriteLine($"90,000 players, K=16, TopK={topK}: min={minMs:F2} ms (median={medianMs:F2} ms, max={timingsMs[^1]:F2} ms), allocated {allocDelta} bytes (found {found})");

        Assert.Equal(topK, found);
        Assert.Equal(0, allocDelta);
        Assert.True(minMs < 20.0,
            $"Expected min < 20.0 ms on 90,000 players, took {minMs:F2} ms");

        for (int i = 1; i < found; i++)
            Assert.True(destination[i - 1].MatchScore >= destination[i].MatchScore);
    }
}
