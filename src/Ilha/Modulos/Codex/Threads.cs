using System;
using System.Collections.Generic;
using System.Linq;

namespace Ilha.Codex;

/// <summary>A conversation that a window or a terminal of Codex has open now ("thread" is Codex's own word for it).</summary>
internal sealed class CodexThread
{
    public required string Id { get; init; }
    /// <summary>The name of its folder (empty = a chat with no project).</summary>
    public string Project = "";
    /// <summary>From the person's message until Codex hands the conversation back.</summary>
    public bool InTurn;
    /// <summary>When the turn began (0 = before what was read).</summary>
    public double Since;
    public CodexStep Step;
    /// <summary>What the turn is stopped on until the person answers.</summary>
    public CodexAsks Waiting;
    public double WaitingSince;

    public bool NeedsPerson => InTurn && Waiting != CodexAsks.Nothing;

    // ------------------------------------------------------------------ kept by CodexThreads

    internal sealed class PendingCall
    {
        public string Id = "";
        public CodexStep Step;
        public CodexAsks Asks;
        public double At;
        /// <summary>Stopped until the person answers it.</summary>
        public bool Waits;
        /// <summary>The person was already told (or it was old news).</summary>
        public bool Told;
        /// <summary>When to look whether the command started (0 = nothing to look at).</summary>
        public double NextLook;
    }

    internal readonly List<PendingCall> Calls = new();
    internal double OpenedAt, StartedAt, StepUntil, AskedAt, TellAt, EndSeconds;
    internal string Turn = "", Policy = "", Reviewer = "";
    internal bool Known, Failed;
}

/// <summary>What is worth an alert.</summary>
internal sealed class CodexNews
{
    /// <summary>`Asked`: the last thing it did was to ask something.</summary>
    public readonly record struct Ending(string Thread, string Project, double Seconds, bool Failed, bool Asked);

    public readonly List<Ending> Finished = new();
    /// <summary>Stopped until the person answers.</summary>
    public readonly List<CodexThread> Waiting = new();
    /// <summary>Asked something and went on working.</summary>
    public readonly List<CodexThread> Asked = new();

    public void Add(CodexNews other)
    {
        Finished.AddRange(other.Finished);
        Waiting.AddRange(other.Waiting);
        Asked.AddRange(other.Asked);
    }
}

/// <summary>
/// What each open thread is doing, told by the lines of its rollout. There is nothing of the system in here: the lines, the
/// clock and the one question to Windows (did Codex start a program?) come from outside. Times in seconds since 1970.
/// </summary>
internal sealed class CodexThreads
{
    /// <summary>A step that is over stays for this long unless another one begins: most take less than a second.</summary>
    public const double LINGER = 3;
    /// <summary>
    /// The end of a turn is told after this long: when another one begins right behind it (a message that was in the queue,
    /// a goal that goes on by itself), Codex did not stop.
    /// </summary>
    public const double AFTER_END = 1.2;
    /// <summary>A shorter turn was a command of the terminal, with the person still in front of it.</summary>
    public const double SHORTEST_TURN = 2;
    /// <summary>A question that does not stop the turn waits this long: when it is the last thing of the turn, one alert is enough.</summary>
    public const double AFTER_QUESTION = 4;
    /// <summary>No alert for what happened longer ago than this (the PC slept, the disk was away).</summary>
    public const double OLD_NEWS = 120;
    /// <summary>
    /// Codex does not write down that it asked for an approval. What gives it away is a command that may need one and has not
    /// started: the first look comes this long after it, and the next ones further and further apart until it starts.
    /// </summary>
    public const double FIRST_LOOK = 4, NEXT_LOOK = 3, FARTHEST_LOOK = 30;
    /// <summary>The time of a lock file and the time of a line may disagree by this much.</summary>
    private const double SLACK = 2;

    private double _since;
    private readonly Dictionary<string, CodexThread> _threads = new();

    /// <summary>Forgets everything. What is older than `since` is history: it builds the state and alerts nobody.</summary>
    public void Restart(double since)
    {
        _threads.Clear();
        _since = since;
    }

