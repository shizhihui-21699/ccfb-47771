namespace CatXl;

/// <summary>构造一场合成台风的赔案样本（确定性随机种子，便于复现）。</summary>
public static class SampleData
{
    private static readonly string[] Cities =
        ["临海市", "云港市", "澄江县", "潮安区", "望海镇", "岚山乡", "沙堤街道", "雁回县"];

    public static CatXlContract BuildContract() => new()
    {
        HoursClause = new Dictionary<Peril, TimeSpan>
        {
            [Peril.Wind] = TimeSpan.FromHours(72),
            [Peril.Flood] = TimeSpan.FromHours(168),
        },
        Layers =
        [
            new Layer("第一层  50m xs 50m",  Attachment:  50_000_000m, Limit:  50_000_000m, AnnualPremium:  6_000_000m),
            new Layer("第二层 100m xs 100m", Attachment: 100_000_000m, Limit: 100_000_000m, AnnualPremium:  8_000_000m),
            new Layer("第三层 200m xs 300m", Attachment: 200_000_000m, Limit: 300_000_000m, AnnualPremium: 10_000_000m),
        ],
        Reinstatements = new ReinstatementTerms(MaxReinstatements: 2, Rate: 1.0m),
        WindowsBlockAllPerils = true,
    };

    /// <summary>
    /// 台风"海燕"：9/30 登陆。风灾赔案分三波（外围雨带 / 眼墙 / 尾部），
    /// 洪水赔案滞后 1~3 天、拖尾更长。共约 1200 笔。
    /// </summary>
    public static IReadOnlyList<Claim> BuildClaims()
    {
        var rng = new Random(20250930);
        var landfall = new DateTimeOffset(2025, 9, 30, 14, 0, 0, TimeSpan.FromHours(8));
        var claims = new List<Claim>();
        int seq = 0;

        void AddWave(Peril peril, double startHours, double endHours, int count, double meanAmount)
        {
            for (int i = 0; i < count; i++)
            {
                double h = startHours + rng.NextDouble() * (endHours - startHours);
                // 对数正态-ish 金额，少量大案
                double amount = meanAmount * Math.Exp((rng.NextDouble() - 0.5) * 2.2);
                if (rng.NextDouble() < 0.02) amount *= 12; // 2% 大案
                claims.Add(new Claim(
                    Id: $"TY2025-{++seq:D5}",
                    LossTime: landfall.AddHours(h),
                    Peril: peril,
                    Amount: Math.Round((decimal)amount, 2),
                    Location: Cities[rng.Next(Cities.Length)]));
            }
        }

        AddWave(Peril.Wind,   0,  26, 320,   180_000); // 外围雨带
        AddWave(Peril.Wind,  30,  58, 300,   520_000); // 眼墙，强度最大
        AddWave(Peril.Wind,  62,  96, 180,   120_000); // 尾部
        AddWave(Peril.Flood, 24,  90, 260,   350_000); // 暴雨内涝
        AddWave(Peril.Flood, 96, 190, 140,   200_000); // 江河漫溢，拖尾

        return claims.OrderBy(c => c.LossTime).ToArray();
    }
}
