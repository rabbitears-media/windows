using CommunityToolkit.Mvvm.ComponentModel;

namespace RabbitEars.Core.Session;

/// <summary>The work a launch names on its splash, in the order a launch meets it.</summary>
public enum LaunchStage
{
    Opening,
    Updating,
    Account,
    Profile,
    Downloading,
    Loading,
    Home,
}

/// <summary>One of the splash's three slots: the row last done, the current one and the next; an empty slot has no label.</summary>
public sealed record LaunchRow(string Label, bool Spinning, bool Done, double Opacity);

/// <summary>
/// The splash over a launch, and over each start of browsing after it: the brand, the server it
/// opens and the work under way, a row a stage. The launch runs as fast as it can and reports each
/// stage through <see cref="Begin"/>; a row shows ticked only once its work is done and it has been
/// the current row for <see cref="Row"/>, and the splash lifts once the launch has handed off and
/// every row shows ticked.
/// </summary>
public sealed partial class LaunchProgress(TimeProvider time) : ObservableObject
{
    /// <summary>The least time a row is the current one.</summary>
    internal static readonly TimeSpan Row = TimeSpan.FromMilliseconds(200);

    /// <summary>How long the last tick shows before the splash lifts.</summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    /// <summary>The least time a splash with no rows shows, as before the sign-in page.</summary>
    internal static readonly TimeSpan Bare = TimeSpan.FromMilliseconds(600);

    /// <summary>The longest Home's kept rows wait under the splash for the server's.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(3);

    /// <summary>The longest the splash covers browsing; past it the screen beneath shows as it is.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly List<Step> steps = [];
    private int ticked;
    private bool handedOff;
    private DateTimeOffset started = time.GetUtcNow();
    private DateTimeOffset currentSince = time.GetUtcNow();
    private Task pacing = Task.CompletedTask;

    /// <summary>Counts splashes, so one's patience never lifts the next.</summary>
    private int run;

    /// <summary>The splash is up, over whatever screen the launch has reached.</summary>
    [ObservableProperty]
    public partial bool Covering { get; private set; } = true;

    /// <summary>The three slots, or none for a splash with no rows, which shows no server either.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    public partial List<LaunchRow> Rows { get; private set; } = [];

    public bool HasRows => Rows.Count > 0;

    /// <summary>The rows now shown are those before moved up a slot, as a tick moves them, for the splash to slide.</summary>
    public bool Slid { get; private set; }

    /// <summary>What a screen reader says of the splash: the current row, else the product.</summary>
    [ObservableProperty]
    public partial string Announcement { get; private set; } = SessionText.ProductName;

    /// <summary>Puts the splash up over a launch expected to run stages.</summary>
    public void Start(params LaunchStage[] stages)
    {
        run++;
        steps.Clear();
        steps.AddRange(stages.Select(s => new Step(s, false, false)));
        ticked = 0;
        handedOff = false;
        Covering = true;
        started = currentSince = time.GetUtcNow();
        Publish();
        Pace();
    }

    /// <summary>
    /// The work of stage has started, so all begun before it is done. A stage not expected goes in
    /// ahead of the rows not yet begun. Outside a splash, or once it has handed off, it is nothing.
    /// </summary>
    public void Begin(LaunchStage stage)
    {
        if (!Covering || handedOff || steps.Any(s => s.Stage == stage && s.Begun)) return;
        Finish();
        var next = steps.FindIndex(s => !s.Begun) is var at and >= 0 ? at : steps.Count;
        var index = steps.FindIndex(s => s.Stage == stage);
        if (index >= 0) steps.RemoveAt(index);
        steps.Insert(Math.Min(next, steps.Count), new Step(stage, true, false));
        Publish();
        Pace();
    }

    /// <summary>
    /// Browsing has begun: the splash still up goes on to Loading and Home, and one that had lifted
    /// comes back for them. <see cref="Patience"/> bounds it either way.
    /// </summary>
    public void Browse()
    {
        if (Covering && !handedOff)
        {
            steps.AddRange(new[] { LaunchStage.Loading, LaunchStage.Home }.Where(s => steps.All(x => x.Stage != s)).Select(s => new Step(s, false, false)));
            Publish();
        }
        else
        {
            Start(LaunchStage.Loading, LaunchStage.Home);
        }
        _ = LiftAfterPatienceAsync(run);
    }

    /// <summary>The launch has reached the screen it opens on: the splash lifts once every row begun shows ticked; rows only expected are dropped.</summary>
    public void HandOff()
    {
        if (!Covering || handedOff) return;
        handedOff = true;
        End();
        Publish();
        Pace();
    }

    private async Task LiftAfterPatienceAsync(int mine)
    {
        await Task.Delay(Patience, time);
        if (run != mine || !Covering) return;
        End();
        Covering = false;
        Publish();
    }

    private void Finish()
    {
        for (var i = 0; i < steps.Count; i++)
            if (steps[i].Begun) steps[i] = steps[i] with { Done = true };
    }

    private void End()
    {
        Finish();
        steps.RemoveAll(s => !s.Begun);
        ticked = Math.Min(ticked, steps.Count);
    }

    private bool CanTick => ticked < steps.Count && steps[ticked].Done;

    private void Pace()
    {
        if (pacing.IsCompleted) pacing = FollowAsync();
    }

    /// <summary>Ticks each row as it comes due, then lifts; returns when only the launch's next report can move it, which paces it again.</summary>
    private async Task FollowAsync()
    {
        while (Covering)
        {
            if (CanTick)
            {
                if (await WaitedAsync(currentSince + Row)) continue;
                ticked++;
                currentSince = time.GetUtcNow();
                Publish();
                continue;
            }
            if (!handedOff || ticked != steps.Count) return;
            if (await WaitedAsync(steps.Count == 0 ? started + Bare : currentSince + Settle)) continue;
            Covering = false;
        }
    }

    /// <summary>True after waiting until due, for the caller to look again at what changed meanwhile.</summary>
    private async Task<bool> WaitedAsync(DateTimeOffset due)
    {
        var wait = due - time.GetUtcNow();
        if (wait <= TimeSpan.Zero) return false;
        await Task.Delay(wait, time);
        return true;
    }

    private void Publish()
    {
        if (steps.Count == 0)
        {
            Slid = false;
            Rows = [];
            Announcement = SessionText.ProductName;
            return;
        }
        // The last row stays in the middle slot, ticked, until the splash lifts.
        var current = Math.Min(ticked, steps.Count - 1);
        List<LaunchRow> rows = [Slot(current - 1, current, 0.5), Slot(current, current, 1), Slot(current + 1, current, 0.4)];
        Slid = Rows is [_, { Label: not "" } was, _] && rows[0].Label == was.Label;
        Rows = rows;
        Announcement = Label(steps[current].Stage);
    }

    private LaunchRow Slot(int index, int current, double opacity) =>
        index < 0 || index >= steps.Count
            ? new LaunchRow("", false, false, 0)
            : new LaunchRow(Label(steps[index].Stage), index == current && index >= ticked, index < ticked, opacity);

    private readonly record struct Step(LaunchStage Stage, bool Begun, bool Done);

    public static string Label(LaunchStage stage) => stage switch
    {
        LaunchStage.Opening => "Opening your library",
        LaunchStage.Updating => "Updating your library",
        LaunchStage.Account => "Checking your account",
        LaunchStage.Profile => "Opening your profile",
        LaunchStage.Downloading => "Downloading your library",
        LaunchStage.Loading => "Loading movies and shows",
        _ => "Getting Home ready",
    };
}
