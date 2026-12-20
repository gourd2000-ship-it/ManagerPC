using ManagerPC.Core;

namespace ManagerPC.Tests;

public class DecisionTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-21T10:00:00Z");

    [Fact]
    public void HomeworkCanRunWhenGeneralTimeIsExhausted()
    {
        Assert.Equal(OperatingMode.Homework, SessionDecision.Evaluate(false, false, Now.AddMinutes(30), 0, false, Now));
    }

    [Fact]
    public void HomeworkExpiresAtDeadline()
    {
        Assert.Equal(OperatingMode.Waiting, SessionDecision.Evaluate(false, false, Now, 0, true, Now));
    }

    [Fact]
    public void ManualStopAndFaultOverrideHomework()
    {
        Assert.Equal(OperatingMode.Waiting, SessionDecision.Evaluate(true, false, Now.AddMinutes(1), 100, true, Now));
        Assert.Equal(OperatingMode.Waiting, SessionDecision.Evaluate(false, true, Now.AddMinutes(1), 100, true, Now));
    }

    [Fact]
    public void GeneralModeRequiresTimeAndSchedule()
    {
        Assert.Equal(OperatingMode.General, SessionDecision.Evaluate(false, false, null, 1, true, Now));
        Assert.Equal(OperatingMode.Waiting, SessionDecision.Evaluate(false, false, null, 1, false, Now));
        Assert.Equal(OperatingMode.Waiting, SessionDecision.Evaluate(false, false, null, 0, true, Now));
    }
}
