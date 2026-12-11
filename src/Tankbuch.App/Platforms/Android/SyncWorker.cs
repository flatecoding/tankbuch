using Android.Content;
using Android.Runtime;
using AndroidX.Work;
using Microsoft.Extensions.DependencyInjection;
using Tankbuch.App.Services;

namespace Tankbuch.App.Droid;

/// <summary>
/// Wird von Android WorkManager periodisch gestartet – auch wenn die App geschlossen ist.
/// Der feste Java-Name sorgt dafür, dass geplante Aufträge App-Updates überstehen. Er ist unabhängig
/// von der ApplicationId und muss deshalb bei einer Änderung der ID nicht angepasst werden.
/// </summary>
[Register("tankbuch.app.SyncWorker")]
public class SyncWorker : Worker
{
    public SyncWorker(Context context, WorkerParameters workerParams)
        : base(context, workerParams)
    {
    }

    public override Result DoWork()
    {
        var services = IPlatformApplication.Current?.Services;
        var coordinator = services?.GetService<SyncCoordinator>();
        if (coordinator is null)
        {
            return Result.InvokeRetry();
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            coordinator.SyncAsync(SyncTrigger.Background, cts.Token).GetAwaiter().GetResult();
            // Auch bei fachlichem Fehler "Success": Ergebnis steht im Profil, nächster Lauf kommt planmäßig.
            return Result.InvokeSuccess();
        }
        catch (Exception)
        {
            return Result.InvokeRetry();
        }
    }
}
