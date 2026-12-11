using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fm27Editor.Core.Offsets;

namespace Fm27Editor.Core.Players;

public enum SimilarityMode
{
    DirectReplacement = 0,
    PlaystyleClone = 1,
}

public sealed record SimilarityQuery
{
    public required PlayerRecord Target { get; init; }
    /// <summary>Specific tactical role to weight attributes by, or null for the general Goalkeeper/Outfield attribute profile.</summary>
    public RoleDefinition? Role { get; init; }
    public SimilarityMode Mode { get; init; } = SimilarityMode.DirectReplacement;
    /// <summary>Gaussian kernel width on the 1-100 raw scale (default 15.0f ≈ 3.0 displayed points).</summary>
    public float Sigma { get; init; } = PlayerSimilarityService.DefaultSigma;
    /// <summary>Minimum weighted raw attribute average for PlaystyleClone noise suppression (defaults to 35.0f in PlaystyleClone when null).</summary>
    public float? MinRoleAverageRaw { get; init; }
    public int? MaxAge { get; init; }
    /// <summary>Maximum weekly wage in pounds (game base currency). Free agents are treated as 0.</summary>
    public long? MaxWage { get; init; }
    public short? MinCa { get; init; }
    public short? MinPa { get; init; }
    /// <summary>Minimum MatchScore percentage (0-100).</summary>
    public double MinSimilarity { get; init; }
    public bool ExcludeSameClub { get; init; }
    public bool ExpiringOrFreeOnly { get; init; }
    public int ExpiringMonths { get; init; } = 12;
    public DateOnly? GameDate { get; init; }
    public int MaxResults { get; init; } = 50;
    public bool IncludeTarget { get; init; }
}

public sealed record SimilarPlayerMatch(
    PlayerRecord Player,
    double SimilarityPercent,
    double StylePercent,
    long? WageDiff);

/// <summary>Stack/buffer-friendly value-type match result used for zero-allocation search scans.</summary>
public readonly record struct SimilarityHit(
    PlayerRecord Player,
    float MatchScore,
    float StyleScore,
    long? WageDiff);

/// <summary>
/// Struct-of-Arrays cache built once per game load/refresh, keeping Outfield players and Goalkeepers
/// in separate flat contiguous arrays for L1/L2 cache-friendly zero-allocation scans.
/// </summary>
public sealed class PlayerSimilarityIndex
{
    internal sealed class CategoryBlock
    {
        public required PlayerRecord[] Players { get; init; }
        public required ulong[] Addresses { get; init; }
        public required ulong[] ClubAddresses { get; init; }
        public required byte[] AllAttrs { get; init; }
        public required float[] MeanAll { get; init; }
        public required short[] Ca { get; init; }
        public required short[] Pa { get; init; }
        public required long[] Wages { get; init; }
        public required int[] DobPacked { get; init; }
        public required int[] ExpiryDays { get; init; }
        public required byte[] IsWomen { get; init; }
        public int Count => Players.Length;
    }

    internal static readonly int AttributeCount = Enum.GetValues<PlayerAttribute>().Length;
    internal const int OutfieldMeanAttrCount = 36; // Corners (0) .. Strength (35)

    // Goalkeeper domain: 11 GK attrs + 14 Mental + 8 Physical (Acceleration..Strength) + Passing + FirstTouch
    internal static readonly int[] GoalkeeperMeanAttrIndices = BuildGoalkeeperMeanIndices();

    internal CategoryBlock Outfield { get; }
    internal CategoryBlock Goalkeepers { get; }
    public int TotalPlayers => Outfield.Count + Goalkeepers.Count;

    PlayerSimilarityIndex(CategoryBlock outfield, CategoryBlock goalkeepers)
    {
        Outfield = outfield;
        Goalkeepers = goalkeepers;
    }

    public static PlayerSimilarityIndex Build(IReadOnlyList<PlayerRecord> players)
    {
        ArgumentNullException.ThrowIfNull(players);

        int gkCount = 0;
        for (int i = 0; i < players.Count; i++)
            if (PlayerSimilarityService.IsGoalkeeper(players[i])) gkCount++;

        int outfieldCount = players.Count - gkCount;
        var outfield = AllocateBlock(outfieldCount);
        var goalkeepers = AllocateBlock(gkCount);

        int o = 0, g = 0;
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (PlayerSimilarityService.IsGoalkeeper(p))
                PopulateSlot(goalkeepers, g++, p, isGoalkeeper: true);
            else
                PopulateSlot(outfield, o++, p, isGoalkeeper: false);
        }