    public CodexThread? Get(string id) => _threads.GetValueOrDefault(id);

    /// <summary>The threads in a turn: the ones that need the person first, then the one that began last.</summary>
    public List<CodexThread> Working() => _threads.Values.Where(t => t.InTurn)
        .OrderByDescending(t => t.NeedsPerson)
        .ThenByDescending(t => t.StartedAt)
        .ToList();

    /// <param name="openedAt">
    /// When the program that has the thread open now opened it. A turn that began before that was cut off together with the
    /// program that had it, or belongs to the thread this one is a copy of: nobody is running it.
    /// </param>
    public CodexNews Apply(string id, double openedAt, IEnumerable<RolloutLine> lines, double now)
    {
        if (!_threads.TryGetValue(id, out var t)) _threads[id] = t = new CodexThread { Id = id };
        t.OpenedAt = openedAt;
        foreach (var line in lines) Apply(t, line, now);
        var news = new CodexNews();
        Settle(t, now, news);
        return news;
    }

    /// <summary>The window or the terminal let go of it: a turn that did not end will not.</summary>
    public CodexNews Close(string id)
    {
        var news = new CodexNews();
        if (_threads.Remove(id, out var t) && t.TellAt > 0) Finish(t, news);
        return news;
    }

    /// <param name="startedSince">Whether Codex started a program at or after a time; asked only about commands that may need an approval.</param>
    public CodexNews Tick(double now, Func<double, bool> startedSince)
    {
        var news = new CodexNews();
        foreach (var t in _threads.Values)
        {
            if (!t.InTurn) continue;
            if (t.TellAt > 0)
            {
                if (now >= t.TellAt) Finish(t, news);
                continue;
            }
            if (t.StepUntil > 0 && now >= t.StepUntil) { t.Step = CodexStep.Thinking; t.StepUntil = 0; }
            if (t.AskedAt > 0 && now >= t.AskedAt + AFTER_QUESTION) { t.AskedAt = 0; news.Asked.Add(t); }
            foreach (var c in t.Calls)
            {
                if (c.NextLook <= 0 || now < c.NextLook) continue;
                c.Waits = !startedSince(c.At - 1);
                c.NextLook = c.Waits ? now + Math.Clamp((now - c.At) * 0.1, NEXT_LOOK, FARTHEST_LOOK) : 0;
            }
            Settle(t, now, news);
        }
        return news;
    }

    /// <summary>When Tick has something to do again. Null = nothing until Codex writes.</summary>
    public double? NextDeadline()
    {
        double next = double.MaxValue;
        foreach (var t in _threads.Values)
        {
            if (!t.InTurn) continue;
            if (t.TellAt > 0) { next = Math.Min(next, t.TellAt); continue; }
            if (t.StepUntil > 0) next = Math.Min(next, t.StepUntil);
            if (t.AskedAt > 0) next = Math.Min(next, t.AskedAt + AFTER_QUESTION);
            foreach (var c in t.Calls)
                if (c.NextLook > 0) next = Math.Min(next, c.NextLook);
        }
        return next < double.MaxValue ? next : null;
    }

    // ------------------------------------------------------------------ one line

