using System.Runtime.CompilerServices;

namespace Fm27Editor.Core.Players;

public enum TacticalPlayerSource
{
    AllDb,
    MyClub,
    FreeAgent,
    ContractExpiring6Months,
}

public sealed record TacticalMarketFilter
{
    public TacticalPlayerSource Source { get; init; } = TacticalPlayerSource.AllDb;
    public ulong? MyClubAddress { get; init; }
    public int? MaxAge { get; init; }
    public short? MinCa { get; init; }
    public short? MinPa { get; init; }
    /// <summary>Maximum weekly wage in game base currency (pounds). Free agents count as 0.</summary>
    public long? MaxWage { get; init; }
    public DateOnly? GameDate { get; init; }
    public bool IncludeWomen { get; init; }
}

public sealed record TacticalFitResult(
    PlayerRecord Player,
    float TotalFit,
    float IpFit,
    float OopFit,
    float TraitDelta,
    float HiddenDelta,
    double? TacticalFamiliarityPct,
    ulong MatchedGoodTraits,
    ulong MatchedBadTraits);

public sealed record BestXiAssignment(
    int SlotNumber,
    int SlotIndex,
    CellId IpCell,
    string IpRoleCode,
    CellId OopCell,
    string OopRoleCode,
    TacticalFitResult? Fit);

public sealed record BestXiResult(
    IReadOnlyList<BestXiAssignment> Assignments,
    double TotalFitSum,
    double AverageFit,
    int AssignedCount);

public sealed class TacticalScoutService
{
    readonly PhaseRoleRatings catalog;
    readonly Func<PlayerRecord, double?>? tacticalFamiliarityReader;

    public TacticalScoutService(
        PhaseRoleRatings? catalog = null,
        Func<PlayerRecord, double?>? tacticalFamiliarityReader = null)
    {
        this.catalog = catalog ?? PhaseRoleRatings.Bundled;
        this.tacticalFamiliarityReader = tacticalFamiliarityReader;
    }

    public static Func<PlayerRecord, double?>? CreateFamiliarityReader(PlayerTacticalUnderstanding? reader)
    {
        if (reader is null || !reader.Available) return null;
        return player =>
        {
            var values = reader.Read(player);
            if (values is null) return null;
            int sum = 0, count = 0;
            for (int i = 0; i < values.Sliders.Count; i++)
            {
                if (values.Sliders[i] is { } v)
                {
                    sum += v;
                    count++;
                }
            }
            if (values.PositionRole is { } rolePct)
            {
                sum += rolePct;
                count++;
            }
            return count > 0 ? sum / (double)count : null;
        };
    }

    public IReadOnlyList<TacticalFitResult> FindBestFitsForSlot(
        IReadOnlyList<PlayerRecord> players,
        TacticalFormationConfig config,
        int slotIndex,
        TacticalMarketFilter? filter = null,
        int maxResults = 50,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(config);
        if ((uint)slotIndex >= (uint)config.Slots.Count)
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
        if (maxResults <= 0 || players.Count == 0) return [];

        var compiled = TacticalFitScorer.CompileSlot(config, slotIndex, catalog);
        return ScanSlot(players, compiled, filter ?? new TacticalMarketFilter(), maxResults, readFamiliarity: true, cancellationToken);
    }

