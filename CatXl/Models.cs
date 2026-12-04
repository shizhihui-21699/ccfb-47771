namespace CatXl;

/// <summary>灾因。风灾与洪水适用不同的小时条款。</summary>
public enum Peril
{
    Wind,
    Flood,
}

/// <summary>一笔赔案。同一赔案不可拆分进两个事故窗口。</summary>
public sealed record Claim(
    string Id,
    DateTimeOffset LossTime,
    Peril Peril,
    decimal Amount,
    string Location);

/// <summary>
/// 超赔层：Attachment 起赔点，Limit 限额（每次事故），
/// AnnualPremium 该层保费（用于计算恢复保费）。
/// </summary>
public sealed record Layer(string Name, decimal Attachment, decimal Limit, decimal AnnualPremium)
{
    /// <summary>单次事故损失在该层的摊回（不考虑累计限额）。</summary>
    public decimal RecoveryFor(decimal occurrenceLoss) =>
        Math.Min(Math.Max(occurrenceLoss - Attachment, 0m), Limit);
}

/// <summary>
/// 恢复条款：MaxReinstatements 为最多恢复次数（本合同为 2，即每层累计额度 = 限额 × 3），
/// Rate 为恢复保费费率（1.0 = 100%，按恢复金额比例计收，即 pro-rata as to amount）。
/// </summary>
public sealed record ReinstatementTerms(int MaxReinstatements, decimal Rate);

/// <summary>巨灾超赔合同。</summary>
public sealed class CatXlContract
{
    /// <summary>各灾因的小时条款（如 Wind=72h, Flood=168h）。</summary>
    public required IReadOnlyDictionary<Peril, TimeSpan> HoursClause { get; init; }

    /// <summary>分层，须按起赔点从低到高排列。</summary>
    public required IReadOnlyList<Layer> Layers { get; init; }

    public ReinstatementTerms Reinstatements { get; init; } = new(MaxReinstatements: 2, Rate: 1.0m);

    /// <summary>
    /// true：所有事故窗口在同一时间轴上互不重叠（一个风灾窗会挡住同期洪水赔案入窗）；
    /// false：各灾因独立时间轴，风窗与洪窗可以重叠。
    /// </summary>
    public bool WindowsBlockAllPerils { get; init; } = true;

    /// <summary>单次事故总损失在全合同下的毛摊回（假设各层累计额度充足）。</summary>
    public decimal OccurrenceRecovery(decimal occurrenceLoss) =>
        Layers.Sum(l => l.RecoveryFor(occurrenceLoss));
}

/// <summary>一次事故：一个时间窗 + 落入其中的同灾因赔案。</summary>
public sealed record Occurrence(
    int Sequence,
    Peril Peril,
    DateTimeOffset WindowStart,
    DateTimeOffset WindowEnd,
    IReadOnlyList<Claim> Claims)
{
    public decimal GrossLoss { get; } = Claims.Sum(c => c.Amount);
}