    private void Apply(CodexThread t, RolloutLine line, double now)
    {
        switch (line.Kind)
        {
            case LineKind.Meta:
                // only the first one is this thread's: a fork begins with the other thread's lines, its own included
                if (!t.Known && line.Folder.Length > 0) t.Project = RolloutLine.ProjectOf(line.Folder);
                t.Known = true;
                return;
            case LineKind.Context:
                if (line.Folder.Length > 0) t.Project = RolloutLine.ProjectOf(line.Folder);
                t.Policy = line.Policy;
                t.Reviewer = line.Reviewer;
                return;
        }
        if (line.At < t.OpenedAt - SLACK) return;
        switch (line.Kind)
        {
            case LineKind.TurnStarted:
                if (t.InTurn && t.TellAt == 0 && line.Turn.Length > 0 && line.Turn == t.Turn) return;
                End(t);
                t.InTurn = true;
                t.Turn = line.Turn;
                t.StartedAt = line.At;
                // with no name it is the reader saying that a turn was already going on where it began to read
                t.Since = line.Turn.Length > 0 ? line.At : 0;
                return;

            case LineKind.TurnFinished or LineKind.TurnAborted:
                if (!t.InTurn || t.TellAt > 0) return;
                if (line.Turn.Length > 0 && t.Turn.Length > 0 && line.Turn != t.Turn) return;
                double seconds = line.Seconds > 0 ? line.Seconds : t.Since > 0 ? Math.Max(0, line.At - t.Since) : 0;
                bool brief = seconds > 0 && seconds < SHORTEST_TURN;
                if (line.Kind == LineKind.TurnAborted || brief || !IsNews(line.At, now)) { End(t); return; }
                t.Calls.Clear();
                t.StepUntil = 0;
                t.TellAt = now + AFTER_END;
                t.EndSeconds = seconds;
                t.Failed = line.Failed;
                return;
        }
        if (!t.InTurn || t.TellAt > 0) return;
        switch (line.Kind)
        {
            case LineKind.Call:
                bool person = t.Reviewer is "" or "user";
                var c = new CodexThread.PendingCall { Id = line.Call, Step = line.Step, Asks = line.Asks, At = line.At };
                c.Waits = line.Asks == CodexAsks.Answer || line.Asks == CodexAsks.Permission && person;
                // under "untrusted" every command that is not on Codex's list of harmless ones needs somebody's yes
                if (person && t.Policy is not ("" or "never") && (line.Asks == CodexAsks.Approval || line.Step == CodexStep.Command && t.Policy == "untrusted"))
                {
                    c.Asks = CodexAsks.Approval;
                    c.NextLook = line.At + FIRST_LOOK;
                }
                t.Calls.RemoveAll(x => x.Id == line.Call);
                t.Calls.Add(c);
                t.Step = line.Step;
                t.StepUntil = 0;
                if (line.Asks == CodexAsks.LaterAnswer && IsNews(line.At, now)) t.AskedAt = line.At;
                return;

            case LineKind.Output:
                if (t.Calls.RemoveAll(x => x.Id == line.Call) > 0 && t.Calls.Count == 0) Linger(t, line.At);
                return;

            case LineKind.Passing:
                if (t.Calls.Count > 0) return;
                t.Step = line.Step;
                Linger(t, line.At);
                return;
        }
    }

    private bool IsNews(double at, double now) => at >= _since && now - at < OLD_NEWS;

    private static void Linger(CodexThread t, double at) => t.StepUntil = t.Step == CodexStep.Thinking ? 0 : at + LINGER;

    /// <summary>The step and the wait that show, from the calls still open.</summary>
    private void Settle(CodexThread t, double now, CodexNews news)
    {
        t.Waiting = CodexAsks.Nothing;
        if (t.Calls.Count == 0) return;
        // several at once: the newest one that says something
        t.Step = t.Calls.FindLast(c => c.Step != CodexStep.Thinking)?.Step ?? CodexStep.Thinking;
        t.StepUntil = 0;
        if (t.Calls.Find(c => c.Waits) is not { } waits) return;
        t.Waiting = waits.Asks;
        t.WaitingSince = waits.At;
        if (waits.Told) return;
        waits.Told = true;
        if (IsNews(waits.At, now)) news.Waiting.Add(t);
    }

    private static void Finish(CodexThread t, CodexNews news)
    {
        news.Finished.Add(new CodexNews.Ending(t.Id, t.Project, t.EndSeconds, t.Failed, t.AskedAt > 0));
        End(t);
    }

    private static void End(CodexThread t)
    {
        t.InTurn = false;
        t.Turn = "";
        t.Step = CodexStep.Thinking;
        t.Waiting = CodexAsks.Nothing;
        t.Since = t.StartedAt = t.WaitingSince = t.StepUntil = t.AskedAt = t.TellAt = t.EndSeconds = 0;
        t.Failed = false;
        t.Calls.Clear();
    }
}
