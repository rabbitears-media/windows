using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RabbitEars.Core.Playback;

/// <summary>A label over the scrub target; Dots draws a scan's stage as that many of four.</summary>
public sealed record ScrubBadge(string Text, bool Amber = false, string? Dots = null);

/// <summary>
/// The video player's scrub on the Xbox, as the TV clients have it: the first press pauses and
/// starts it, each press and a held key's scan move the target as <see cref="RemoteScrub"/> says,
/// and the player stays where it was until Confirm plays from the target; Cancel plays on from
/// where it began, as it was. Badges and Hint say what is under way.
/// </summary>
public sealed partial class PlayerScrub(PlayerViewModel player, TimeProvider time) : ObservableObject
{
    public const string ConfirmHint = "A to play from here · B to return";
    public const string ScanHint = "Release to stop";

    private RemoteScrub remote = new();
    private CancellationTokenSource? ticking;

    [ObservableProperty]
    public partial bool IsScrubbing { get; private set; }

    /// <summary>Seconds.</summary>
    [ObservableProperty]
    public partial double Target { get; private set; }

    /// <summary>Seconds: where the scrub began, marked on the bar.</summary>
    [ObservableProperty]
    public partial double Origin { get; private set; }

    public ObservableCollection<ScrubBadge> Badges { get; } = [];

    [ObservableProperty]
    public partial string? Hint { get; private set; }

    /// <summary>Left or Right, or a media press: Rewind, Fast forward, a trigger. Nothing before the title's length is known.</summary>
    public void Press(ScrubDirection direction, bool media = false)
    {
        var duration = (long)(player.Duration * 1000);
        if (duration <= 0) return;
        var starting = !IsScrubbing;
        if (starting) remote = new RemoteScrub(player.SkipBackSeconds, player.SkipForwardSeconds);
        var now = Now();
        Show(remote.Press(direction, now, (long)(player.Position * 1000), duration, media, player.IsPlaying || player.IsBuffering), now);
        if (starting && remote.PlayingBefore) player.Pause();
        Tick();
    }

    /// <summary>The key went up: a scan stops.</summary>
    public void Release()
    {
        remote.Release();
        if (IsScrubbing) Badge(Now());
    }

    /// <summary>Plays from the target, or holds there paused; false while not scrubbing.</summary>
    public bool Confirm(bool paused = false)
    {
        if (remote.Confirm() is not { } ms) return false;
        End();
        player.Seek(ms / 1000.0);
        if (!paused) player.Play();
        return true;
    }

    /// <summary>Back to where the scrub began, playing on if it was; false while not scrubbing.</summary>
    public bool Cancel()
    {
        if (remote.Cancel() is null) return false;
        End();
        if (remote.PlayingBefore) player.Play();
        return true;
    }

    // On the player's clock while a key is held or the next-step hint lasts.
    private void Tick()
    {
        ticking?.Cancel();
        var cancel = (ticking = new CancellationTokenSource()).Token;
        Run(async () =>
        {
            while (remote.Changing(Now()))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(RemoteScrub.ScanIntervalMs), time, cancel);
                var now = Now();
                if (remote.Scan(now) is { } ms) Show(ms, now);
                else Badge(now);
            }
        });
    }

    private void Show(long targetMs, long now)
    {
        IsScrubbing = true;
        Target = targetMs / 1000.0;
        Origin = remote.Origin / 1000.0;
        Badge(now);
    }

    // While scanning, its speed and the total moved; while presses grow, the total in amber and what the next quick press moves.
    private void Badge(long now)
    {
        var total = new ScrubBadge(RemoteScrub.Total((int)(((remote.Target ?? remote.Origin) - remote.Origin) / 1000)));
        var scanning = remote.Scanning(now);
        ScrubBadge[] badges = scanning is not null
            ? [new(scanning.Speed, true, new string('●', scanning.Number) + new string('○', 4 - scanning.Number)), total]
            : remote.NextStep(now) is { } next ? [total with { Amber = true }, new($"next press {RemoteScrub.Amount(next)}")] : [total];
        if (!badges.SequenceEqual(Badges)) Show(badges);
        Hint = scanning is null ? ConfirmHint : ScanHint;
    }

    private void End()
    {
        ticking?.Cancel();
        IsScrubbing = false;
        Show([]);
        Hint = null;
    }

    private void Show(ScrubBadge[] badges)
    {
        Badges.Clear();
        foreach (var badge in badges) Badges.Add(badge);
    }

    private long Now() => time.GetUtcNow().ToUnixTimeMilliseconds();

    private static async void Run(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
        }
    }
}
