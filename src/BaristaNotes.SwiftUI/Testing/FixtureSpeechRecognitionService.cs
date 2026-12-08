#if DEBUG
using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using Microsoft.Extensions.Logging;

namespace BaristaNotes.SwiftUI.Testing;

// DEBUG-only test fixture. The simulator cannot produce speech audio, so this double returns a fixed
// transcript when BN_VOICE_TRANSCRIPT_FIXTURE is set. Everything after the transcript is the shared
// production path (VoiceSessionWorkflow, VoiceCommandService, overlay UI).
internal sealed class FixtureSpeechRecognitionService(string transcript, ILogger<FixtureSpeechRecognitionService> logger)
    : ISpeechRecognitionService
{
    public const string EnvironmentVariable = "BN_VOICE_TRANSCRIPT_FIXTURE";

    private TaskCompletionSource? _stop;

    public SpeechRecognitionState State { get; private set; }

    public event EventHandler<SpeechRecognitionState>? StateChanged;

    public event EventHandler<string>? PartialResultReceived;

    public Task<bool> IsAvailableAsync() => Task.FromResult(true);

    public Task<bool> RequestPermissionsAsync() => Task.FromResult(true);

    public async Task<SpeechRecognitionResultDto> StartListeningAsync(CancellationToken cancellationToken = default)
    {
        logger.LogWarning("Voice transcript fixture active: {Transcript}", transcript);
        _stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetState(SpeechRecognitionState.Listening);
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        PartialResultReceived?.Invoke(this, transcript);
        await Task.WhenAny(Task.Delay(TimeSpan.FromSeconds(2), cancellationToken), _stop.Task);
        cancellationToken.ThrowIfCancellationRequested();
        SetState(SpeechRecognitionState.Idle);
        return new SpeechRecognitionResultDto { Success = true, Transcript = transcript, Confidence = 1.0 };
    }

    public Task StopListeningAsync()
    {
        _stop?.TrySetResult();
        SetState(SpeechRecognitionState.Idle);
        return Task.CompletedTask;
    }

    private void SetState(SpeechRecognitionState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
    }
}
#endif
