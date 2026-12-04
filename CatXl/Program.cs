using System.Globalization;
using CatXl;

var culture = CultureInfo.InvariantCulture;
string Money(decimal v) => v.ToString("#,0", culture);

if (args.Contains("--selftest"))
{
    SelfTests.Run();
    return;
}

// ── 演示：台风"海燕"赔案分窗与摊回 ─────────────────────────────
var contract = SampleData.BuildContract();
var claims = SampleData.BuildClaims();

Console.WriteLine($"赔案总数: {claims.Count}  总损失: {Money(claims.Sum(c => c.Amount))}");
Console.WriteLine($"小时条款: 风灾 {contract.HoursClause[Peril.Wind].TotalHours}h / 洪水 {contract.HoursClause[Peril.Flood].TotalHours}h");
Console.WriteLine($"恢复条款: 每层最多恢复 {contract.Reinstatements.MaxReinstatements} 次, 费率 {contract.Reinstatements.Rate:P0} (pro-rata as to amount)");
Console.WriteLine();

var occurrences = new WindowOptimizer(contract).Optimize(claims);
var settlement = new RecoveryCalculator(contract).Settle(occurrences);

Console.WriteLine($"最优分窗: {occurrences.Count} 次事故");
Console.WriteLine(new string('─', 96));
foreach (var r in settlement.Occurrences)
{
    var o = r.Occurrence;
    Console.WriteLine($"事故 #{o.Sequence} [{o.Peril}] {o.WindowStart:MM-dd HH:mm} ~ {o.WindowEnd:MM-dd HH:mm}"
        + $"  赔案 {o.Claims.Count} 笔  损失 {Money(o.GrossLoss)}  摊回 {Money(r.GrossRecovery)}");
    foreach (var a in r.Layers)
        Console.WriteLine($"    {a.LayerName}: {Money(a.Amount)}");
}
Console.WriteLine(new string('─', 96));

decimal windowed = occurrences.Sum(o => o.GrossLoss);
Console.WriteLine($"入窗损失: {Money(windowed)}   未入窗(自留): {Money(claims.Sum(c => c.Amount) - windowed)}");
Console.WriteLine();
Console.WriteLine("分层结算:");
foreach (var s in settlement.LayerSettlements)
    Console.WriteLine($"  {s.LayerName}  累计摊回 {Money(s.Used)} / 累计额度 {Money(s.AggregateCapacity)}"
        + $"  动用恢复 {Money(s.ReinstatedAmount)}  恢复保费 {Money(s.ReinstatementPremium)}");
Console.WriteLine();
Console.WriteLine($"毛摊回:     {Money(settlement.GrossRecovery)}");
Console.WriteLine($"恢复保费: - {Money(settlement.TotalReinstatementPremium)}");
Console.WriteLine($"净摊回:     {Money(settlement.NetRecovery)}");
