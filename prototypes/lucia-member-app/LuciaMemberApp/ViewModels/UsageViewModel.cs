using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

public partial class UsageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Usage";

    public override string Description => "Your budget, and where this month's spend went. Local models without prices count as free.";

    public override string IconKey => "IconGauge";

    public ObservableCollection<UsageRecord> Recent { get; } = [];

    [ObservableProperty]
    private UsageReport? _report;

    public bool HasReport => Report is not null;

    public string TodayCost => Money(Report?.Today.CostUsd);

    public string MonthCost => Money(Report?.Month.CostUsd);

    public string TodayLimit => Limit(Report?.DailyBudgetUsd, "today");

    public string MonthLimit => Limit(Report?.MonthlyBudgetUsd, "this month");

    public double TodayFraction => Fraction(Report?.Today.CostUsd, Report?.DailyBudgetUsd);

    public double MonthFraction => Fraction(Report?.Month.CostUsd, Report?.MonthlyBudgetUsd);

    public bool HasDailyBudget => Report?.DailyBudgetUsd is not null;

    public bool HasMonthlyBudget => Report?.MonthlyBudgetUsd is not null;

    public bool TodayOver => TodayFraction >= 1;

    public bool MonthOver => MonthFraction >= 1;

    public string TodayDetail => Detail(Report?.Today);

    public string MonthDetail => Detail(Report?.Month);

    public bool HasRecent => Recent.Count > 0;

    public string TodayLeft => Left(Report?.Today.CostUsd, Report?.DailyBudgetUsd, "today");

    public string MonthLeft => Left(Report?.Month.CostUsd, Report?.MonthlyBudgetUsd, "this month");

    public ObservableCollection<UsageSliceViewModel> Slices { get; } = [];

    public bool HasSlices => Slices.Count > 0;

    /// <summary>agents, chats, or models.</summary>
    [ObservableProperty]
    private string _breakdownBy = "agents";

    partial void OnBreakdownByChanged(string value) => ShowBreakdown();

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void SetBreakdown(string by) => BreakdownBy = by;

    private void ShowBreakdown()
    {
        Slices.Clear();
        var breakdown = Report?.Breakdown;
        var slices = BreakdownBy switch
        {
            "chats" => breakdown?.Chats,
            "models" => breakdown?.Models,
            _ => breakdown?.Agents,
        } ?? [];
        foreach (var slice in slices)
        {
            Slices.Add(new UsageSliceViewModel(slice, Report!.Month.CostUsd, BreakdownBy == "agents"));
        }
        OnPropertyChanged(nameof(HasSlices));
    }

    partial void OnReportChanged(UsageReport? value) => OnPropertyChanged(string.Empty);

    protected override async Task LoadAsync()
    {
        var report = await Client.GetUsageAsync();
        Recent.Clear();
        foreach (var record in report.Recent)
        {
            Recent.Add(record);
        }
        Report = report;
        ShowBreakdown();
    }

    private static string Money(decimal? value) => (value ?? 0).ToString("$0.00##", CultureInfo.InvariantCulture);

    private static string Limit(decimal? budget, string period) =>
        budget is { } b ? $"of {Money(b)} {period}" : $"No limit {period}";

    private static string Left(decimal? spent, decimal? budget, string period) => budget is { } b
        ? (b - (spent ?? 0)) is var left and > 0 ? $"{Money(left)} left {period}" : $"Budget used up {period}"
        : string.Empty;

    private static double Fraction(decimal? spent, decimal? budget) =>
        budget is > 0 ? Math.Min(1, (double)((spent ?? 0) / budget.Value)) : 0;

    private static string Detail(UsageTotals? totals) => totals is null
        ? string.Empty
        : $"{totals.Calls:N0} calls  ·  {totals.InputTokens + totals.OutputTokens:N0} tokens";
}
