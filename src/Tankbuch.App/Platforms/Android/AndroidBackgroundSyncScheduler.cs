using Android.Runtime;
using AndroidX.Work;
using Java.Util.Concurrent;
using Tankbuch.App.Services;

namespace Tankbuch.App.Droid;

/// <summary>Plant <see cref="SyncWorker"/> über WorkManager ein (Minimum 15 Minuten, von Android vorgegeben).</summary>
public sealed class AndroidBackgroundSyncScheduler : IBackgroundSyncScheduler
{
    private const string WorkName = "tankbuch-periodic-sync";

    public bool IsSupported => true;

    public void Apply(SettingsService settings)
    {
        var context = Android.App.Application.Context;
        var workManager = WorkManager.GetInstance(context);

        if (!settings.BackgroundSyncEnabled)
        {
            workManager.CancelUniqueWork(WorkName);
            return;
        }

        var constraints = new Constraints.Builder()
            .SetRequiredNetworkType(settings.WifiOnly ? NetworkType.Unmetered! : NetworkType.Connected!)
            .Build();

        var builder = new PeriodicWorkRequest.Builder(
            Java.Lang.Class.FromType(typeof(SyncWorker)),
            settings.BackgroundIntervalMinutes,
            TimeUnit.Minutes!);
        builder.SetConstraints(constraints);
        var request = builder.Build().JavaCast<PeriodicWorkRequest>()!;

        workManager.EnqueueUniquePeriodicWork(WorkName, ExistingPeriodicWorkPolicy.Update!, request);
    }
}
