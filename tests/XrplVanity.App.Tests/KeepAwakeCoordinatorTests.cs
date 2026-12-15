using XrplVanity.App.Core.Components;
using XrplVanity.App.Core.Services;
using XrplVanity.App.Core.ViewModels;
using XrplVanity.Core;
using XrplVanity.Search;
using Xunit;

namespace XrplVanity.App.Tests;

public class KeepAwakeCoordinatorTests
{
    private static SearchViewModel NewViewModel(MemorySettingsStore settings) =>
        new(settings, new MemoryResultStore(), new FakeNotifications(), () => Array.Empty<DeviceCatalogEntry>());

    private static void WaitUntil(Func<bool> condition, string what)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"timed out waiting for {what}");
            Thread.Sleep(10);
        }
    }

    [Fact]
    public void Holds_The_Computer_Awake_While_A_Search_Runs_And_Lets_Go_When_It_Stops()
    {
        SearchViewModel vm = NewViewModel(new MemorySettingsStore());
        FakeKeepAwake service = new();
        using KeepAwakeCoordinator coordinator = new(vm, service);
        coordinator.Start();
        Assert.False(service.Active);
        Assert.Empty(service.Calls);   // idle at start: nothing to release

        vm.AddPattern("zzzzzz", MatchPosition.Starts, false);   // never found within the test
        vm.CpuThreads = 1;
        vm.Start();
        WaitUntil(() => vm.State == SearchState.Searching, "the search to run");
        Assert.True(coordinator.IsActive);
        Assert.True(service.Active);

        vm.Stop();
        WaitUntil(() => vm.State == SearchState.Idle, "the search to stop");
        WaitUntil(() => !service.Active, "the hold to be released");
        Assert.Equal(new[] { true, false }, service.Calls);   // once each way, not per progress tick
    }

    [Fact]
    public void Does_Nothing_When_The_Setting_Is_Off()
    {
        MemorySettingsStore settings = new();
        SearchViewModel vm = NewViewModel(settings);
        vm.SaveSettings(s => s with { KeepAwakeWhileSearching = false });
        FakeKeepAwake service = new();
        using KeepAwakeCoordinator coordinator = new(vm, service);
        coordinator.Start();

        vm.AddPattern("a", MatchPosition.Starts, false);
        vm.CpuThreads = 1;
        vm.Count = 1;
        vm.Start();
        WaitUntil(() => vm.State == SearchState.Idle && vm.LastSummary is not null, "completion");

        Assert.Empty(service.Calls);
    }

    [Fact]
    public void Turning_The_Setting_Off_Mid_Search_Lets_Go_At_Once()
    {
        SearchViewModel vm = NewViewModel(new MemorySettingsStore());
        FakeKeepAwake service = new();
        using KeepAwakeCoordinator coordinator = new(vm, service);
        coordinator.Start();
        vm.AddPattern("zzzzzz", MatchPosition.Starts, false);
        vm.CpuThreads = 1;
        vm.Start();
        WaitUntil(() => service.Active, "the hold");

        vm.SaveSettings(s => s with { KeepAwakeWhileSearching = false });
        WaitUntil(() => !service.Active, "the release");

        vm.Stop();
        WaitUntil(() => vm.State == SearchState.Idle, "the search to stop");
    }

    [Fact]
    public void Disposing_Mid_Search_Releases_The_Hold()
    {
        SearchViewModel vm = NewViewModel(new MemorySettingsStore());
        FakeKeepAwake service = new();
        KeepAwakeCoordinator coordinator = new(vm, service);
        coordinator.Start();
        vm.AddPattern("zzzzzz", MatchPosition.Starts, false);
        vm.CpuThreads = 1;
        vm.Start();
        WaitUntil(() => service.Active, "the hold");

        coordinator.Dispose();

        Assert.False(service.Active);
        vm.Stop();
        WaitUntil(() => vm.State == SearchState.Idle, "the search to stop");
        Assert.Equal(new[] { true, false }, service.Calls);
    }

    [Fact]
    public void An_Unavailable_Service_Is_Never_Asked()
    {
        SearchViewModel vm = NewViewModel(new MemorySettingsStore());
        FakeKeepAwake service = new() { IsAvailable = false };
        using KeepAwakeCoordinator coordinator = new(vm, service);
        coordinator.Start();
        vm.AddPattern("a", MatchPosition.Starts, false);
        vm.CpuThreads = 1;
        vm.Count = 1;
        vm.Start();
        WaitUntil(() => vm.State == SearchState.Idle && vm.LastSummary is not null, "completion");

        Assert.Empty(service.Calls);
    }
}