        return new PlayerSimilarityIndex(outfield, goalkeepers);
    }

    internal static float ComputeGlobalMean(ReadOnlySpan<byte> raw, bool isGoalkeeper)
    {
        if (!isGoalkeeper)
        {
            int count = Math.Min(OutfieldMeanAttrCount, raw.Length);
            if (count == 0) return 0f;
            int sum = 0;
            for (int i = 0; i < count; i++)
                sum += raw[i];
            return sum / (float)count;
        }

        int gkSum = 0;
        int gkUsed = 0;
        int[] indices = GoalkeeperMeanAttrIndices;
        for (int i = 0; i < indices.Length; i++)
        {
            int idx = indices[i];
            if (idx < raw.Length)
            {
                gkSum += raw[idx];
                gkUsed++;
            }
        }
        return gkUsed > 0 ? gkSum / (float)gkUsed : 0f;
    }

    static CategoryBlock AllocateBlock(int count) => new()
    {
        Players = new PlayerRecord[count],
        Addresses = new ulong[count],
        ClubAddresses = new ulong[count],
        AllAttrs = new byte[count * AttributeCount],
        MeanAll = new float[count],
        Ca = new short[count],
        Pa = new short[count],
        Wages = new long[count],
        DobPacked = new int[count],
        ExpiryDays = new int[count],
        IsWomen = new byte[count],
    };

    static void PopulateSlot(CategoryBlock block, int slot, PlayerRecord p, bool isGoalkeeper)
    {
        block.Players[slot] = p;
        block.Addresses[slot] = p.Address;
        block.ClubAddresses[slot] = p.Contract?.Club?.Address ?? 0UL;
        block.Ca[slot] = p.CurrentAbility;
        block.Pa[slot] = p.PotentialAbility;
        block.Wages[slot] = p.Contract is { } c ? c.Wage : -1L;
        block.DobPacked[slot] = p.DateOfBirth is { } dob ? PackDate(dob.Year, dob.Month, dob.Day) : -1;
        block.ExpiryDays[slot] = p.Contract is null
            ? int.MinValue
            : (p.Contract.Expires is { } exp ? exp.DayNumber : int.MaxValue);
        block.IsWomen[slot] = p.Gender == Gender.Women || p.Club?.Gender == Gender.Women ? (byte)1 : (byte)0;

        byte[] raw = p.RawAttributes;
        int copyLen = Math.Min(AttributeCount, raw.Length);
        if (copyLen > 0)
            raw.AsSpan(0, copyLen).CopyTo(block.AllAttrs.AsSpan(slot * AttributeCount, AttributeCount));

        block.MeanAll[slot] = ComputeGlobalMean(raw, isGoalkeeper);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int PackDate(int year, int month, int day) => (year << 9) | (month << 5) | day;

    static int[] BuildGoalkeeperMeanIndices()
    {
        var list = new List<int>(36)
        {
            (int)PlayerAttribute.FirstTouch,
            (int)PlayerAttribute.Passing,
        };
        for (var a = PlayerAttribute.Aggression; a <= PlayerAttribute.Strength; a++)
            list.Add((int)a);
        for (var a = PlayerAttribute.AerialReach; a <= PlayerAttribute.Throwing; a++)
            list.Add((int)a);
        return [.. list];
    }
}

/// <summary>
/// Read-only Moneyball player similarity engine using Hybrid 2-axis scoring:
/// 1) Global-Centered Weighted Cosine (S_shape) with linear weights, and
/// 2) Weighted RBF Distance (S_dist) over Role attributes.
/// </summary>
public static class PlayerSimilarityService
{
    public const float DefaultSigma = 15.0f;
    public const float DefaultPlaystyleMinRoleAvgRaw = 35.0f;
    const float CosineEpsilon = 1e-5f;
    const int MaxStackHeapSize = 256;

    static readonly (int Index, float Weight)[] GeneralGoalkeeperWeights = BuildGeneralGoalkeeperWeights();
    static readonly (int Index, float Weight)[] GeneralOutfieldWeights = BuildGeneralOutfieldWeights();

