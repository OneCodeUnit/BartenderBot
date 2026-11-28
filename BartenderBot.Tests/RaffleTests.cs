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
            await Assert.ThrowsAsync<RaffleException>(() => raffle.Finish(count, _ => throw new InvalidOperationException()));

        ulong[] selected = [];
        await Assert.ThrowsAsync<IOException>(() => raffle.Finish(3, winners =>
        {
            selected = winners;
            throw new IOException();
        }));
        Assert.Equal(3, selected.Distinct().Count());
        Assert.All(selected, id => Assert.InRange(id, 1UL, 10UL));
        raffle = Load();
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Leave(1));
        await Assert.ThrowsAsync<RaffleException>(() => raffle.Finish(1, _ => throw new InvalidOperationException()));
        await raffle.Finish(3, winners =>
        {
            Assert.Equal(selected, winners);
            return Task.CompletedTask;
        });
        await Assert.ThrowsAsync<RaffleException>(() => Load().Participants());
    }
}
