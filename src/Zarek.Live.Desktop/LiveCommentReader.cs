using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Zarek.Live.Core;

namespace Zarek.Live.Desktop;

internal sealed partial class LiveCommentReader(VoiceViewModel voice) : INotifyPropertyChanged
{
    private const int PendingLimit = 3;
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(45);
    private readonly Queue<(string Text, long Received)> pending = new();
    private (Guid Session, int Attempt, Origin Origin)? connection;
    private CancellationTokenSource? active;
    private CancellationTokenSource? warming;
    private Task worker = Task.CompletedTask;
    private Task warmTask = Task.CompletedTask;
    private string warmVoice = "";
    private string warmStatus = "";
    private string status = "";
    private int read;
    private int dropped;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool CanRead => voice.LiveRvcId.Length > 0;

    public bool Enabled
    {
        get => voice.LiveRvcEnabled;
        set
        {
            if (Enabled == value || value && !CanRead) return;
            voice.LiveRvcEnabled = value;
            CancelPending();
            VoiceChanged();
        }
    }

    public string Status => !CanRead ? "Selecciona un modelo RVC instalado en Biblioteca de voces." :
        !Enabled ? "Lectura pausada" :
        $"{voice.LiveRvcLabel} · {(status.Length > 0 ? status : warmStatus.Length > 0 ? warmStatus : Waiting)}" +
        $" · {read} {(read == 1 ? "leído" : "leídos")}" +
        (dropped > 0 ? $" · {dropped} {(dropped == 1 ? "omitido" : "omitidos")}" : "");

    private string Waiting => connection?.Origin switch
    {
        Origin.Real => "Esperando comentarios del LIVE",
        Origin.Simulated => "Esperando comentarios simulados",
        _ => "Modelo listo para conectar"
    };

    public void Start()
    {
        voice.LiveVoiceChanged += VoiceChanged;
        VoiceChanged();
    }

    private void VoiceChanged()
    {
        var current = Enabled ? voice.LiveRvcId : "";
        if (current != warmVoice)
        {
            var prior = warmTask;
            warmVoice = current;
            warming?.Cancel();
            warmStatus = "";
            CancelPending();
            warmTask = current.Length > 0 ? WarmAsync(prior) : prior;
        }
        PropertyChanged?.Invoke(this, new(nameof(CanRead)));
        PropertyChanged?.Invoke(this, new(nameof(Enabled)));
        NotifyStatus();
    }

    private async Task WarmAsync(Task prior)
    {
        using var scope = new CancellationTokenSource();
        warming = scope;
        warmStatus = "Precargando modelo RVC";
        NotifyStatus();
        try
        {
            await prior;
            scope.Token.ThrowIfCancellationRequested();
            await voice.WarmLiveRvcAsync(scope.Token);
            if (!scope.IsCancellationRequested) warmStatus = "";
        }
        catch (OperationCanceledException) when (scope.IsCancellationRequested) { }
        catch (VoiceFailure failure)
        {
            if (!scope.IsCancellationRequested) warmStatus = VoiceViewModel.Message(failure.Code);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            if (!scope.IsCancellationRequested) warmStatus = "No se pudo preparar el modelo RVC.";
        }
        finally
        {
            if (warming == scope) warming = null;
            NotifyStatus();
        }
    }

    public void Receive(ConnectionSnapshot? current, IReadOnlyList<LiveEvent> events)
    {
        (Guid Session, int Attempt, Origin Origin)? next = current is not null
            ? (current.Session, current.Attempt, current.Origin) : null;
        if (next != connection)
        {
            CancelPending();
            connection = next;
            if (next is not null)
                read = dropped = 0;
            NotifyStatus();
        }
        if (!Enabled || !CanRead || next is not { } connected) return;

        foreach (var item in events)
        {
            if (item.Session != connected.Session || item.Origin != connected.Origin ||
                item is not { Type: EventType.Comment, Payload: CommentPayload comment })
                continue;
            var text = Prepare(comment.Text);
            if (text.Length == 0) continue;
            if (pending.Count == PendingLimit)
            {
                pending.Dequeue();
                dropped++;
                NotifyStatus();
            }
            pending.Enqueue((text, TimeProvider.System.GetTimestamp()));
            if (worker.IsCompleted)
                worker = ReadAsync();
        }
    }

    public async Task StopAsync()
    {
        voice.LiveVoiceChanged -= VoiceChanged;
        CancelPending();
        warming?.Cancel();
        await Task.WhenAll(worker, warmTask);
    }

    private void CancelPending()
    {
        pending.Clear();
        active?.Cancel();
        status = "";
    }

    private async Task ReadAsync()
    {
        while (pending.TryDequeue(out var comment))
        {
            if (TimeProvider.System.GetElapsedTime(comment.Received) > MaxWait)
            {
                dropped++;
                NotifyStatus();
                continue;
            }

            using var cancellation = new CancellationTokenSource();
            active = cancellation;
            var origin = connection?.Origin == Origin.Simulated ? "simulado" : "del LIVE";
            status = $"Preparando comentario {origin}";
            NotifyStatus();
            var progress = new Progress<VoiceEngineStatus>(stage =>
            {
                if (active != cancellation || cancellation.IsCancellationRequested || stage != VoiceEngineStatus.Playing)
                    return;
                status = $"Leyendo comentario {origin}";
                NotifyStatus();
            });
            try
            {
                await warmTask.WaitAsync(cancellation.Token);
                await voice.ReadLiveRvcAsync(comment.Text, progress, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                read++;
                status = "";
                warmStatus = "";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (VoiceFailure error)
            {
                if (!cancellation.IsCancellationRequested)
                {
                    status = VoiceViewModel.Message(error.Code);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (!cancellation.IsCancellationRequested)
                    status = "No se pudo acceder al audio local.";
            }
            finally
            {
                active = null;
                NotifyStatus();
            }
        }
    }

    private void NotifyStatus() => PropertyChanged?.Invoke(this, new(nameof(Status)));

    private static string Prepare(string input)
    {
        var text = new StringBuilder();
        var hasWord = false;
        var addSpace = false;
        foreach (var character in Link().Replace(input, " ").EnumerateRunes())
        {
            if (Rune.IsControl(character) || Rune.IsWhiteSpace(character))
            {
                addSpace = text.Length > 0;
                continue;
            }
            if (Rune.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.Format)
                continue;
            if (text.Length + character.Utf16SequenceLength + (addSpace ? 1 : 0) > 160)
                break;
            if (addSpace) text.Append(' ');
            addSpace = false;
            text.Append(character.ToString());
            hasWord |= Rune.IsLetterOrDigit(character);
        }
        return hasWord ? text.ToString() : "";
    }

    [GeneratedRegex(@"(?:https?://|www\.)\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Link();
}
