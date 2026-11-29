using System.Text.Json;
using GoymenERP.Api.Ai.Commands;
using GoymenERP.Modules.Work.Domain;

namespace GoymenERP.Api.IntegrationTests;

public sealed class WorkAiCommandToolContractTests
{
    private static readonly string Id = Guid.NewGuid().ToString("D");
    [Fact]
    public void Three_strict_inputs_preserve_native_text_versions_and_actual_UTC_dates()
    {
        var create = JsonSerializer.Serialize(new { title = "SENTETIK", details = (string?)null, assigneeUserId = Id,
            dueAtUtc = "2026-12-01T08:00:00.000Z", recordType = (string?)null, recordId = (string?)null });
        Assert.True(WorkAiCommandToolV1.TryInput(WorkAiCommandFamilyV1.CreateTask, create, out var task));
        Assert.Equal(TimeSpan.Zero, Assert.IsType<WorkAiCreateTaskV1>(task).Request.DueAtUtc.Offset);
        Assert.True(WorkAiCommandToolV1.TryInput(WorkAiCommandFamilyV1.AddNote,
            JsonSerializer.Serialize(new { recordType = "sales-order-draft", recordId = Id, body = "SENTETIK" }), out _));
        Assert.True(WorkAiCommandToolV1.TryInput(WorkAiCommandFamilyV1.CompletePersonalTask,
            JsonSerializer.Serialize(new { taskId = Id, expectedVersion = "9007199254740993" }), out var complete));
        Assert.Equal("9007199254740993", Assert.IsType<WorkAiCompleteTaskV1>(complete).ExpectedVersion);
    }
    [Theory]
    [InlineData("2026-12-01T08:00:00")]
    [InlineData("2026-12-01T08:00:00+03:00")]
    [InlineData("2026-12-01")]
    public void Task_date_requires_explicit_UTC_independent_of_host_timezone(string due)
        => Assert.False(WorkAiCommandToolV1.TryInput(WorkAiCommandFamilyV1.CreateTask,
            JsonSerializer.Serialize(new { title = "SENTETIK", details = (string?)null, assigneeUserId = Id,
                dueAtUtc = due, recordType = (string?)null, recordId = (string?)null }), out _));

    [Theory]
    [InlineData("work.task-create.v1", true)]
    [InlineData("work.record-note-add.v1", true)]
    [InlineData("work.personal-task-complete.v1", true)]
    [InlineData("work.task.approve.v1", false)]
    [InlineData("email.send.v1", false)]
    [InlineData(null, false)]
    public void Work_routes_admit_only_the_three_exact_native_families(string? toolId, bool allowed)
        => Assert.Equal(allowed, WorkAiCommandToolV1.TryFamily(toolId, out _));

    [Theory]
    [InlineData("{\"taskId\":\"ID\",\"expectedVersion\":1}")]
    [InlineData("{\"taskId\":\"ID\",\"expectedVersion\":\"01\"}")]
    [InlineData("{\"taskId\":\"ID\",\"expectedVersion\":\"1\",\"companyId\":\"ID\"}")]
    [InlineData("{\"taskId\":\"ID\",\"expectedVersion\":\"1\",\"expectedVersion\":\"1\"}")]
    [InlineData("{\"taskId\":\"ID\",\"expectedVersion\":\"9223372036854775807\"}")]
    public void Numeric_ambiguous_unknown_and_duplicate_fields_fail_closed(string raw)
        => Assert.False(WorkAiCommandToolV1.TryInput(WorkAiCommandFamilyV1.CompletePersonalTask, raw.Replace("ID", Id), out _));
}
