using System.IO;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;
using Xunit;

namespace InternalManagement.DesktopTests;

public sealed class EducationReviewTests
{
    private static readonly DateTime Now = new(2026, 10, 18, 6, 0, 0, DateTimeKind.Utc);

    internal static ApiClient.TuitionReview TuitionSample(Guid? actor = null)
    {
        var a = new ApiClient.TuitionClass(Guid.NewGuid(), "K18", "Tiếng Trung sơ cấp", Now.AddDays(4), 2, true);
        var b = new ApiClient.TuitionClass(Guid.NewGuid(), "K20", "Luyện thi HSK 4", Now.AddDays(60), 12, true);
        var profile = Guid.NewGuid();
        ApiClient.TuitionEnrollment Row(ApiClient.TuitionClass cls, string name, string code, decimal owed, DateTime? due, bool linked)
        {
            var id = Guid.NewGuid();
            return new(linked ? profile : id, linked, name == "Nguyễn Thu Hà", code, 4_000_000, 200_000,
                new(id, id, cls.Id, name, cls.Name, 3_800_000, 3_800_000 - owed, 0, owed, due,
                    owed > 0 ? "Open" : "Paid", ""), [new(Guid.NewGuid(), Now.AddDays(-10), "Thu học phí", 3_800_000 - owed)]);
        }
        return new(Guid.NewGuid(), actor, Now,
        [
            Row(a, "Nguyễn Thu Hà", "HV001", 1_250_000, Now.AddDays(-2), true),
            Row(b, "Nguyễn Thu Hà", "HV001", 600_000, Now.AddHours(-5), true),
            Row(b, "Nguyễn Thu Hà", "HV103", 900_000, null, false),
            Row(b, "Hồ Minh Anh", "HV024", 0, Now.AddDays(-3), false),
            Row(b, "Đỗ Hồng Nhung", "HV206", 2_000_000, Now.AddDays(7), false)
        ], [a, b]);
    }

    [Fact]
    public void Tuition_SeparatesProfilesAndRemembersOnlyOutstandingFollowUps()
    {
        var dir = Directory.CreateTempSubdirectory("moly-review-");
        try
        {
            var data = TuitionSample(Guid.NewGuid());
            var model = new TuitionReviewModel(data, null, dir.FullName);
            Assert.Equal(2, model.Profile.Count());
            Assert.Equal(1_850_000, model.Profile.Sum(x => x.Balance.OutstandingAmount));
            model.Mode = 5;
            Assert.Equal(3, model.Rows.Count);
            model.Mode = 4;
            Assert.Equal("HV103", Assert.Single(model.Rows).Item.StudentCode);
            model.Mode = 3;
            Assert.Single(model.Rows);
            Assert.DoesNotContain("đã quá hạn", model.Preview);
            model.Mode = 2;
            Assert.Single(model.Rows);
            Assert.Contains("đã quá hạn", model.Preview);
            model.Mode = 6;
            var id = Assert.Single(model.Rows).Balance.StudentId;
            model.Note = "Gọi lại buổi chiều";
            model.FollowUp = Now.Date;
            model.Save(false);
            model = new TuitionReviewModel(data, null, dir.FullName) { Mode = 7 };
            Assert.Equal(id, Assert.Single(model.Rows).Balance.StudentId);
            model.Save(true);
            Assert.Empty(model.Rows);
            model = new TuitionReviewModel(data, id, dir.FullName);
            Assert.NotNull(model.Selected?.Note?.ContactedAtUtc);
            Assert.Equal("Gọi lại buổi chiều", model.Note);
            model.Search = "HV024";
            Assert.False(model.CanContact);
            model.Mode = 1;
            Assert.Empty(model.Rows);
            Assert.Null(model.Selected);
        }
        finally { dir.Delete(true); }
    }

    internal static TeacherReviewModel TeacherSample()
    {
        var teacher = new ApiClient.FinanceTeacherCostItem(Guid.NewGuid(), "Trần Quang Minh", 400000, 0, 300000, 0, 0, 0, 100000);
        var start = new DateTime(2026, 9, 30, 17, 30, 0, DateTimeKind.Utc);
        var lesson = new ApiClient.FinanceMolyTeacherSessionItem(Guid.NewGuid(), teacher.EmployeeId, 1, teacher.TeacherName,
            null, null, "source", 5, "Tiếng Trung K18", "substitute", "1", 1, "Buổi 1", start, start.AddHours(2),
            "completed", true, 2, 200000, 400000, 400000, 0, 0, "pending", null, Now, AttendanceRequired: true,
            CustomAmount: 400000, SessionOverrideNote: "Đổi giờ dạy", AllocatedAmount: 300000);
        var original = lesson with { SnapshotId = Guid.NewGuid(), StartTime = start.AddDays(-2), SyncedAt = Now.AddDays(-1) };
        var cancelled = lesson with { SnapshotId = Guid.NewGuid(), SessionLmsId = 2, SessionTitle = "Buổi 2", Status = "cancelled" };
        var payout = new ApiClient.FinanceTeacherPayoutHistoryItem(Guid.NewGuid(), "PC-0001", teacher.EmployeeId,
            teacher.TeacherName, null, null, null, null, null, null, 1, "10/2026", 400000, 0, 0, 400000, 0,
            250000, 50000, 100000, "partial", "BankTransfer", "REF-01", Now.AddMonths(1), "Chi lương",
            null, null, null, "Synced", null, null, null);
        var report = new ApiClient.FinanceWorkspaceReportItem(start, Now.AddMonths(2), 0, 0, 0, 0, [], [], [teacher], [])
        {
            AsOf = Now, TeacherSessionDetails = [original, lesson, lesson], CancelledTeacherSessions = [cancelled],
            TeacherPaymentHistories = [payout], TeacherSettlementLinks = [new(payout.Id, lesson.SnapshotId, 300000)]
        };
        return new(report, teacher, Now);
    }

    [Fact]
    public void Teacher_ReconcilesChangesCancellationAndPaymentInAnotherMonth()
    {
        var model = TeacherSample();
        Assert.Equal(2, model.Lessons.Count);
        Assert.Equal(0, model.Lessons.Single(l => l.Cancelled).Earned);
        var taught = model.Lessons.Single(l => !l.Cancelled);
        Assert.True(taught.MissingAttendance);
        Assert.Equal("Dạy thay", taught.Session.RoleLabel);
        Assert.Contains("Đổi giờ", taught.Adjustment);
        Assert.Equal(400000, taught.Earned);
        Assert.Equal(100000, taught.Outstanding);
        Assert.Equal(taught.Settled, Assert.Single(model.Payouts).Allocated);
        Assert.False(model.Payouts.Single().InMonth);
        model.OnlySelected = true;
        model.Selected = model.Lessons.Single(l => l.Cancelled);
        Assert.Empty(model.Payouts);
        model.OnlySelected = false;
        model.Move(-1);
        Assert.Empty(model.Lessons);
        model.Move(2);
        Assert.Equal(0, Assert.Single(model.Payouts).Allocated);
        Assert.True(model.Payouts.Single().InMonth);
    }
}
