using System.Diagnostics;
using ScreenKeeper.Services;

namespace ScreenKeeper.Views;

/// <summary>
/// Fenster innerhalb eines Remotedesktop-Fensters erkennen (ab 0.18): einmal nach dem ersten Zeichnen im Hintergrund, nur
/// wenn die Aufnahme ein solches Fenster enthält. Bis das Ergebnis da ist, rastet der Bereich dort auf das ganze
/// Remotedesktop-Fenster ein.
/// </summary>
public partial class EditorWindow {
    private readonly CancellationTokenSource remoteScanCancellation = new CancellationTokenSource();

    private async void startRemoteWindowScan() {
        if(warmUp || closed || !AppServices.IsInitialized) return;
        IReadOnlyList<string> classes = RemoteSession.ParseWindowClasses(AppServices.Settings.Settings.RemoteSessionWindowClasses);
        if(!RemoteWindowScanner.IsNeeded(document, classes)) return;
        CancellationToken cancellation = remoteScanCancellation.Token;
        Closed += (s, e) => remoteScanCancellation.Cancel();
        try {
            long start = Stopwatch.GetTimestamp();
            IReadOnlyList<RemoteWindowContent> contents = await Task.Run(() => RemoteWindowScanner.Scan(original, document, classes, cancellation), cancellation);
            if(closed) return;
            viewModel.RemoteContents = contents;
            Log.Info($"Remotedesktop: {contents.Sum(c => c.Regions.Count)} Fenster im Bild erkannt ({contents.Count} Sitzung(en), {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms)");
        } catch(OperationCanceledException) {
            // Editor wurde vorher geschlossen
        } catch(Exception ex) {
            Log.Error(ex, "Fenster im Remotedesktop konnten nicht erkannt werden");
        }
    }
}
