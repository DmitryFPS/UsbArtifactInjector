using UsbArtifactInjector.Models;
using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

public sealed class InjectionOrchestratorTests
{
    [Theory]
    [InlineData(InjectionDepth.RegistryOnly, 1)]
    [InlineData(InjectionDepth.RegistryAndSetupApi, 2)]
    [InlineData(InjectionDepth.Full, 4)]
    public void DryRun_executes_expected_step_count(InjectionDepth depth, int expectedSteps)
    {
        var device = TestDevices.Create(depth: depth, dryRun: true, validateAfterInject: false);
        var result = new InjectionOrchestrator().Execute(device);

        Assert.Equal(expectedSteps, result.Steps.Count);
        Assert.True(result.Steps.All(s => s.Success), string.Join("; ", result.Steps.Select(s => s.Message)));
    }

    [Theory]
    [InlineData(DeviceTransportKind.MassStorage)]
    [InlineData(DeviceTransportKind.UaspScsi)]
    [InlineData(DeviceTransportKind.MtpWpd)]
    public void Full_dryRun_succeeds_for_all_transports(DeviceTransportKind transport)
    {
        var device = TestDevices.Create(
            transport: transport,
            depth: InjectionDepth.Full,
            dryRun: true,
            validateAfterInject: false,
            driveLetter: transport == DeviceTransportKind.MtpWpd ? null : "F");

        var result = new InjectionOrchestrator().Execute(device);

        Assert.True(result.Success);
        Assert.Equal(4, result.Steps.Count);
        Assert.Contains(result.Steps, s => s.StepName.Contains("Реестр", StringComparison.Ordinal));
        Assert.Contains(result.Steps, s => s.StepName.Contains("SetupAPI", StringComparison.Ordinal));
        Assert.Contains(result.Steps, s => s.StepName.Contains("Event Log", StringComparison.Ordinal));
        Assert.Contains(result.Steps, s => s.StepName.Contains("Профиль", StringComparison.Ordinal));
    }

    [Fact]
    public void RegistryOnly_skips_setupapi_eventlog_and_profile()
    {
        var device = TestDevices.Create(depth: InjectionDepth.RegistryOnly, dryRun: true);
        var steps = new InjectionOrchestrator().Execute(device).Steps;

        Assert.Single(steps);
        Assert.Contains("Реестр", steps[0].StepName, StringComparison.Ordinal);
    }
}