    public BestXiResult FindBestXi(
        IReadOnlyList<PlayerRecord> players,
        TacticalFormationConfig config,
        TacticalMarketFilter? filter = null,
        int candidatesPerSlot = 15,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(config);
        if (config.Slots.Count == 0)
            return new BestXiResult([], 0, 0, 0);

        var resolvedFilter = filter ?? new TacticalMarketFilter();
        var compiledSlots = TacticalFitScorer.CompileAllSlots(config, catalog);
        int perSlotK = Math.Max(candidatesPerSlot, config.Slots.Count);

        // 1. Collect Top-K candidates for each slot using fast Min-Heap scan.
        var candidateList = new List<PlayerRecord>(config.Slots.Count * perSlotK);
        var seen = new Dictionary<(bool HasId, long Key), int>(config.Slots.Count * perSlotK);

        for (int s = 0; s < compiledSlots.Length; s++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var topForSlot = ScanSlot(players, compiledSlots[s], resolvedFilter, perSlotK, readFamiliarity: false, cancellationToken);
            for (int j = 0; j < topForSlot.Count; j++)
            {
                var p = topForSlot[j].Player;
                var key = p.Id is { } pid ? (true, (long)pid) : (false, unchecked((long)p.Address));
                if (!seen.ContainsKey(key))
                {
                    seen[key] = candidateList.Count;
                    candidateList.Add(p);
                }
            }
        }

        int slotCount = compiledSlots.Length;
        int candCount = candidateList.Count;
        if (candCount == 0)
        {
            var emptyAssignments = new BestXiAssignment[slotCount];
            for (int s = 0; s < slotCount; s++)
            {
                var sc = config.Slots[s];
                emptyAssignments[s] = new BestXiAssignment(sc.SlotNumber, s, sc.IpCell, sc.IpRoleCode, sc.OopCell, sc.OopRoleCode, null);
            }
            return new BestXiResult(emptyAssignments, 0, 0, 0);
        }

        // 2. Build exact slot × candidate score matrix.
        var scoreGrid = new float[slotCount, candCount];
        var ipGrid = new float[slotCount, candCount];
        var oopGrid = new float[slotCount, candCount];
        var traitGrid = new float[slotCount, candCount];
        var hiddenGrid = new float[slotCount, candCount];
        var goodGrid = new ulong[slotCount, candCount];
        var badGrid = new ulong[slotCount, candCount];
        var validGrid = new bool[slotCount, candCount];

        for (int s = 0; s < slotCount; s++)
        {
            var compiled = compiledSlots[s];
            for (int j = 0; j < candCount; j++)
            {
                if (TacticalFitScorer.TryScore(
                    compiled,
                    candidateList[j],
                    out float total,
                    out float ipFit,
                    out float oopFit,
                    out float traitDelta,
                    out float hiddenDelta,
                    out ulong goodBits,
                    out ulong badBits))
                {
                    scoreGrid[s, j] = total;
                    ipGrid[s, j] = ipFit;
                    oopGrid[s, j] = oopFit;
                    traitGrid[s, j] = traitDelta;
                    hiddenGrid[s, j] = hiddenDelta;
                    goodGrid[s, j] = goodBits;
                    badGrid[s, j] = badBits;
                    validGrid[s, j] = true;
                }
            }
        }

        // 3. Solve global maximum-weight bipartite matching via Hungarian (Kuhn-Munkres).
        int[] assigned = SolveHungarianMax(scoreGrid, validGrid, slotCount, candCount);

        var assignments = new BestXiAssignment[slotCount];
        double totalSum = 0;
        int assignedCount = 0;

        for (int s = 0; s < slotCount; s++)
        {
            var sc = config.Slots[s];
            int j = assigned[s];
            TacticalFitResult? fit = null;
            if (j >= 0 && validGrid[s, j])
            {
                var p = candidateList[j];
                double? tacFam = tacticalFamiliarityReader?.Invoke(p);
                fit = new TacticalFitResult(
                    p,
                    scoreGrid[s, j],
                    ipGrid[s, j],
                    oopGrid[s, j],
                    traitGrid[s, j],
                    hiddenGrid[s, j],
                    tacFam,
                    goodGrid[s, j],
                    badGrid[s, j]);
                totalSum += fit.TotalFit;
                assignedCount++;
            }
            assignments[s] = new BestXiAssignment(
                sc.SlotNumber,
                s,
                sc.IpCell,
                sc.IpRoleCode,
                sc.OopCell,
                sc.OopRoleCode,
                fit);
        }

        double avg = assignedCount > 0 ? totalSum / assignedCount : 0;
        return new BestXiResult(assignments, totalSum, avg, assignedCount);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    IReadOnlyList<TacticalFitResult> ScanSlot(
        IReadOnlyList<PlayerRecord> players,
        CompiledSlotProfile slot,
        TacticalMarketFilter filter,
        int maxResults,
        bool readFamiliarity,
        CancellationToken cancellationToken)
    {
        int total = players.Count;
        int heapCapacity = Math.Min(maxResults, total);
        if (heapCapacity <= 0) return [];

        SlotHeapItem[]? rented = heapCapacity > 128 ? new SlotHeapItem[heapCapacity] : null;
        Span<SlotHeapItem> heap = rented is not null ? rented.AsSpan(0, heapCapacity) : stackalloc SlotHeapItem[heapCapacity];
        int heapCount = 0;
        float minHeapScore = 0f;

        bool excludeWomen = !filter.IncludeWomen;
        var source = filter.Source;
        ulong myClub = filter.MyClubAddress ?? 0UL;
        if (source == TacticalPlayerSource.MyClub && myClub == 0UL)
            return [];

        bool hasMinCa = filter.MinCa is not null;
        short minCa = filter.MinCa ?? 0;
        bool hasMinPa = filter.MinPa is not null;
        short minPa = filter.MinPa ?? 0;
        bool hasMaxWage = filter.MaxWage is not null;
        long maxWage = filter.MaxWage ?? 0;
        bool hasMaxAge = filter.MaxAge is not null;
        int maxAge = filter.MaxAge ?? 0;

        DateOnly? effectiveDate = filter.GameDate;
        if (effectiveDate is null)
        {
            for (int i = 0; i < total; i++)
            {
                if (players[i].GameDate is { } gd) { effectiveDate = gd; break; }
            }
        }

        int dobCutoffPacked = int.MinValue;
        if (hasMaxAge)
        {
            if (effectiveDate is { } ed)
            {
                int cutoffYear = ed.Year - maxAge - 1;
                int cutoffDay = ed.Month == 2 && ed.Day == 28 && DateTime.IsLeapYear(cutoffYear) ? 29 : ed.Day;
                dobCutoffPacked = PackDate(cutoffYear, ed.Month, cutoffDay);
            }
            else
            {
                hasMaxAge = false;
            }
        }

        int expiryStartDay = effectiveDate?.DayNumber ?? int.MinValue;
        int expiryEndDay = effectiveDate is { } d ? d.AddMonths(6).DayNumber : int.MinValue;
        if (source == TacticalPlayerSource.ContractExpiring6Months && effectiveDate is null)
            return [];

        for (int i = 0; i < total; i++)
        {
            if ((i & 4095) == 0 && cancellationToken.CanBeCanceled)
                cancellationToken.ThrowIfCancellationRequested();

            var p = players[i];

            if (excludeWomen && (p.Gender == Offsets.Gender.Women || p.Club?.Gender == Offsets.Gender.Women))
                continue;

            if (hasMinCa && p.CurrentAbility < minCa) continue;
            if (hasMinPa && p.PotentialAbility < minPa) continue;

            var contract = p.Contract;
            if (source != TacticalPlayerSource.AllDb)
            {
                if (source == TacticalPlayerSource.MyClub)
                {
                    if (contract?.Club?.Address != myClub) continue;
                }
                else if (source == TacticalPlayerSource.FreeAgent)
                {
                    if (contract is not null) continue;
                }
                else if (source == TacticalPlayerSource.ContractExpiring6Months)
                {
                    if (contract?.Expires is not { } exp) continue;
                    int day = exp.DayNumber;
                    if (day < expiryStartDay || day > expiryEndDay) continue;
                }
            }

            if (hasMaxWage)
            {
                long wage = contract is not null ? contract.Wage : 0L;
                if (wage > maxWage) continue;
            }

            if (hasMaxAge)
            {
                if (p.DateOfBirth is not { } dob) continue;
                if (PackDate(dob.Year, dob.Month, dob.Day) <= dobCutoffPacked) continue;
            }

            if (!TacticalFitScorer.TryScore(
                slot,
                p,
                out float score,
                out float ipFit,
                out float oopFit,
                out float traitDelta,
                out float hiddenDelta,
                out ulong goodTraits,
                out ulong badTraits))
            {
                continue;
            }

            if (heapCount < heapCapacity)
            {
                HeapPush(heap, ref heapCount, new SlotHeapItem
                {
                    Index = i,
                    TotalFit = score,
                    IpFit = ipFit,
                    OopFit = oopFit,
                    TraitDelta = traitDelta,
                    HiddenDelta = hiddenDelta,
                    GoodTraits = goodTraits,
                    BadTraits = badTraits,
                    CurrentAbility = p.CurrentAbility,
                });
                if (heapCount == heapCapacity)
                    minHeapScore = heap[0].TotalFit;
            }
            else if (score > minHeapScore || (score == minHeapScore && p.CurrentAbility > heap[0].CurrentAbility))
            {
                HeapReplaceRoot(heap, heapCount, new SlotHeapItem
                {
                    Index = i,
                    TotalFit = score,
                    IpFit = ipFit,
                    OopFit = oopFit,
                    TraitDelta = traitDelta,
                    HiddenDelta = hiddenDelta,
                    GoodTraits = goodTraits,
                    BadTraits = badTraits,
                    CurrentAbility = p.CurrentAbility,
                });
                minHeapScore = heap[0].TotalFit;
            }
        }

        if (heapCount == 0) return [];

        var results = new TacticalFitResult[heapCount];
        for (int i = 0; i < heapCount; i++)
        {
            ref readonly var item = ref heap[i];
            var player = players[item.Index];
            double? tacFam = readFamiliarity ? tacticalFamiliarityReader?.Invoke(player) : null;
            results[i] = new TacticalFitResult(
                player,
                item.TotalFit,
                item.IpFit,
                item.OopFit,
                item.TraitDelta,
                item.HiddenDelta,
                tacFam,
                item.GoodTraits,
                item.BadTraits);
        }

        Array.Sort(results, static (a, b) =>
        {
            int c = b.TotalFit.CompareTo(a.TotalFit);
            if (c != 0) return c;
            c = b.Player.CurrentAbility.CompareTo(a.Player.CurrentAbility);
            if (c != 0) return c;
            return StringComparer.OrdinalIgnoreCase.Compare(a.Player.DisplayName, b.Player.DisplayName);
        });
        return results;
    }

    internal static int[] SolveHungarianMax(float[,] scoreGrid, bool[,] validGrid, int slotCount, int candCount)
    {
        const double MaxPossibleScore = 100.0;
        const double UnassignableCost = 1_000_000.0;

        int n = slotCount;
        int m = Math.Max(n, candCount);
        var cost = new double[n + 1, m + 1];

        for (int i = 1; i <= n; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                cost[i, j] = j <= candCount && validGrid[i - 1, j - 1]
                    ? MaxPossibleScore - scoreGrid[i - 1, j - 1]
                    : UnassignableCost;
            }
        }

        var u = new double[n + 1];
        var v = new double[m + 1];
        var p = new int[m + 1];
        var way = new int[m + 1];
        var minv = new double[m + 1];
        var used = new bool[m + 1];

        for (int i = 1; i <= n; i++)
        {
            p[0] = i;
            int j0 = 0;
            Array.Fill(minv, double.PositiveInfinity);
            Array.Clear(used);

            do
            {
                used[j0] = true;
                int i0 = p[j0];
                double delta = double.PositiveInfinity;
                int j1 = 0;

                for (int j = 1; j <= m; j++)
                {
                    if (used[j]) continue;
                    double cur = cost[i0, j] - u[i0] - v[j];
                    if (cur < minv[j])
                    {
                        minv[j] = cur;
                        way[j] = j0;
                    }
                    if (minv[j] < delta)
                    {
                        delta = minv[j];
                        j1 = j;
                    }
                }

                for (int j = 0; j <= m; j++)
                {
                    if (used[j])
                    {
                        u[p[j]] += delta;
                        v[j] -= delta;
                    }
                    else
                    {
                        minv[j] -= delta;
                    }
                }
                j0 = j1;
            } while (p[j0] != 0);

            do
            {
                int j1 = way[j0];
                p[j0] = p[j1];
                j0 = j1;
            } while (j0 != 0);
        }

        var result = new int[n];
        Array.Fill(result, -1);
        for (int j = 1; j <= m; j++)
        {
            int slotRow = p[j];
            if (slotRow > 0 && slotRow <= n && j <= candCount && validGrid[slotRow - 1, j - 1])
                result[slotRow - 1] = j - 1;
        }
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int PackDate(int year, int month, int day) => (year << 9) | (month << 5) | day;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool LessHeap(in SlotHeapItem a, in SlotHeapItem b) =>
        a.TotalFit < b.TotalFit || (a.TotalFit == b.TotalFit && a.CurrentAbility < b.CurrentAbility);

    static void HeapPush(Span<SlotHeapItem> heap, ref int count, in SlotHeapItem item)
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

    static void HeapReplaceRoot(Span<SlotHeapItem> heap, int count, in SlotHeapItem item)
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

    struct SlotHeapItem
    {
        public int Index;
        public float TotalFit;
        public float IpFit;
        public float OopFit;
        public float TraitDelta;
        public float HiddenDelta;
        public ulong GoodTraits;
        public ulong BadTraits;
        public short CurrentAbility;
    }
}
