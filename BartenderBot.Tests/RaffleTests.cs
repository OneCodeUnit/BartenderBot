using DSharpPlus.Commands.Trees;
using Xunit;

namespace BartenderBot.Tests;

public sealed class RaffleTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private static readonly DateTimeOffset Now = new(2024, 2, 29, 12, 0, 0, TimeSpan.Zero);
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private RaffleService Load() => new(Path.Combine(directory.FullName, "round.json"), new Clock());
    public void Dispose() => directory.Delete(true);

    [Fact]
    public void BuildsSlashCommandGroup()
    {
        var group = CommandBuilder.From(typeof(RaffleCommands)).Build();
        Assert.Equal("розыгрыш", group.Name);
        Assert.Equal(new[] { "участвовать", "выйти", "начать", "отменить", "очистить", "список", "завершить" }.Order(),
            group.Subcommands.Select(command => command.Name).Order());
    }

    [Fact]
    public async Task MembershipUsesStrictCalendarAnniversaryAndSurvivesRestart()
    {
        var raffle = Load();
        var joined = new DateTimeOffset(2024, 1, 31, 12, 0, 0, TimeSpan.Zero);
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Join(1, joined));
        await raffle.Start();
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Join(1, null));
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Join(1, joined));
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Join(1, joined.AddHours(1)));
        await raffle.Join(1, joined.AddTicks(-1));
        raffle = Load();
        await Assert.ThrowsAsync<RaffleException>(raffle.Start);
        var duplicate = await Assert.ThrowsAsync<RaffleException>(() => raffle.Join(1, joined));
        Assert.Contains("уже участвуете", duplicate.Message);
        Assert.Equal(1UL, Assert.Single(await raffle.Participants()));
        await raffle.Leave(1);
        Assert.Empty(await raffle.Participants());
        await raffle.Join(2, Now.AddYears(-1));
        await raffle.Clear();
        Assert.Empty(await Load().Participants());
        await raffle.Cancel();
        await Assert.ThrowsAsync<RaffleException>(() => Load().Participants());
    }

    [Fact]
    public async Task FailedPublicationKeepsSameDistinctWinnersAcrossRestart()
    {
        var raffle = Load();
        await raffle.Start();
        for (ulong id = 1; id <= 10; id++) await raffle.Join(id, Now.AddYears(-1));
        foreach (var count in new[] { 0, 11 })
            await Assert.ThrowsAsync<RaffleException>(() => raffle.Finish(count, 42, _ => throw new InvalidOperationException()));

        ulong[] selected = [];
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Finish(3, 42, winners =>
        {
            selected = winners;
            return Task.FromResult<ulong?>(null);
        }));
        Assert.Equal(3, selected.Distinct().Count());
        Assert.All(selected, id => Assert.InRange(id, 1UL, 10UL));
        raffle = Load();
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Leave(1));
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Finish(1, 42, _ => throw new InvalidOperationException()));
        await raffle.Finish(3, 42, winners =>
        {
            Assert.Equal(selected, winners);
            return Task.FromResult<ulong?>(123);
        });
        await Assert.ThrowsAsync<RaffleException>(() => Load().Participants());
    }

    [Fact]
    public async Task FailedReceiptWriteLeavesAttemptBlocked()
    {
        await Load().Start();
        await Load().Join(1, Now.AddYears(-1));
        var failure = await Assert.ThrowsAsync<RaffleException>(() => Load().Finish(1, 42, _ =>
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "round.json.tmp"));
            return Task.FromResult<ulong?>(123);
        }));
        Assert.Contains("123", failure.Message);
        var blocked = await Assert.ThrowsAsync<RaffleException>(() =>
            Load().Finish(1, 42, _ => throw new InvalidOperationException()));
        Assert.Contains("проверено", blocked.Message);
        await Load().Cancel();
        await Assert.ThrowsAsync<RaffleException>(() => Load().Participants());
    }

    [Fact]
    public async Task PublishedRoundOnlyRetriesCleanupAfterRestart()
    {
        var raffle = new RaffleService(Path.Combine(directory.FullName, "round.json"), new Clock())
        {
            DeleteRound = _ => throw new IOException()
        };
        await raffle.Start();
        await raffle.Join(1, Now.AddYears(-1));
        int sends = 0;
        Task<ulong?> Send(ulong[] winners)
        {
            sends++;
            return Task.FromResult<ulong?>(123);
        }
        var error = await Assert.ThrowsAsync<RaffleException>(() => raffle.Finish(1, 42, Send));
        Assert.Contains("опубликован", error.Message);
        var reply = await Load().Finish(1, 99, Send, true);
        Assert.Contains("<#42>", reply);
        Assert.Contains("123", reply);
        Assert.Equal(1, sends);
        await Assert.ThrowsAsync<RaffleException>(() => Load().Participants());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UncertainOrLegacyPublicationRequiresCheck(bool legacy)
    {
        if (legacy)
            File.WriteAllText(Path.Combine(directory.FullName, "round.json"), """{"Participants":[7,8],"Winners":[7]}""");
        else
        {
            await Load().Start();
            await Load().Join(7, Now.AddYears(-1));
            var error = await Assert.ThrowsAsync<RaffleException>(() =>
                Load().Finish(1, 42, _ => throw new IOException()));
            Assert.Contains("<#42>", error.Message);
        }
        int sends = 0;
        Task<ulong?> Send(ulong[] winners)
        {
            sends++;
            Assert.Equal(7UL, Assert.Single(winners));
            return Task.FromResult<ulong?>(123);
        }
        var blocked = await Assert.ThrowsAsync<RaffleException>(() => Load().Finish(1, 99, Send));
        Assert.Contains("проверено", blocked.Message);
        Assert.Equal(0, sends);
        await Load().Finish(1, 99, Send, confirmedMissing: true);
        Assert.Equal(1, sends);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ChecksEveryCommandBeforeExecuting(bool administrator, bool owner)
    {
        var methods = typeof(RaffleCommands).GetMethods()
            .Where(m => m.IsDefined(typeof(DSharpPlus.Commands.CommandAttribute), false)).ToArray();
        Assert.Equal(7, methods.Length);
        foreach (var method in methods)
        {
            var name = CommandBuilder.From(method, null).Build().Name;
            bool allowed = administrator || owner || name is "участвовать" or "выйти";
            int actions = 0, denials = 0;
            await RaffleCommands.Dispatch(method.Name, administrator, owner, (text, ephemeral) =>
            {
                Assert.True(ephemeral);
                Assert.Contains("администратору", text);
                denials++;
                return ValueTask.CompletedTask;
            }, () =>
            {
                actions++;
                return ValueTask.CompletedTask;
            });
            Assert.Equal(allowed ? 1 : 0, actions);
            Assert.Equal(allowed ? 0 : 1, denials);
        }
    }
}
