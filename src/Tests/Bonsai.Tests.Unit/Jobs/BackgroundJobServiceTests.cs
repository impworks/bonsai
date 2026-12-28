using System.Reflection;
using Bonsai.Code.Services;
using Bonsai.Code.Services.Jobs;
using Bonsai.Data;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;

namespace Bonsai.Tests.Unit.Jobs;

/// <summary>
/// BackgroundJobService start-up: jobs left unfinished by a previous process are resumed,
/// jobs queued by the startup tasks of the current process are not started twice.
/// </summary>
public class BackgroundJobServiceTests : IDisposable
{
    public BackgroundJobServiceTests()
    {
        // the service restores job types with Type.GetType(FullName), which only searches the Bonsai assembly
        AppDomain.CurrentDomain.TypeResolve += ResolveTestTypes;
    }

    public void Dispose()
    {
        AppDomain.CurrentDomain.TypeResolve -= ResolveTestTypes;
    }

    [Fact]
    public async Task Job_queued_by_a_startup_task_is_not_started_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var probe = new JobProbe();
        var finish = new JobFinishInterceptor();
        await using var ts = await CreateServicesAsync(probe, finish);
        var startup = new StartupService(ts.Provider, Logger.None);
        var svc = new BackgroundJobService(ts.Provider.GetRequiredService<IServiceScopeFactory>(), startup, Logger.None);

        // like the app: the hosted service waits for the startup tasks, one of which ("InitTree") queues a job
        var hostStart = svc.StartAsync(ct);
        startup.AddTask("InitTree", null, () => svc.RunAsync(JobBuilder.For<BlockingJob>()));
        startup.RunStartupTasks();
        await hostStart.WaitAsync(TimeSpan.FromSeconds(30), ct);

        await probe.WaitForStartsAsync(1, ct);
        await Task.Delay(500, ct); // a duplicate would be started on the thread pool right after StartAsync
        Assert.Equal(1, probe.Starts);

        probe.Release();
        await AssertFinishedAsync(ts, finish, ct);
        Assert.Equal(1, probe.Starts);
        await svc.StopAsync(ct);
    }

    [Fact]
    public async Task Unfinished_job_of_a_previous_process_is_resumed()
    {
        var ct = TestContext.Current.CancellationToken;
        var probe = new JobProbe();
        probe.Release();
        var finish = new JobFinishInterceptor();
        await using var ts = await CreateServicesAsync(probe, finish);

        await using (var db = ts.Database.CreateContext())
        {
            db.JobStates.Add(new JobState { Id = Guid.NewGuid(), Type = typeof(BlockingJob).FullName, StartDate = DateTime.Now.AddHours(-1) });
            await db.SaveChangesAsync(ct);
        }

        var startup = new StartupService(ts.Provider, Logger.None);
        var svc = new BackgroundJobService(ts.Provider.GetRequiredService<IServiceScopeFactory>(), startup, Logger.None);
        startup.RunStartupTasks();
        await svc.StartAsync(ct).WaitAsync(TimeSpan.FromSeconds(30), ct);

        await AssertFinishedAsync(ts, finish, ct);
        Assert.Equal(1, probe.Starts);
        await svc.StopAsync(ct);
    }

    private static Task<TestServices> CreateServicesAsync(JobProbe probe, JobFinishInterceptor finish)
    {
        return TestServices.CreateAsync(
            DbTemplate.Empty,
            s => s.AddSingleton(probe)
                  .AddTransient<BlockingJob>()
                  .AddDbContext<AppDbContext>(o => o.AddInterceptors(finish)) // extends the existing registration
        );
    }

    /// <summary>
    /// Waits until the job has saved its final state, and checks it.
    /// The database must not be polled instead: the job uses the same SQLite connection from another thread.
    /// </summary>
    private static async Task AssertFinishedAsync(TestServices ts, JobFinishInterceptor finish, CancellationToken ct)
    {
        await finish.Finished.WaitAsync(TimeSpan.FromSeconds(30), ct);

        await using var db = ts.Database.CreateContext();
        var state = Assert.Single(await db.JobStates.AsNoTracking().ToListAsync(ct));
        Assert.NotNull(state.FinishDate);
        Assert.True(state.Success);
    }

    private static Assembly ResolveTestTypes(object sender, ResolveEventArgs args)
    {
        return args.Name == typeof(BlockingJob).FullName ? typeof(BlockingJob).Assembly : null;
    }

    /// <summary>
    /// Shared state of the test job: counts the starts and blocks until released.
    /// </summary>
    public sealed class JobProbe
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _starts;

        public int Starts => Volatile.Read(ref _starts);

        public void Release() => _gate.TrySetResult();

        public Task OnStartAsync(CancellationToken token)
        {
            Interlocked.Increment(ref _starts);
            return _gate.Task.WaitAsync(token);
        }

        public async Task WaitForStartsAsync(int count, CancellationToken ct)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (Starts < count && DateTime.UtcNow < deadline)
                await Task.Delay(20, ct);
            Assert.True(Starts >= count, $"Expected {count} job start(s), got {Starts}.");
        }
    }

    public sealed class BlockingJob(JobProbe probe) : JobBase
    {
        protected override Task ExecuteAsync(CancellationToken token) => probe.OnStartAsync(token);
    }

    /// <summary>
    /// Signals that a finished job state has been saved.
    /// </summary>
    private sealed class JobFinishInterceptor : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Finished => _finished.Task;

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<JobState>().Any(x => x.Entity.FinishDate != null))
                _finished.TrySetResult();

            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }
    }
}
