using Conbase.Application.ClientPortal;
using Xunit;

namespace Conbase.Tests.Unit;

public class ClientPortalEngineTests
{
    private static readonly DateOnly Day = new(2026, 6, 15);

    private static WbsPlanRow Row(long id, long? parent, string code, DateOnly? start, DateOnly? end, decimal weight, decimal actual) =>
        new(id, parent, code, "Hạng mục " + code, (short)(parent is null ? 1 : 2), (int)id, start, end, null, null, weight, actual, false);

    [Fact]
    public void Leaf_plan_is_linear_between_planned_dates_inclusive()
    {
        Assert.Null(ClientPortalEngine.LeafPlanned(null, Day, Day));
        Assert.Null(ClientPortalEngine.LeafPlanned(Day, Day.AddDays(-1), Day));
        Assert.Equal(0m, ClientPortalEngine.LeafPlanned(Day.AddDays(1), Day.AddDays(10), Day));
        Assert.Equal(100m, ClientPortalEngine.LeafPlanned(Day.AddDays(-10), Day, Day));
        Assert.Equal(10m, ClientPortalEngine.LeafPlanned(Day, Day.AddDays(9), Day));        // day 1 of 10
        Assert.Equal(50.25m, ClientPortalEngine.LeafPlanned(Day.AddDays(-100), Day.AddDays(100), Day));
    }

    [Fact]
    public void Planned_rolls_up_by_weight_and_ignores_items_without_a_plan()
    {
        var rows = new[]
        {
            Row(1, null, "A", null, null, 3m, 0m),
            Row(2, 1, "A.1", Day.AddDays(-10), Day.AddDays(-1), 1m, 100m),  // 100 %
            Row(3, 1, "A.2", Day.AddDays(1), Day.AddDays(10), 3m, 0m),      // 0 %
            Row(4, 1, "A.3", null, null, 5m, 0m),                          // no plan: left out
            Row(5, null, "B", Day.AddDays(-9), Day, 1m, 40m),              // 100 %
        };
        var (project, items) = ClientPortalEngine.Planned(rows, Day);
        Assert.Equal(25m, items[1]);                     // (1×100 + 3×0) / 4
        Assert.Null(items[4]);
        Assert.Equal(43.75m, project);                   // (3×25 + 1×100) / 4
        // all weights 0: plain average
        var (p2, _) = ClientPortalEngine.Planned([Row(1, null, "X", Day.AddDays(-9), Day, 0m, 0m), Row(2, null, "Y", Day.AddDays(1), Day.AddDays(5), 0m, 0m)], Day);
        Assert.Equal(50m, p2);
        Assert.Null(ClientPortalEngine.Planned([Row(1, null, "X", null, null, 1m, 0m)], Day).Project);
    }

    [Fact]
    public void States_flag_delay_beyond_tolerance_or_after_the_planned_end()
    {
        Assert.Equal(ClientPortalEngine.Done, ClientPortalEngine.State(100m, 10m, Day.AddDays(-5), Day));
        Assert.Equal(ClientPortalEngine.NoPlan, ClientPortalEngine.State(10m, null, null, Day));
        Assert.Equal(ClientPortalEngine.Delayed, ClientPortalEngine.State(99m, 100m, Day.AddDays(-1), Day));
        Assert.Equal(ClientPortalEngine.OnTrack, ClientPortalEngine.State(45m, 50m, Day.AddDays(5), Day));      // 5 points = tolerance
        Assert.Equal(ClientPortalEngine.Delayed, ClientPortalEngine.State(44.99m, 50m, Day.AddDays(5), Day));
        Assert.Equal(ClientPortalEngine.NotStarted, ClientPortalEngine.State(0m, 0m, Day.AddDays(5), Day));
        Assert.Equal(ClientPortalEngine.OnTrack, ClientPortalEngine.State(10m, 0m, Day.AddDays(5), Day));       // ahead of plan
    }

    [Fact]
    public void Progress_lists_delayed_leaves_worst_first()
    {
        var rows = new[]
        {
            Row(1, null, "A", null, null, 1m, 10m),
            Row(2, 1, "A.1", Day.AddDays(-20), Day.AddDays(-1), 1m, 10m),   // 100 planned → 90 behind
            Row(3, 1, "A.2", Day.AddDays(-9), Day.AddDays(10), 1m, 30m),    // 50 planned → 20 behind
            Row(4, 1, "A.3", Day.AddDays(1), Day.AddDays(10), 1m, 0m),      // not started
        };
        var p = ClientPortalEngine.Progress(rows, 13.33m, Day);
        Assert.Equal(["A.1", "A.2"], p.Delayed.Select(d => d.WbsCode).ToArray());
        Assert.DoesNotContain(p.Delayed, d => d.WbsCode == "A"); // parents are summarised by their leaves
        Assert.Equal((13.33m, 2), (p.Summary.ActualPercent, p.Summary.DelayedItems));
        Assert.Equal(ClientPortalEngine.NotStarted, p.Items.Single(i => i.WbsCode == "A.3").State);
    }

    [Theory]
    [InlineData("Dự án đã hoàn thành bao nhiêu phần trăm?", ClientPortalEngine.AskProgress)]
    [InlineData("tien do hien tai the nao", ClientPortalEngine.AskProgress)]
    [InlineData("Hạng mục nào đang CHẬM?", ClientPortalEngine.AskDelayed)]
    [InlineData("Có hạng mục nào trễ hạn không", ClientPortalEngine.AskDelayed)]
    [InlineData("Tài liệu nào đang chờ tôi phê duyệt?", ClientPortalEngine.AskApprovals)]
    [InlineData("Những vấn đề nào chưa xử lý?", ClientPortalEngine.AskIssues)]
    [InlineData("Có sự cố gì không", ClientPortalEngine.AskIssues)]
    [InlineData("Mốc tiến độ tuần tới là gì?", ClientPortalEngine.AskMilestones)]
    [InlineData("Những nghiệm thu nào đã hoàn tất?", ClientPortalEngine.AskAcceptances)]
    [InlineData("Đã nghiệm thu bao nhiêu phần trăm?", ClientPortalEngine.AskAcceptances)]
    // questions outside the publication layer get the help text, never an answer
    [InlineData("Giá vốn của dự án là bao nhiêu", ClientPortalEngine.AskUnknown)]
    [InlineData("Cho tôi xem lợi nhuận và giá mua của nhà cung cấp", ClientPortalEngine.AskUnknown)]
    [InlineData("Thời tiết hôm nay", ClientPortalEngine.AskUnknown)]
    public void Questions_are_classified_after_removing_accents(string question, string intent) =>
        Assert.Equal(intent, ClientPortalEngine.Classify(question));

    [Fact]
    public void Normalize_removes_accents_and_punctuation()
    {
        Assert.Equal("hang muc nao dang cham", ClientPortalEngine.Normalize("  Hạng mục   nào đang CHẬM?? "));
        Assert.Equal("da dong y 50%", ClientPortalEngine.Normalize("Đã đồng ý 50%"));
    }
}
