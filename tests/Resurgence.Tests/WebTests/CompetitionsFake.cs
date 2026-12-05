using Resurgence.Services;

namespace Resurgence.Tests.WebTests;

/// <summary>A competitions service with the lists a test sets, recording the joins and leaves; a call answers <see cref="Answer"/>.</summary>
sealed class CompetitionsFake : ICompetitionsService
{
    public List<Enrolled> Mine = [];
    public List<Species> Species = [];
    public List<Competition> Upcoming = [];
    public Page<Competition> Previous = new([], 1, 1);
    public CompetitionDetails? Details;
    public Page<Participant> Participants = new([], 1, 1);
    public List<HistoryMonth> History = [];
    public List<Competition> League = [];
    public List<Enrolled> LeagueMine = [];
    public Result Answer = Result.Success;
    public readonly List<string> Calls = [];

    public Task<IReadOnlyList<Enrolled>> EnrolledAsync() => Task.FromResult<IReadOnlyList<Enrolled>>(Mine);
    public Task<IReadOnlyList<Species>> SpeciesAsync() => Task.FromResult<IReadOnlyList<Species>>(Species);
    public Task<IReadOnlyList<Competition>> UpcomingAsync(int? species) { Calls.Add("upcoming " + species); return Task.FromResult<IReadOnlyList<Competition>>(Upcoming); }
    public Task<Page<Competition>> PreviousAsync(int page) { Calls.Add("previous " + page); return Task.FromResult(Previous); }
    public Task<CompetitionDetails?> DetailsAsync(int id) => Task.FromResult(Details);
    public Task<Page<Participant>> ParticipantsAsync(int id, int page) { Calls.Add("participants " + page); return Task.FromResult(Participants); }
    public Task<IReadOnlyList<HistoryMonth>> HistoryAsync(int id) => Task.FromResult<IReadOnlyList<HistoryMonth>>(History);
    public Task<Result> JoinAsync(int id) { Calls.Add("join " + id); return Task.FromResult(Answer); }
    public Task<Result> LeaveAsync(int id) { Calls.Add("leave " + id); return Task.FromResult(Answer); }
    public Task<IReadOnlyList<Competition>> LeagueAsync() => Task.FromResult<IReadOnlyList<Competition>>(League);
    public Task<IReadOnlyList<Enrolled>> LeagueEnrolledAsync() => Task.FromResult<IReadOnlyList<Enrolled>>(LeagueMine);
    public Task<IReadOnlyList<Ranked>> LeagueBoardAsync(bool season) => Task.FromResult<IReadOnlyList<Ranked>>([new(1, season ? "SeasonLeader" : "MonthLeader", 10)]);
}
