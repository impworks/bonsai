using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bonsai.Code.Utils.Helpers;
using Bonsai.Data;
using Bonsai.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json;
using Serilog;

namespace Bonsai.Code.Services.Jobs;

/// <summary>
/// Background job runner and manager.
/// </summary>
public class BackgroundJobService: IHostedService, IBackgroundJobService
{
    public BackgroundJobService(IServiceScopeFactory scopeFactory, StartupService startup, ILogger logger)
    {
        _scopeFactory = scopeFactory;
        _startup = startup;
        _logger = logger;
            
        _jobs = new ConcurrentDictionary<Guid, JobDescriptor>();
        _startedJobIds = new ConcurrentDictionary<Guid, bool>();
    }
        
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly StartupService _startup;
    private readonly ILogger _logger;

    private readonly ConcurrentDictionary<Guid, JobDescriptor> _jobs;

    /// <summary>
    /// IDs of the jobs created by this process before the pending jobs are loaded (e.g. queued by startup tasks),
    /// so that they are not started again. Not needed (and not filled) afterwards.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, bool> _startedJobIds;
    private volatile bool _arePendingJobsLoaded;

    /// <summary>
    /// Starts the job supervisor service.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _startup.WaitForStartup();

        var pending = await LoadPendingJobsAsync();
        _arePendingJobsLoaded = true;
        _startedJobIds.Clear();

        foreach (var def in pending)
            StartJob(def);
    }

    /// <summary>
    /// Stops the job supervisor service.
    /// </summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var job in _jobs.Values.ToList())
            job.Cancellation.Cancel();
            
        return Task.CompletedTask;
    }

    #region Public interface

    /// <summary>
    /// Runs a new job.
    /// </summary>
    public async Task RunAsync(JobBuilder jb)
    {
        var def = await CreateDescriptorAsync(jb);
            
        if(jb.IsSuperseding)
            Cancel(def.ResourceKey);
            
        StartJob(def);
    }

    /// <summary>
    /// Terminates all jobs related to the specified key.
    /// </summary>
    public void Cancel(string key)
    {
        if(key == null)
            throw new ArgumentNullException(nameof(key));
            
        var jobsToTerminate = _jobs.Values.Where(x => x.ResourceKey == key).ToList();
        foreach (var job in jobsToTerminate)
        {
            _logger.Information($"Cancelling job {job}.");
            job.Cancellation.Cancel();
        }
    }
        
    #endregion

    #region Helpers

    /// <summary>
    /// Hands the job over to the thread pool and returns at once.
    ///
    /// Calling ExecuteJobAsync directly would not be enough: an async method runs
    /// on the calling thread until its first genuine suspension, and a job whose
    /// awaits all complete synchronously (Microsoft.Data.Sqlite is synchronous
    /// throughout, and so is reading a child process's output) would run to
    /// completion inside the request that started it.
    /// </summary>
    private void StartJob(JobDescriptor def)
    {
        // registered here rather than inside the job, so that a superseding job
        // queued right after this one still sees it and cancels it
        _jobs.TryAdd(def.JobStateId, def);

        _ = Task.Run(() => ExecuteJobAsync(def));
    }

    /// <summary>
    /// Loads all incomplete jobs from the database.
    /// </summary>
    private async Task<List<JobDescriptor>> LoadPendingJobsAsync()
    {
        var scope = _scopeFactory.CreateScope();
        var di = scope.ServiceProvider;

        var db = di.GetRequiredService<AppDbContext>();
        var states = await db.JobStates
                             .AsNoTracking()
                             .Where(x => x.FinishDate == null)
                             .OrderBy(x => x.StartDate)
                             .ToListAsync();

        var result = new List<JobDescriptor>();
        foreach (var state in states)
        {
            // already started by this process (e.g. queued by a startup task)
            if (_startedJobIds.ContainsKey(state.Id))
                continue;

            var jscope = _scopeFactory.CreateScope();
            var jdi = jscope.ServiceProvider;
            var jobType = Type.GetType(state.Type)!;
            var job = (IJob) jdi.GetRequiredService(jobType);
            var args = GetArguments(state);

            result.Add(new JobDescriptor
            {
                Scope = jscope,
                Job = job,
                Arguments = args,
                ResourceKey = job.GetResourceKey(args),
                Cancellation = new CancellationTokenSource(),
                JobStateId = state.Id
            });
        }

        return result;

        object GetArguments(JobState state)
        {
            return !string.IsNullOrEmpty(state.Arguments)
                ? JsonConvert.DeserializeObject(state.Arguments, Type.GetType(state.ArgumentsType)!)
                : null;
        }
    }

    /// <summary>
    /// Persists job information in the database.
    /// </summary>
    private async Task<JobDescriptor> CreateDescriptorAsync(JobBuilder jb)
    {
        var scope = _scopeFactory.CreateScope();
        var di = scope.ServiceProvider;
            
        var state = new JobState
        {
            Id = Guid.NewGuid(),
            StartDate = DateTime.Now,
            Type = jb.Type.FullName,
            Arguments = jb.Args != null ? JsonConvert.SerializeObject(jb.Args) : null,
            ArgumentsType = jb.Args?.GetType().FullName,
        };
        // registered before saving, so that a concurrent LoadPendingJobsAsync never sees it as pending
        if (!_arePendingJobsLoaded)
            _startedJobIds.TryAdd(state.Id, true);

        var db = di.GetRequiredService<AppDbContext>();
        db.JobStates.Add(state);
        await db.SaveChangesAsync();

        var job = (IJob) di.GetRequiredService(jb.Type);
        return new JobDescriptor
        {
            Job = job,
            Arguments = jb.Args,
            ResourceKey = job.GetResourceKey(jb.Args),
            Cancellation = new CancellationTokenSource(),
            Scope = scope,
            JobStateId = state.Id
        };
    }

    /// <summary>
    /// Runs the specified job.
    /// </summary>
    private async Task ExecuteJobAsync(JobDescriptor def)
    {
        var success = false;

        try
        {
            await def.Job.ExecuteAsync(def.Arguments, def.Cancellation.Token);
            _logger.Information($"Job {def} has completed successfully.");
            success = true;
        }
        catch (TaskCanceledException)
        {
            _logger.Information($"Job {def} has been cancelled.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex.Demystify(), $"Job {def} has failed.");
        }
        finally
        {
            def.Scope.Dispose();
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var state = await db.JobStates.GetAsync(x => x.Id == def.JobStateId, $"Job {def.JobStateId} not found");
            state.Success = success;
            state.FinishDate = DateTime.Now;
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.Error(ex.Demystify(), $"Failed to save {def} state.");
        }
            
        _jobs.TryRemove(def.JobStateId, out _);
    }

    #endregion
}