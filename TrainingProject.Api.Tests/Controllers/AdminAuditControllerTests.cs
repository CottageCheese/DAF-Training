using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TrainingProject.Api.Controllers;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Controllers;

public class AdminAuditControllerTests : ApiTestBase
{
    private AdminAuditController CreateSut() => new(Db)
    {
        // Controller writes X-Total-Count to Response.Headers; needs an HttpContext in unit tests.
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
    };

    [Fact]
    public async Task GetTrainingAuditLog_ReturnsEntries_OrderedByRecordedAtDesc()
    {
        var older = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var newer = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        Db.TrainingAuditLogs.AddRange(
            MakeLog(attemptId: 1, recordedAt: older, title: "Old"),
            MakeLog(attemptId: 2, recordedAt: newer, title: "New"));
        await Db.SaveChangesAsync();

        var result = await CreateSut().GetTrainingAuditLog();

        var items = ExtractList(result);
        items.Should().HaveCount(2);
        items[0].AttemptId.Should().Be(2);
        items[0].TrainingTitle.Should().Be("New");
        items[1].AttemptId.Should().Be(1);
    }

    [Fact]
    public async Task GetTrainingAuditLog_EmptyTable_ReturnsEmptyList()
    {
        var result = await CreateSut().GetTrainingAuditLog();

        ExtractList(result).Should().BeEmpty();
    }

    [Fact]
    public async Task GetTrainingAuditLog_RespectsTakeParameter()
    {
        for (var i = 1; i <= 5; i++)
            Db.TrainingAuditLogs.Add(MakeLog(i, DateTime.UtcNow.AddMinutes(i)));
        await Db.SaveChangesAsync();

        var result = await CreateSut().GetTrainingAuditLog(take: 3);

        ExtractList(result).Should().HaveCount(3);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(5000, 1000)]
    public async Task GetTrainingAuditLog_ClampsTake(int requested, int expectedMax)
    {
        for (var i = 1; i <= 2; i++)
            Db.TrainingAuditLogs.Add(MakeLog(i, DateTime.UtcNow.AddMinutes(i)));
        await Db.SaveChangesAsync();

        var result = await CreateSut().GetTrainingAuditLog(take: requested);
        var items = ExtractList(result);

        items.Count.Should().BeLessThanOrEqualTo(expectedMax);
        items.Count.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task GetTrainingAuditLog_ProjectsAllFields()
    {
        var recordedAt = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var completedAt = recordedAt.AddMinutes(-1);
        Db.TrainingAuditLogs.Add(new TrainingAuditLog
        {
            AttemptId = 42,
            TrainingId = 7,
            TrainingTitle = "Fire Safety",
            UserId = "u-1",
            UserDisplayName = "Alice",
            Score = 8,
            TotalQuestions = 10,
            Percentage = 80,
            Passed = true,
            CompletedAt = completedAt,
            RecordedAt = recordedAt
        });
        await Db.SaveChangesAsync();

        var items = ExtractList(await CreateSut().GetTrainingAuditLog());
        var one = items.Single();

        one.AttemptId.Should().Be(42);
        one.TrainingId.Should().Be(7);
        one.TrainingTitle.Should().Be("Fire Safety");
        one.UserDisplayName.Should().Be("Alice");
        one.Score.Should().Be(8);
        one.TotalQuestions.Should().Be(10);
        one.Percentage.Should().Be(80);
        one.Passed.Should().BeTrue();
        one.CompletedAt.Should().Be(completedAt);
        one.RecordedAt.Should().Be(recordedAt);
    }

    private static TrainingAuditLog MakeLog(int attemptId, DateTime recordedAt, string title = "T") => new()
    {
        AttemptId = attemptId,
        TrainingId = 1,
        TrainingTitle = title,
        UserId = "u",
        UserDisplayName = "U",
        Score = 1,
        TotalQuestions = 1,
        Percentage = 100,
        Passed = true,
        CompletedAt = recordedAt,
        RecordedAt = recordedAt
    };

    private static List<TrainingAuditLogViewModel> ExtractList(IActionResult result)
    {
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        return ok.Value.Should().BeAssignableTo<List<TrainingAuditLogViewModel>>().Subject;
    }
}