    public static bool IsGoalkeeper(PlayerRecord player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.Positions.Length > (int)PlayerPosition.Goalkeeper
            && player.Position(PlayerPosition.Goalkeeper) >= 15;
    }

    public static IReadOnlyList<RoleDefinition> AvailableRolesFor(PlayerRecord player)
    {
        ArgumentNullException.ThrowIfNull(player);
        bool gk = IsGoalkeeper(player);
        return RoleScores.All.Where(r => (r.Group == RoleGroup.Goalkeeper) == gk).ToArray();
    }

    public static RoleDefinition BestDefaultRole(PlayerRecord player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (IsGoalkeeper(player))
            return RoleScores.BestRole(player, RoleGroup.Goalkeeper).Role;

        var preferredGroups = NaturalOutfieldGroups(player);
        RoleScore? best = null;
        foreach (var role in RoleScores.All)
        {
            if (role.Group == RoleGroup.Goalkeeper) continue;
            if (preferredGroups.Count > 0 && !preferredGroups.Contains(role.Group)) continue;
            double score = RoleScores.Evaluate(role, player);
            if (best is null || score > best.Score)
                best = new RoleScore(role, score);
        }

        if (best is not null) return best.Role;

        foreach (var role in RoleScores.All)
        {
            if (role.Group == RoleGroup.Goalkeeper) continue;
            double score = RoleScores.Evaluate(role, player);
            if (best is null || score > best.Score)
                best = new RoleScore(role, score);
        }

        return best!.Role;
    }

    public static double ComputeSimilarity(
        PlayerRecord target,
        PlayerRecord candidate,
        RoleDefinition? role = null,
        SimilarityMode mode = SimilarityMode.DirectReplacement,
        float sigma = DefaultSigma)
    {
        var scores = ComputeScores(target, candidate, role, mode, sigma);
        return scores.MatchPercent;
    }

    public static (double MatchPercent, double StylePercent) ComputeScores(
        PlayerRecord target,
        PlayerRecord candidate,
        RoleDefinition? role = null,
        SimilarityMode mode = SimilarityMode.DirectReplacement,
        float sigma = DefaultSigma)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(candidate);

        bool targetIsGk = IsGoalkeeper(target);
        if (IsGoalkeeper(candidate) != targetIsGk) return (0.0, 0.0);
        if (role is not null && (role.Group == RoleGroup.Goalkeeper) != targetIsGk) return (0.0, 0.0);

        float resolvedSigma = sigma > 0f ? sigma : DefaultSigma;
        int attrCount = PlayerSimilarityIndex.AttributeCount;
        Span<int> indices = stackalloc int[attrCount];
        Span<float> weights = stackalloc float[attrCount];
        int k = FillRoleWeights(role, targetIsGk, indices, weights);
        if (k == 0) return (0.0, 0.0);

        ReadOnlySpan<byte> targetRaw = target.RawAttributes;
        ReadOnlySpan<byte> candRaw = candidate.RawAttributes;
        if (targetRaw.Length <= MaxIndex(indices, k) || candRaw.Length <= MaxIndex(indices, k))
            return (0.0, 0.0);

        float muA = PlayerSimilarityIndex.ComputeGlobalMean(targetRaw, targetIsGk);
        float muB = PlayerSimilarityIndex.ComputeGlobalMean(candRaw, targetIsGk);

        float dot = 0f, normASq = 0f, normBSq = 0f, distSq = 0f, sumW = 0f;
        for (int j = 0; j < k; j++)
        {
            int idx = indices[j];
            float w = weights[j];
            float a = targetRaw[idx];
            float b = candRaw[idx];
            float x = a - muA;
            float y = b - muB;
            float d = a - b;
            dot += w * x * y;
            normASq += w * x * x;
            normBSq += w * y * y;
            distSq += w * d * d;
            sumW += w;
        }

        if (dot <= 0f || sumW <= 0f) return (0.0, 0.0);

        float denom = MathF.Sqrt(normASq + CosineEpsilon) * MathF.Sqrt(normBSq + CosineEpsilon);
        float sShape = Math.Clamp(dot / denom, 0.0f, 1.0f);
        float mseW = distSq / sumW;
        float invTwoSigmaSq = 1.0f / (2.0f * resolvedSigma * resolvedSigma);
        float sDist = MathF.Exp(-mseW * invTwoSigmaSq);

