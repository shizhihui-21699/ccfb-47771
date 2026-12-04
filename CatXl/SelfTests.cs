namespace CatXl;

/// <summary>内置自测（dotnet run -- --selftest），不依赖外部测试框架。</summary>
public static class SelfTests
{
    private static readonly DateTimeOffset T0 = new(2025, 9, 30, 0, 0, 0, TimeSpan.Zero);

    private static CatXlContract Contract(
        double windHours = 72, double floodHours = 168,
        decimal attachment = 100m, decimal limit = 100m,
        int reinstatements = 2, decimal premium = 10m, bool blockAll = true) => new()
    {
        HoursClause = new Dictionary<Peril, TimeSpan>
        {
            [Peril.Wind] = TimeSpan.FromHours(windHours),
            [Peril.Flood] = TimeSpan.FromHours(floodHours),
        },
        Layers = [new Layer("L1", attachment, limit, premium)],
        Reinstatements = new ReinstatementTerms(reinstatements, 1.0m),
        WindowsBlockAllPerils = blockAll,
    };

    private static Claim C(int hours, decimal amount, Peril p = Peril.Wind, string? id = null) =>
        new(id ?? $"c-{hours}-{amount}-{p}", T0.AddHours(hours), p, amount, "测试市");

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"FAILED: {name}");
        Console.WriteLine($"PASS  {name}");
    }

    public static void Run()
    {
        // 1. 72 小时内的一簇赔案 → 恰好一次事故
        {
            var claims = new[] { C(0, 50), C(10, 60), C(70, 40) };
            var occ = new WindowOptimizer(Contract()).Optimize(claims);
            Check(occ.Count == 1 && occ[0].GrossLoss == 150m, "72小时内一簇赔案合并为一次事故");
        }

        // 2. 相隔 10 天的两簇 → 两次事故
        {
            var claims = new[] { C(0, 150), C(240, 200) };
            var occ = new WindowOptimizer(Contract()).Optimize(claims);
            Check(occ.Count == 2 && occ[0].GrossLoss == 150m && occ[1].GrossLoss == 200m,
                "相隔10天的两簇赔案分为两次事故");
        }

        // 3. 窗长不超过小时条款、互不重叠、赔案不入两窗
        {
            var rng = new Random(7);
            var claims = Enumerable.Range(0, 200)
                .Select(i => C(rng.Next(0, 500), 10 + rng.Next(200),
                    rng.Next(2) == 0 ? Peril.Wind : Peril.Flood, $"x{i}"))
                .ToArray();
            var contract = Contract();
            var occ = new WindowOptimizer(contract).Optimize(claims);
            bool lengthOk = occ.All(o => o.WindowEnd - o.WindowStart == contract.HoursClause[o.Peril]);
            bool noOverlap = occ.Zip(occ.Skip(1)).All(p => p.First.WindowEnd <= p.Second.WindowStart);
            var ids = occ.SelectMany(o => o.Claims).Select(c => c.Id).ToArray();
            Check(lengthOk && noOverlap && ids.Length == ids.Distinct().Count(),
                "窗长=小时条款, 窗互不重叠, 赔案不入两窗");
            Check(occ.All(o => o.Claims.All(c => c.Peril == o.Peril)), "窗内赔案灾因与窗一致");
        }

        // 4. 窗内只算同灾因赔案（风灾窗不吸收洪水赔案）
        {
            // 洪水赔案 50 低于起赔点、不值得为其开窗，最优解是只开风灾窗
            var claims = new[] { C(0, 150, Peril.Wind), C(5, 50, Peril.Flood) };
            var occ = new WindowOptimizer(Contract()).Optimize(claims);
            var wind = occ.Single(o => o.Peril == Peril.Wind);
            Check(wind.GrossLoss == 150m, "风灾窗不吸收洪水赔案");
        }

        // 5. 恢复保费：两次事故各损失 250（每次摊满限额 100），限额 100、恢复 2 次、保费 10
        //    累计摊回 = 100 + 100 = 200，动用恢复 100，恢复保费 = 10 × 100/100 = 10
        {
            var claims = new[] { C(0, 250), C(200, 250) };
            var contract = Contract();
            var occ = new WindowOptimizer(contract).Optimize(claims);
            var s = new RecoveryCalculator(contract).Settle(occ);
            Check(s.GrossRecovery == 200m && s.TotalReinstatementPremium == 10m && s.NetRecovery == 190m,
                "恢复保费按动用恢复额度比例计收");
        }

        // 6. 累计额度封顶：限额 100、恢复 2 次 → 最多摊 300，超出部分截断
        {
            var claims = new[] { C(0, 250), C(200, 250), C(400, 250) };
            var contract = Contract();
            var occ = new WindowOptimizer(contract).Optimize(claims);
            var s = new RecoveryCalculator(contract).Settle(occ);
            Check(s.GrossRecovery == 300m && s.LayerSettlements[0].Used == 300m,
                "每层累计摊回不超过 限额×(1+恢复次数)");
        }

        // 7. 优化器与暴力枚举一致（小规模，验证 DP 最优性）
        {
            var rng = new Random(42);
            for (int trial = 0; trial < 30; trial++)
            {
                int n = 8;
                var claims = Enumerable.Range(0, n)
                    .Select(i => C(rng.Next(0, 200), 10 + rng.Next(150),
                        rng.Next(2) == 0 ? Peril.Wind : Peril.Flood, $"t{trial}-{i}"))
                    .ToArray();
                var contract = Contract();
                decimal dp = new WindowOptimizer(contract).Optimize(claims)
                    .Sum(o => contract.OccurrenceRecovery(o.GrossLoss));
                decimal brute = BruteForce(claims, contract);
                if (dp != brute)
                    throw new InvalidOperationException($"FAILED: DP={dp} 暴力={brute} (trial {trial})");
            }
            Console.WriteLine("PASS  分窗优化器与暴力枚举结果一致 (30 组随机小样)");
        }

        // 8. 各灾因独立时间轴时，风窗与洪窗可重叠
        {
            var claims = new[] { C(0, 150, Peril.Wind), C(10, 250, Peril.Flood) };
            var occ = new WindowOptimizer(Contract(blockAll: false)).Optimize(claims);
            Check(occ.Count == 2 && occ.Sum(o => o.GrossLoss) == 400m,
                "独立时间轴下风洪两窗可重叠");
        }

        Console.WriteLine("\n全部自测通过。");
    }

    /// <summary>
    /// 独立实现的暴力枚举：候选窗 = (某笔赔案时刻, 该笔灾因)，
    /// 枚举所有互不重叠的候选窗子集，取毛摊回最大者。
    /// </summary>
    private static decimal BruteForce(IReadOnlyList<Claim> claims, CatXlContract contract)
    {
        var sorted = claims.OrderBy(c => c.LossTime).ToArray();
        var candidates = sorted.Select(c =>
        {
            var end = c.LossTime + contract.HoursClause[c.Peril];
            decimal loss = sorted
                .Where(x => x.Peril == c.Peril && x.LossTime >= c.LossTime && x.LossTime < end)
                .Sum(x => x.Amount);
            return (start: c.LossTime, end, recovery: contract.OccurrenceRecovery(loss));
        }).ToArray();

        decimal best = 0m;
        var chosen = new List<int>();
        void Dfs(int idx, decimal total)
        {
            best = Math.Max(best, total);
            for (int i = idx; i < candidates.Length; i++)
            {
                if (chosen.Any(j => candidates[j].start < candidates[i].end && candidates[i].start < candidates[j].end))
                    continue;
                chosen.Add(i);
                Dfs(i + 1, total + candidates[i].recovery);
                chosen.RemoveAt(chosen.Count - 1);
            }
        }
        Dfs(0, 0m);
        return best;
    }
}
