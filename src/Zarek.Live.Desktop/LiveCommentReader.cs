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
    private (Guid Session, int Attempt)? connection;
    private CancellationTokenSource? active;
    private Task worker = Task.CompletedTask;
    private bool enabled;
    private string status = "";
    private int read;
    private int dropped;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Enabled
    {
        get => enabled;
        set
        {
            if (enabled == value) return;
            enabled = value;
            CancelPending();
            PropertyChanged?.Invoke(this, new(nameof(Enabled)));
            NotifyStatus();
        }
    }

    public string Status => !Enabled ? "Lectura pausada" :
        $"{(status.Length > 0 ? status : Waiting)} · {read} {(read == 1 ? "leído" : "leídos")}" +
        (dropped > 0 ? $" · {dropped} {(dropped == 1 ? "omitido" : "omitidos")}" : "");

    private string Waiting => connection is not null
        ? "Esperando comentarios simulados" : "Disponible al conectar el simulador";

    public void Receive(ConnectionSnapshot? current, IReadOnlyList<LiveEvent> events)
    {
        (Guid Session, int Attempt)? next = current is { Origin: Origin.Simulated }
            ? (current.Session, current.Attempt) : null;
        if (next != connection)
        {
            CancelPending();
            connection = next;
            if (next is not null)
                read = dropped = 0;
            NotifyStatus();
        }
        if (!Enabled || next is not { } connected) return;

        foreach (var item in events)
        {
            if (item.Session != connected.Session || item.Origin != Origin.Simulated ||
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
        Enabled = false;
        await worker;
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
            status = "Preparando comentario simulado";
            NotifyStatus();
            var progress = new Progress<VoiceEngineStatus>(stage =>
            {
                if (active != cancellation || cancellation.IsCancellationRequested || stage != VoiceEngineStatus.Playing)
                    return;
                status = "Leyendo comentario simulado";
                NotifyStatus();
            });
            try
            {
                await voice.ReadSimulatedWithLumaAsync(comment.Text, progress, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                read++;
                status = "";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (VoiceFailure error)
            {
                if (!cancellation.IsCancellationRequested)
                {
                    status = error.Code is "model_missing" or "engine_missing" or "voice_unknown" or "voice_unavailable"
                        ? "Luma no está disponible. Revisa su instalación en Biblioteca de voces."
                        : VoiceViewModel.Message(error.Code);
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