        float score = mode == SimilarityMode.DirectReplacement
            ? MathF.Cbrt(sShape * sDist * sDist)
            : sShape * (0.80f + 0.20f * sDist);

        return (Math.Clamp(score * 100.0f, 0.0f, 100.0f), sShape * 100.0f);
    }

    public static IReadOnlyList<SimilarPlayerMatch> FindSimilar(
        IReadOnlyList<PlayerRecord> pool,
        SimilarityQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pool);
        var index = PlayerSimilarityIndex.Build(pool);
        return FindSimilar(index, query, cancellationToken);
    }

    public static IReadOnlyList<SimilarPlayerMatch> FindSimilar(
        PlayerSimilarityIndex index,
        SimilarityQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Target);

        int topK = Math.Max(0, query.MaxResults);
        if (topK == 0) return [];

        SimilarityHit[] buffer = new SimilarityHit[topK];
        int count = FindSimilar(index, query, buffer.AsSpan(), cancellationToken);
        if (count == 0) return [];

        var matches = new SimilarPlayerMatch[count];
        for (int i = 0; i < count; i++)
        {
            var hit = buffer[i];
            matches[i] = new SimilarPlayerMatch(hit.Player, hit.MatchScore, hit.StyleScore, hit.WageDiff);
        }
        return matches;
    }

    /// <summary>
    /// Zero-allocation Top-K similarity search writing directly into caller-provided <paramref name="destination"/>.
    /// Returns the number of matches written (sorted descending by MatchScore).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static int FindSimilar(
        PlayerSimilarityIndex index,
        SimilarityQuery query,
        Span<SimilarityHit> destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Target);

        int maxResults = Math.Min(Math.Max(0, query.MaxResults), destination.Length);
        if (maxResults == 0) return 0;

        var target = query.Target;
        bool targetIsGk = IsGoalkeeper(target);
        if (query.Role is { } role && (role.Group == RoleGroup.Goalkeeper) != targetIsGk)
            return 0;

        var block = targetIsGk ? index.Goalkeepers : index.Outfield;
        if (block.Count == 0) return 0;

        int attrStride = PlayerSimilarityIndex.AttributeCount;
        Span<int> indices = stackalloc int[attrStride];
        Span<float> weights = stackalloc float[attrStride];
        int k = FillRoleWeights(query.Role, targetIsGk, indices, weights);
        if (k == 0) return 0;

        ReadOnlySpan<byte> targetRaw = target.RawAttributes;
        int maxIdx = MaxIndex(indices, k);
        if (targetRaw.Length <= maxIdx) return 0;

        float muA = PlayerSimilarityIndex.ComputeGlobalMean(targetRaw, targetIsGk);

        Span<RoleTerm> terms = stackalloc RoleTerm[k];
        float normASq = 0f;
        float sumW = 0f;
        float centeredTargetSum = 0f;
        float qA = 0f;

        for (int j = 0; j < k; j++)
        {
            int idx = indices[j];
            int w = (int)weights[j];
            int a = targetRaw[idx];
            float x = a - muA;
            terms[j] = new RoleTerm { Index = idx, Weight = w, WeightedTarget = w * a };
            normASq += w * x * x;
            sumW += w;
            centeredTargetSum += w * x;
            qA += w * (a * a);
        }

        if (normASq <= 0f || sumW <= 0f) return 0;
        float normA = MathF.Sqrt(normASq + CosineEpsilon);

        float sigma = query.Sigma > 0f ? query.Sigma : DefaultSigma;
        float invTwoSigmaSq = 1.0f / (2.0f * sigma * sigma);
        float invSumW = 1.0f / sumW;

        SimilarityMode mode = query.Mode;
        float minRoleAvgRaw = query.MinRoleAverageRaw is { } customMinAvg
            ? Math.Max(0f, customMinAvg)
            : (mode == SimilarityMode.PlaystyleClone ? DefaultPlaystyleMinRoleAvgRaw : 0f);
        float minWeightedSumThreshold = minRoleAvgRaw * sumW;

        float minScore = (float)Math.Clamp(query.MinSimilarity / 100.0, 0.0, 1.0);
        float minScoreCubed = minScore * minScore * minScore;

        bool excludeTarget = !query.IncludeTarget;
        ulong targetAddr = target.Address;
        ulong targetClubAddr = query.ExcludeSameClub ? (target.Contract?.Club?.Address ?? 0UL) : 0UL;
        long? targetWage = target.Contract is { } tc ? tc.Wage : null;
        bool filterWomen = target.Gender != Gender.Women;
        bool requireWomen = target.Gender == Gender.Women;

        bool hasMinCa = query.MinCa is not null;
        short minCa = query.MinCa ?? 0;
        bool hasMinPa = query.MinPa is not null;
        short minPa = query.MinPa ?? 0;
        bool hasMaxWage = query.MaxWage is not null;
        long maxWage = query.MaxWage ?? 0;

        bool hasMaxAge = query.MaxAge is not null;
        int dobCutoffPacked = int.MinValue;
        if (query.MaxAge is { } maxAge)
        {
            DateOnly? effectiveDate = query.GameDate ?? target.GameDate;
            if (effectiveDate is { } ed)
            {
                int cutoffYear = ed.Year - maxAge - 1;
                int cutoffDay = ed.Month == 2 && ed.Day == 28 && DateTime.IsLeapYear(cutoffYear) ? 29 : ed.Day;
                dobCutoffPacked = PlayerSimilarityIndex.PackDate(cutoffYear, ed.Month, cutoffDay);
            }
            else
            {
                hasMaxAge = false;
            }
        }

        bool expiringOnly = query.ExpiringOrFreeOnly;
        int expiryCutoffDay = int.MaxValue;
        if (expiringOnly)
        {
            DateOnly? effectiveDate = query.GameDate ?? target.GameDate;
            expiryCutoffDay = effectiveDate is { } ed
                ? ed.AddMonths(Math.Max(0, query.ExpiringMonths)).DayNumber
                : int.MinValue; // No game date -> only free agents (int.MinValue) pass
        }

        // Fixed-size stack-allocated Min-Heap avoids heap allocations during the 90k hot loop.
        HeapItem[]? rentedHeap = maxResults > MaxStackHeapSize ? new HeapItem[maxResults] : null;
        Span<HeapItem> heap = rentedHeap is not null
            ? rentedHeap.AsSpan(0, maxResults)
            : stackalloc HeapItem[maxResults];

        int heapCount = 0;
        float minHeapScore = 0f;
        float minHeapScoreCubed = 0f;
        float sigmaSqSumW = sigma * sigma * sumW;
        float maxAllowedDistSq = mode == SimilarityMode.DirectReplacement && minScoreCubed > 1e-6f
            ? -sigmaSqSumW * MathF.Log(minScoreCubed) + 1e-2f
            : float.MaxValue;

        ulong[] addresses = block.Addresses;
        ulong[] clubAddresses = block.ClubAddresses;
        byte[] allAttrs = block.AllAttrs;
        float[] meanAll = block.MeanAll;
        short[] caArr = block.Ca;
        short[] paArr = block.Pa;
        long[] wageArr = block.Wages;
        int[] dobArr = block.DobPacked;
        int[] expiryArr = block.ExpiryDays;
        byte[] womenArr = block.IsWomen;

        int total = block.Count;
        ReadOnlySpan<byte> flatAttrs = allAttrs;
        if ((long)total * attrStride > flatAttrs.Length || maxIdx >= attrStride) return 0;

        ref byte flatBase = ref MemoryMarshal.GetReference(flatAttrs);
        ref RoleTerm termsBase = ref MemoryMarshal.GetReference(terms);

        for (int i = 0, attrOffset = 0; i < total; i++, attrOffset += attrStride)
        {
            if ((i & 4095) == 0 && cancellationToken.CanBeCanceled)
                cancellationToken.ThrowIfCancellationRequested();

            if (excludeTarget && addresses[i] == targetAddr) continue;

            byte isW = womenArr[i];
            if (filterWomen && isW != 0) continue;
            if (requireWomen && isW == 0) continue;

            if (targetClubAddr != 0 && clubAddresses[i] == targetClubAddr) continue;
            if (hasMinCa && caArr[i] < minCa) continue;
            if (hasMinPa && paArr[i] < minPa) continue;

            if (hasMaxWage)
            {
                long w = wageArr[i];
                if (w > maxWage) continue;
            }

            if (hasMaxAge)
            {
                int dob = dobArr[i];
                if (dob < 0 || dob <= dobCutoffPacked) continue;
            }

            if (expiringOnly && expiryArr[i] > expiryCutoffDay) continue;

            ref byte candAttrStart = ref Unsafe.Add(ref flatBase, attrOffset);

            int sB0 = 0, sB1 = 0;
            int qB0 = 0, qB1 = 0;
            int pAB0 = 0, pAB1 = 0;

            int j = 0;
            for (; j <= k - 4; j += 4)
            {
                RoleTerm t0 = Unsafe.Add(ref termsBase, j);
                RoleTerm t1 = Unsafe.Add(ref termsBase, j + 1);
                RoleTerm t2 = Unsafe.Add(ref termsBase, j + 2);
                RoleTerm t3 = Unsafe.Add(ref termsBase, j + 3);

                int b0 = Unsafe.Add(ref candAttrStart, t0.Index);
                int b1 = Unsafe.Add(ref candAttrStart, t1.Index);
                int b2 = Unsafe.Add(ref candAttrStart, t2.Index);
                int b3 = Unsafe.Add(ref candAttrStart, t3.Index);

                int wb0 = t0.Weight * b0;
                int wb1 = t1.Weight * b1;
                int wb2 = t2.Weight * b2;
                int wb3 = t3.Weight * b3;

                sB0 += wb0 + wb2;
                sB1 += wb1 + wb3;
                qB0 += wb0 * b0 + wb2 * b2;
                qB1 += wb1 * b1 + wb3 * b3;
                pAB0 += t0.WeightedTarget * b0 + t2.WeightedTarget * b2;
                pAB1 += t1.WeightedTarget * b1 + t3.WeightedTarget * b3;
            }
            int sB = sB0 + sB1;
            int qB = qB0 + qB1;
            int pAB = pAB0 + pAB1;
            for (; j < k; j++)
            {
                RoleTerm t = Unsafe.Add(ref termsBase, j);
                int b = Unsafe.Add(ref candAttrStart, t.Index);
                int wb = t.Weight * b;
                sB += wb;
                qB += wb * b;
                pAB += t.WeightedTarget * b;
            }

            float sBf = sB;
            if (minWeightedSumThreshold > 0f && sBf < minWeightedSumThreshold) continue;

            float distSq = MathF.Max(0f, qA - 2.0f * pAB + qB);
            if (distSq > maxAllowedDistSq) continue;

            float muB = meanAll[i];
            float dot = pAB - muA * sBf - muB * centeredTargetSum;
            if (dot <= 0f) continue;

            float normBSq = MathF.Max(0f, qB - 2.0f * muB * sBf + muB * muB * sumW);

            bool full = heapCount == maxResults;
            if (mode == SimilarityMode.PlaystyleClone)
            {
                float shapeLimit = full ? Math.Max(minScore, minHeapScore) : minScore;
                if (shapeLimit > 0f)
                {
                    float shapeLimitAdjusted = shapeLimit - 1e-6f;
                    if (shapeLimitAdjusted > 0f && (dot * dot) <= (shapeLimitAdjusted * shapeLimitAdjusted) * (normASq + CosineEpsilon) * (normBSq + CosineEpsilon))
                        continue;
                }
            }
            else
            {
                float cubeLimit = full ? Math.Max(minScoreCubed, minHeapScoreCubed) : minScoreCubed;
                if (cubeLimit > 0f)
                {
                    float cubeLimitAdjusted = cubeLimit - 1e-6f;
                    if (cubeLimitAdjusted > 0f && (dot * dot) <= (cubeLimitAdjusted * cubeLimitAdjusted) * (normASq + CosineEpsilon) * (normBSq + CosineEpsilon))
                        continue;
                }
            }

            float sShape = Math.Clamp(dot / (normA * MathF.Sqrt(normBSq + CosineEpsilon)), 0.0f, 1.0f);

            // Exact Upper-Bound Pruning before Exp / Cbrt
            if (mode == SimilarityMode.PlaystyleClone)
            {
                if (sShape < minScore) continue;
                if (full && sShape <= minHeapScore) continue;
            }
            else
            {
                if (sShape < minScoreCubed - 1e-6f) continue;
                if (full && sShape <= minHeapScoreCubed - 1e-6f) continue;
            }

            float mseW = distSq * invSumW;
            float sDist = MathF.Exp(-mseW * invTwoSigmaSq);

            float score = mode == SimilarityMode.DirectReplacement
                ? MathF.Cbrt(sShape * sDist * sDist)
                : sShape * (0.80f + 0.20f * sDist);

            if (score < minScore) continue;

            short candCa = caArr[i];
            if (!full)
            {
                HeapPush(heap, ref heapCount, new HeapItem
                {
                    Index = i,
                    MatchScore = score,
                    StyleScore = sShape,
                    CurrentAbility = candCa,
                });
                if (heapCount == maxResults)
                {
                    minHeapScore = heap[0].MatchScore;
                    minHeapScoreCubed = minHeapScore * minHeapScore * minHeapScore;
                    if (mode == SimilarityMode.DirectReplacement)
                    {
                        float effCubed = Math.Max(minScoreCubed, minHeapScoreCubed);
                        if (effCubed > 1e-6f) maxAllowedDistSq = -sigmaSqSumW * MathF.Log(effCubed) + 1e-2f;
                    }
                }
            }
            else if (score > minHeapScore || (score == minHeapScore && candCa > heap[0].CurrentAbility))
            {
                HeapReplaceRoot(heap, heapCount, new HeapItem
                {
                    Index = i,
                    MatchScore = score,
                    StyleScore = sShape,
                    CurrentAbility = candCa,
                });
                minHeapScore = heap[0].MatchScore;
                minHeapScoreCubed = minHeapScore * minHeapScore * minHeapScore;
                if (mode == SimilarityMode.DirectReplacement)
                {
                    float effCubed = Math.Max(minScoreCubed, minHeapScoreCubed);
                    if (effCubed > 1e-6f) maxAllowedDistSq = -sigmaSqSumW * MathF.Log(effCubed) + 1e-2f;
                }
            }
        }

        if (heapCount == 0) return 0;

        // Sort top-K items descending in-place (insertion sort on <= 256 items is instant and zero-alloc).
        PlayerRecord[] players = block.Players;
        for (int i = 0; i < heapCount; i++)
        {
            var item = heap[i];
            long candWageRaw = wageArr[item.Index];
            long? wageDiff = candWageRaw < 0 && targetWage is null
                ? null
                : (candWageRaw < 0 ? 0L : candWageRaw) - (targetWage ?? 0L);

            destination[i] = new SimilarityHit(
                players[item.Index],
                Math.Clamp(item.MatchScore * 100.0f, 0.0f, 100.0f),
                item.StyleScore * 100.0f,
                wageDiff);
        }

        SortHitsDescending(destination.Slice(0, heapCount));
        return heapCount;
    }

    static void SortHitsDescending(Span<SimilarityHit> span)
    {
        for (int i = 1; i < span.Length; i++)
        {
            var key = span[i];
            int j = i - 1;
            while (j >= 0 && CompareHitsDesc(key, span[j]) < 0)
            {
                span[j + 1] = span[j];
                j--;
            }
            span[j + 1] = key;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int CompareHitsDesc(in SimilarityHit a, in SimilarityHit b)
    {
        int c = b.MatchScore.CompareTo(a.MatchScore);
        if (c != 0) return c;
        c = b.Player.CurrentAbility.CompareTo(a.Player.CurrentAbility);
        if (c != 0) return c;
        return StringComparer.OrdinalIgnoreCase.Compare(a.Player.DisplayName, b.Player.DisplayName);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool LessHeap(in HeapItem a, in HeapItem b) =>
        a.MatchScore < b.MatchScore || (a.MatchScore == b.MatchScore && a.CurrentAbility < b.CurrentAbility);

    static void HeapPush(Span<HeapItem> heap, ref int count, HeapItem item)
    {
        int i = count++;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (!LessHeap(item, heap[parent])) break;
            heap[i] = heap[parent];
            i = parent;
        }
        heap[i] = item;
    }

    static void HeapReplaceRoot(Span<HeapItem> heap, int count, HeapItem item)
    {
        int i = 0;
        int half = count >> 1;
        while (i < half)
        {
            int left = (i << 1) + 1;
            int right = left + 1;
            int smallest = (right < count && LessHeap(heap[right], heap[left])) ? right : left;
            if (!LessHeap(heap[smallest], item)) break;
            heap[i] = heap[smallest];
            i = smallest;
        }
        heap[i] = item;
    }

    static int FillRoleWeights(RoleDefinition? role, bool targetIsGk, Span<int> outIndices, Span<float> outWeights)
    {
        if (role is not null)
        {
            Span<float> map = stackalloc float[PlayerSimilarityIndex.AttributeCount];
            foreach (var attr in role.Secondary)
            {
                int idx = (int)attr;
                if ((uint)idx < (uint)map.Length && map[idx] < 2.0f) map[idx] = 2.0f;
            }
            foreach (var attr in role.Primary)
            {
                int idx = (int)attr;
                if ((uint)idx < (uint)map.Length && map[idx] < 3.0f) map[idx] = 3.0f;
            }

            int count = 0;
            for (int i = 0; i < map.Length; i++)
            {
                float w = map[i];
                if (w <= 0f) continue;
                outIndices[count] = i;
                outWeights[count] = w;
                count++;
            }
            return count;
        }

        var preset = targetIsGk ? GeneralGoalkeeperWeights : GeneralOutfieldWeights;
        for (int i = 0; i < preset.Length; i++)
        {
            outIndices[i] = preset[i].Index;
            outWeights[i] = preset[i].Weight;
        }
        return preset.Length;
    }

    static int MaxIndex(ReadOnlySpan<int> indices, int count)
    {
        int max = 0;
        for (int i = 0; i < count; i++)
            if (indices[i] > max) max = indices[i];
        return max;
    }

    static HashSet<RoleGroup> NaturalOutfieldGroups(PlayerRecord player)
    {
        var groups = new HashSet<RoleGroup>();
        bool Nat(PlayerPosition pos) => player.Positions.Length > (int)pos && player.Position(pos) >= 15;

        if (Nat(PlayerPosition.Striker) || Nat(PlayerPosition.AttackingMidCentral))
            groups.Add(RoleGroup.Attack);
        if (Nat(PlayerPosition.AttackingMidLeft) || Nat(PlayerPosition.AttackingMidRight)
            || Nat(PlayerPosition.MidfielderLeft) || Nat(PlayerPosition.MidfielderRight))
            groups.Add(RoleGroup.Wing);
        if (Nat(PlayerPosition.MidfielderCentral) || Nat(PlayerPosition.DefensiveMidfielder))
            groups.Add(RoleGroup.Midfield);
        if (Nat(PlayerPosition.DefenderCentral) || Nat(PlayerPosition.DefenderLeft) || Nat(PlayerPosition.DefenderRight)
            || Nat(PlayerPosition.WingBackLeft) || Nat(PlayerPosition.WingBackRight))
            groups.Add(RoleGroup.Defence);

        return groups;
    }

    static (int Index, float Weight)[] BuildGeneralGoalkeeperWeights()
    {
        var list = new List<(int, float)>();
        for (var a = PlayerAttribute.AerialReach; a <= PlayerAttribute.Throwing; a++)
            list.Add(((int)a, 3.0f));

        PlayerAttribute[] keyMentalsAndPhysicals =
        [
            PlayerAttribute.Anticipation, PlayerAttribute.Composure, PlayerAttribute.Concentration,
            PlayerAttribute.Decisions, PlayerAttribute.Positioning, PlayerAttribute.Vision,
            PlayerAttribute.Agility, PlayerAttribute.Acceleration,
        ];
        foreach (var a in keyMentalsAndPhysicals)
            list.Add(((int)a, 2.0f));

        PlayerAttribute[] supportAttrs =
        [
            PlayerAttribute.Bravery, PlayerAttribute.Determination, PlayerAttribute.Teamwork,
            PlayerAttribute.Balance, PlayerAttribute.JumpingReach, PlayerAttribute.Strength,
        ];
        foreach (var a in supportAttrs)
            list.Add(((int)a, 1.0f));

        return [.. list];
    }

    static (int Index, float Weight)[] BuildGeneralOutfieldWeights()
    {
        var list = new List<(int, float)>(PlayerSimilarityIndex.OutfieldMeanAttrCount);
        for (var a = PlayerAttribute.Corners; a <= PlayerAttribute.Strength; a++)
            list.Add(((int)a, 1.0f));
        return [.. list];
    }

    struct RoleTerm
    {
        public int Index;
        public int Weight;
        public int WeightedTarget;
    }

    struct HeapItem
    {
        public int Index;
        public float MatchScore;
        public float StyleScore;
        public short CurrentAbility;
    }
}
