using System.Diagnostics;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

/// <summary>A process of its own is killed in the middle of the work. Then another one continues.</summary>
public sealed class CrashTests(Databases databases)
{
    [Theory, OnBothServers]
    public async Task Before_the_commit_nothing_was_saved(Server server)
    {
        await using var shop = await Crash(server, "before-commit");
        Assert.Equal(0, await shop.Orders());
        Assert.Empty(await shop.Outbox());
    }

    [Theory, OnBothServers]
    public async Task After_the_commit_another_process_delivers_the_message(Server server)
    {
        await using var shop = await Crash(server, "after-commit");
        Assert.Equal(1, await shop.Orders());
        Assert.Equal(0, Assert.Single(await shop.Outbox()).Attempts);
        await shop.Start();
        await Shop.Until(async () => (await shop.Outbox())[0].DeliveredAt is not null);
        Assert.Equal(["mail pen", "print pen"], await shop.Notes());
    }

    [Theory, OnBothServers]
    public async Task During_the_delivery_another_process_takes_over_after_the_lease(Server server)
    {
        await using var shop = await Crash(server, "during-delivery");
        Assert.NotNull(Assert.Single(await shop.Outbox()).LeaseId);
        await shop.Start();
        await Shop.Until(async () => (await shop.Outbox())[0].DeliveredAt is not null);
        Assert.Equal(2, (await shop.Outbox())[0].Attempts);
        Assert.Equal(["mail pen", "print pen"], await shop.Notes()); // the half-finished work of the first process is gone
    }

    private async Task<Shop> Crash(Server server, string when)
    {
        var connection = await databases.Create(server);
        using var process = Process.Start(new ProcessStartInfo("dotnet", [typeof(ShopApp).Assembly.Location, server.ToString(), connection, when]) { RedirectStandardError = true, RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEndAsync(Shop.Token);
        var errors = process.StandardError.ReadToEndAsync(Shop.Token);
        await process.WaitForExitAsync(Shop.Token);
        Assert.True(process.ExitCode == (OperatingSystem.IsWindows() ? -1 : 137), $"Exit code {process.ExitCode}: {await output} {await errors}");
        return Shop.Open(server, connection);
    }
}
