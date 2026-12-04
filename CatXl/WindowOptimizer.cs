namespace CatXl;

/// <summary>
/// 分窗优化器：在"窗口互不重叠、窗口长度 = 该灾因小时条款、同一赔案不拆窗"
/// 的约束下，找出让毛摊回最大的分窗方案。
///
/// 方法：按出险时间排序后做动态规划。
///   dp[i] = 只考虑第 i 笔及以后赔案时的最大毛摊回。
///   转移：自留第 i 笔（dp[i+1]），
///         或以第 i 笔的出险时刻为窗起点开一个该灾因的窗
///         （窗内同灾因赔案求和 → 单事故摊回 + dp[窗后第一笔]）。
/// 起点只需枚举赔案出险时刻：把窗起点提前到窗内第一笔赔案之前，
/// 不会多覆盖任何赔案，只会白白挡住更多赔案入窗，必然不优。
/// 复杂度 O(n log n)，上千笔赔案无压力。
/// </summary>
public sealed class WindowOptimizer(CatXlContract contract)
{
    public IReadOnlyList<Occurrence> Optimize(IReadOnlyList<Claim> claims)
    {
        if (!contract.WindowsBlockAllPerils)
        {
            // 各灾因独立时间轴：分别优化后合并。
            return Enum.GetValues<Peril>()
                .SelectMany(p => OptimizeSingleTimeline(claims.Where(c => c.Peril == p).ToArray()))
                .OrderBy(o => o.WindowStart)
                .Select((o, i) => o with { Sequence = i + 1 })
                .ToArray();
        }
        return OptimizeSingleTimeline(claims);
    }

    private IReadOnlyList<Occurrence> OptimizeSingleTimeline(IReadOnlyList<Claim> claims)
    {
        var sorted = claims.OrderBy(c => c.LossTime).ToArray();
        int n = sorted.Length;
        if (n == 0) return [];

        var times = sorted.Select(c => c.LossTime).ToArray();
        var perils = Enum.GetValues<Peril>();

        // 各灾因赔款前缀和，O(1) 求任意区间某灾因的损失合计。
        var prefix = perils.ToDictionary(p => p, p =>
        {
            var ps = new decimal[n + 1];
            for (int i = 0; i < n; i++)
                ps[i + 1] = ps[i] + (sorted[i].Peril == p ? sorted[i].Amount : 0m);
            return ps;
        });

        var dp = new decimal[n + 1];
        var choiceNext = new int[n + 1];   // 下一状态下标
        var choicePeril = new Peril?[n + 1]; // null = 自留第 i 笔

        dp[n] = 0m;
        for (int i = n - 1; i >= 0; i--)
        {
            decimal best = dp[i + 1]; // 自留第 i 笔
            int bestNext = i + 1;
            Peril? bestPeril = null;

            // 以第 i 笔为窗起点开窗。窗起点只需取与第 i 笔相同灾因的时刻：
            // 开异灾因的窗等于把起点推迟到该灾因的下一笔，已被枚举覆盖。
            Peril p = sorted[i].Peril;
            var windowEnd = times[i] + contract.HoursClause[p];
            int j = LowerBound(times, windowEnd); // 窗后第一笔（任意灾因，窗互不重叠）
            decimal windowLoss = prefix[p][j] - prefix[p][i];
            decimal value = contract.OccurrenceRecovery(windowLoss) + dp[j];
            if (value > best) // 相等时偏向不开窗：少一个窗、少挡赔案
            {
                best = value;
                bestNext = j;
                bestPeril = p;
            }

            dp[i] = best;
            choiceNext[i] = bestNext;
            choicePeril[i] = bestPeril;
        }

        // 回溯构造事故序列
        var occurrences = new List<Occurrence>();
        int k = 0;
        while (k < n)
        {
            if (choicePeril[k] is { } p)
            {
                int j = choiceNext[k];
                var windowClaims = sorted[k..j].Where(c => c.Peril == p).ToArray();
                occurrences.Add(new Occurrence(
                    Sequence: occurrences.Count + 1,
                    Peril: p,
                    WindowStart: times[k],
                    WindowEnd: times[k] + contract.HoursClause[p],
                    Claims: windowClaims));
                k = j;
            }
            else
            {
                k++;
            }
        }
        return occurrences;
    }

    /// <summary>第一个 &gt;= value 的下标。</summary>
    private static int LowerBound(DateTimeOffset[] a, DateTimeOffset value)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (a[mid] < value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
