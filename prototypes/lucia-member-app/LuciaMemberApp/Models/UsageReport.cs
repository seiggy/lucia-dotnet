namespace LuciaMemberApp.Models;

public sealed record UsageReport(UsageTotals Today, UsageTotals Month, decimal? DailyBudgetUsd, decimal? MonthlyBudgetUsd, List<UsageRecord> Recent, UsageBreakdown? Breakdown = null);
