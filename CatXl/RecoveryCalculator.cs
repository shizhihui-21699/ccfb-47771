namespace CatXl;

/// <summary>一次事故在某层的摊回明细。</summary>
public sealed record LayerAllocation(string LayerName, decimal Amount);

public sealed record OccurrenceResult(
    Occurrence Occurrence,
    IReadOnlyList<LayerAllocation> Layers,
    decimal GrossRecovery);

public sealed record LayerSettlement(
    string LayerName,
    decimal Limit,
    decimal AggregateCapacity,   // Limit × (1 + 恢复次数)
    decimal Used,                // 累计已摊
    decimal ReinstatedAmount,    // 超出首个限额、实际动用恢复额度的部分
    decimal ReinstatementPremium);

public sealed record SettlementResult(
    IReadOnlyList<OccurrenceResult> Occurrences,
    IReadOnlyList<LayerSettlement> LayerSettlements,
    decimal GrossRecovery,
    decimal TotalReinstatementPremium,
    decimal NetRecovery);

/// <summary>
/// 摊回计算：把优化得到的事故序列按出险顺序过一遍分层合同。
/// 每层累计额度 = 限额 × (1 + 恢复次数)；事故摊回超过剩余累计额度时截断。
/// 恢复保费按"已动用恢复额度 / 限额"的比例计收（pro-rata as to amount）：
///   恢复保费 = 层保费 × 费率 × min(max(累计已摊 - 限额, 0), 恢复次数 × 限额) / 限额
/// </summary>
public sealed class RecoveryCalculator(CatXlContract contract)
{
    public SettlementResult Settle(IReadOnlyList<Occurrence> occurrences)
    {
        var ordered = occurrences.OrderBy(o => o.WindowStart).ToArray();
        var remaining = contract.Layers.ToDictionary(
            l => l.Name,
            l => l.Limit * (1 + contract.Reinstatements.MaxReinstatements));
        var used = contract.Layers.ToDictionary(l => l.Name, _ => 0m);

        var occurrenceResults = new List<OccurrenceResult>();
        foreach (var occ in ordered)
        {
            var allocations = new List<LayerAllocation>();
            decimal gross = 0m;
            foreach (var layer in contract.Layers)
            {
                decimal ideal = layer.RecoveryFor(occ.GrossLoss);
                decimal allowed = Math.Min(ideal, remaining[layer.Name]);
                if (allowed > 0m)
                {
                    allocations.Add(new LayerAllocation(layer.Name, allowed));
                    remaining[layer.Name] -= allowed;
                    used[layer.Name] += allowed;
                    gross += allowed;
                }
            }
            occurrenceResults.Add(new OccurrenceResult(occ, allocations, gross));
        }

        var layerSettlements = new List<LayerSettlement>();
        decimal totalReinstatementPremium = 0m;
        foreach (var layer in contract.Layers)
        {
            decimal capacity = layer.Limit * (1 + contract.Reinstatements.MaxReinstatements);
            decimal reinstated = Math.Min(
                Math.Max(used[layer.Name] - layer.Limit, 0m),
                layer.Limit * contract.Reinstatements.MaxReinstatements);
            decimal premium = layer.Limit == 0m
                ? 0m
                : layer.AnnualPremium * contract.Reinstatements.Rate * (reinstated / layer.Limit);
            totalReinstatementPremium += premium;
            layerSettlements.Add(new LayerSettlement(
                layer.Name, layer.Limit, capacity, used[layer.Name], reinstated, premium));
        }

        decimal grossRecovery = occurrenceResults.Sum(o => o.GrossRecovery);
        return new SettlementResult(
            occurrenceResults,
            layerSettlements,
            grossRecovery,
            totalReinstatementPremium,
            grossRecovery - totalReinstatementPremium);
    }
}
